using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 档案迁移器访问 Store 的窄接口。Store 只提供库存子域、定义与原子保存能力，
/// 不把实时命令实现暴露给迁移逻辑。
/// </summary>
internal interface IPlayerCollectionMigrationTarget
{
    string? ArchivePath { get; }
    IReadOnlyDictionary<string, RoleCoreDefinition> Roles { get; }
    IReadOnlyDictionary<string, SkillDefinition> SkillDefinitions { get; }
    IReadOnlyDictionary<string, WeaponDefinition> WeaponDefinitions { get; }
    IReadOnlyDictionary<string, ArmorDefinition> ArmorDefinitions { get; }
    IReadOnlyCollection<string> WeaponCategoryIds { get; }
    ShapeCatalog Shapes { get; }
    PlayerCharacterInventory CharacterInventory { get; }
    PlayerCharacterCompositionStore CharacterCompositions { get; }
    PlayerSkillInventory SkillInventory { get; }
    PlayerWeaponInventory WeaponInventory { get; }
    PlayerArmorInventory ArmorInventory { get; }
    bool ArchivePreserved { get; }
    void PreserveArchive(string reason);
    void Save();
    void RebuildWeaponInventory(PlayerSide owner, IEnumerable<PlayerCharacterCollectionStore.WeaponInstanceSeed> seeds);
    PreparationSlotSelection EnsureWeaponInstances(PlayerSide owner, string characterInstanceId, PreparationSlotSelection selection, bool migrateLegacyIds);
    PreparationSlotSelection EnsureArmorInstances(PlayerSide owner, string characterInstanceId, PreparationSlotSelection selection, bool migrateLegacyIds);
    void MigrateWeaponSkillSlotsFromCompositions();
}

/// <summary>
/// 档案解析、schema 逐级迁移与跨库存一致性修复。
/// 与实时角色/武器/护甲/技能命令分离；归属与持久化写入仍由 Store 统一控制。
/// </summary>
internal static class PlayerCollectionMigrator
{
    public static void Load(IPlayerCollectionMigrationTarget target)
    {
        var document = PlayerCharacterCollectionFileAdapter.Read(target.ArchivePath!);
        if (document is null || document.Characters is null)
        {
            target.PreserveArchive("archive.incomplete");
            SeedStarterCharacters(target);
            return;
        }
        if (document.SchemaVersion is not (3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or PlayerCharacterCollectionStore.CurrentSchemaVersion))
        {
            target.PreserveArchive($"archive.schema.unsupported:{document.SchemaVersion}");
            SeedStarterCharacters(target);
            return;
        }

        // schema 3 是用户本机仍在使用的旧版档案：必须显式迁移，不能落入「不支持」路径。
        if (document.SchemaVersion == 3 && !Schema3ArchiveMigration.MatchesLayout(document))
        {
            // 自述 3 版却带有更晚版本的键：档案自相矛盾，按异常保护处理，原文件保持不变。
            target.PreserveArchive("archive.schema.layoutMismatch:3");
            SeedStarterCharacters(target);
            return;
        }

        // schema 3 与 4 都没有角色 Profile：按角色模板派生，不算档案异常。
        var migratedProfileSchema = document.SchemaVersion is 3 or 4;
        // schema 4/5 的技能库存按角色拆分，需要合并进席位库存；3 版已经是席位所有。
        var migratedSkillInventorySchema = document.SchemaVersion is 4 or 5;
        // schema 3 与 6+ 的技能库存都是席位所有，走同一条读取分支。
        var seatOwnedSkillInventories = document.SchemaVersion is 3 or >= 6;
        var migratedCompositionSchema = document.SchemaVersion < 7;
        var migratedWeaponInventorySchema = document.SchemaVersion < 8;
        var migratedWeaponSkillSchema = document.SchemaVersion < 9;
        var migratedWeaponProfileSchema = document.SchemaVersion < 10;
        var migratedArmorInventorySchema = document.SchemaVersion < PlayerCharacterCollectionStore.CurrentSchemaVersion;

        foreach (var character in document.Characters)
        {
            if (character is null)
            {
                target.PreserveArchive("archive.character.invalid");
                continue;
            }
            if (string.IsNullOrWhiteSpace(character.CharacterInstanceId)
                || !target.Roles.TryGetValue(character.RoleId, out var role)
                || string.IsNullOrWhiteSpace(character.Name)
                || !Enum.IsDefined(character.Owner))
            {
                target.PreserveArchive("archive.character.invalid");
                continue;
            }

            var profile = character.Profile;
            if (profile is null)
            {
                if (!migratedProfileSchema)
                    target.PreserveArchive("archive.character.profile.missing");
                profile = CharacterInstanceProfile.FromDefinition(role);
            }
            else
            {
                try
                {
                    profile = profile.Validate(role, target.Shapes, target.WeaponCategoryIds);
                }
                catch (ArgumentException)
                {
                    target.PreserveArchive("archive.character.profile.invalid");
                    profile = CharacterInstanceProfile.FromDefinition(role);
                }
            }
            var inlineLoadout = character.Loadout;
            var normalizedCharacter = character with { Profile = profile, Loadout = null };
            try
            {
                _ = normalizedCharacter.Instance;
            }
            catch (ArgumentException)
            {
                target.PreserveArchive("archive.character.invalid");
                continue;
            }
            if (!target.CharacterInventory.TryAdd(normalizedCharacter))
            {
                target.PreserveArchive("archive.character.invalid");
                continue;
            }

            if (inlineLoadout is not null)
            {
                if (document.SchemaVersion >= PlayerCharacterCollectionStore.CurrentSchemaVersion
                    || !string.Equals(inlineLoadout.CharacterInstanceId, character.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(inlineLoadout.RoleId, character.RoleId, StringComparison.Ordinal)
                    || !target.CharacterCompositions.TryAdd(character.CharacterInstanceId, inlineLoadout))
                {
                    target.CharacterInventory.Remove(character.CharacterInstanceId);
                    target.CharacterCompositions.Remove(character.CharacterInstanceId);
                    target.PreserveArchive("archive.composition.inlineOrMismatch");
                }
            }
        }

        if (document.SchemaVersion >= 7)
        {
            foreach (var persisted in document.Compositions ?? [])
            {
                if (persisted is null
                    || string.IsNullOrWhiteSpace(persisted.CharacterInstanceId)
                    || !target.CharacterInventory.TryGet(persisted.CharacterInstanceId, out var host)
                    || persisted.Selection is null
                    || !string.Equals(persisted.Selection.CharacterInstanceId, persisted.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(persisted.Selection.RoleId, host.RoleId, StringComparison.Ordinal)
                    || !target.CharacterCompositions.TryAdd(persisted.CharacterInstanceId, persisted.Selection))
                {
                    target.PreserveArchive("archive.composition.invalid");
                }
            }
        }

        var claimedSkillInstanceIds = new HashSet<SkillInstanceId>();
        var loadedSkillOwners = new HashSet<PlayerSide>();
        // schema 3 的技能库存放在顶层 skillInventories，形状与席位库存记录完全一致。
        var persistedSeatSkillInventories = document.SchemaVersion == 3
            ? Schema3ArchiveMigration.ReadSeatSkillInventories(document)
            : document.SeatSkillInventories;
        if (seatOwnedSkillInventories)
        {
            foreach (var persisted in persistedSeatSkillInventories ?? [])
            {
                if (persisted is null || !Enum.IsDefined(persisted.Owner)
                    || !loadedSkillOwners.Add(persisted.Owner))
                {
                    target.PreserveArchive("archive.skillInventory.invalid");
                    continue;
                }
                var raw = persisted.Instances ?? [];
                var valid = raw.Where(instance => instance is not null
                    && target.SkillDefinitions.TryGetValue(instance.DefinitionId, out var definition)
                    && definition.Kind == instance.Kind
                    && claimedSkillInstanceIds.Add(instance.Id)).ToArray();
                if (valid.Length != raw.Count)
                    target.PreserveArchive("archive.skillInstance.unknownOrDuplicated");
                try
                {
                    target.SkillInventory.Inventories[persisted.Owner] = SkillInventoryFactory.Reconcile(target.SkillDefinitions.Values, valid).Instances.ToList();
                }
                catch (ArgumentException)
                {
                    target.PreserveArchive("archive.skillInventory.invalid");
                }
            }
        }
        else
        {
            foreach (var persisted in document.CharacterSkillLibraries ?? [])
            {
                if (persisted is null || string.IsNullOrWhiteSpace(persisted.CharacterInstanceId)
                    || !target.CharacterInventory.TryGet(persisted.CharacterInstanceId, out var character))
                {
                    target.PreserveArchive("archive.skillLibrary.invalid");
                    continue;
                }
                loadedSkillOwners.Add(character.Owner);
                var raw = persisted.Instances ?? [];
                var valid = raw.Where(instance => instance is not null
                    && target.SkillDefinitions.TryGetValue(instance.DefinitionId, out var definition)
                    && definition.Kind == instance.Kind
                    && claimedSkillInstanceIds.Add(instance.Id)).ToArray();
                if (valid.Length != raw.Count)
                    target.PreserveArchive("archive.skillInstance.unknownOrDuplicated");
                var merged = target.SkillInventory.Inventories[character.Owner].Concat(valid).ToArray();
                try
                {
                    target.SkillInventory.Inventories[character.Owner] = SkillInventoryFactory.Reconcile(target.SkillDefinitions.Values, merged).Instances.ToList();
                }
                catch (ArgumentException)
                {
                    target.PreserveArchive("archive.skillInventory.invalid");
                }
            }
        }

        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            if (!loadedSkillOwners.Contains(owner))
            {
                // schema 3 允许席位技能库存缺项：按内容定义补齐即可，不判为档案异常；
                // schema 6+ 声明了完整席位库存，缺项说明档案被截断。
                if (document.SchemaVersion >= 6)
                    target.PreserveArchive($"archive.skillInventory.missing:{owner}");
                target.SkillInventory.Inventories[owner] = CharacterSkillLibrary
                    .BuildFresh($"seat:{owner}", target.SkillDefinitions.Values)
                    .Instances.ToList();
            }
        }

        if (target.CharacterInventory.Records.Count == 0)
        {
            SeedStarterCharacters(target);
        }

        if (document.SchemaVersion >= 8)
        {
            var loadedWeaponOwners = new HashSet<PlayerSide>();
            var claimedWeaponInstanceIds = new HashSet<WeaponInstanceId>();
            foreach (var persisted in document.SeatWeaponInventories ?? [])
            {
                if (persisted is null || !Enum.IsDefined(persisted.Owner) || !loadedWeaponOwners.Add(persisted.Owner))
                {
                    target.PreserveArchive("archive.weaponInventory.invalid");
                    continue;
                }

                var seeds = new List<PlayerCharacterCollectionStore.WeaponInstanceSeed>();
                foreach (var weapon in persisted.Instances ?? [])
                {
                    if (weapon is null
                        || string.IsNullOrWhiteSpace(weapon.InstanceId)
                        || string.IsNullOrWhiteSpace(weapon.DefinitionId)
                        || !claimedWeaponInstanceIds.Add(new WeaponInstanceId(weapon.InstanceId))
                        || !target.WeaponDefinitions.TryGetValue(weapon.DefinitionId, out var definition))
                    {
                        target.PreserveArchive("archive.weaponInstance.unknownOrInvalid");
                        continue;
                    }
                    if (weapon.Profile is null && document.SchemaVersion >= PlayerCharacterCollectionStore.CurrentSchemaVersion)
                        target.PreserveArchive("archive.weaponInstance.profile.missing");
                    seeds.Add(new PlayerCharacterCollectionStore.WeaponInstanceSeed(
                        new WeaponInstanceId(weapon.InstanceId),
                        definition,
                        weapon.SkillSlotInstanceIds ?? [],
                        weapon.Profile ?? WeaponInstanceProfile.FromDefinition(definition)));
                }
                try
                {
                    target.RebuildWeaponInventory(persisted.Owner, seeds);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    target.PreserveArchive("archive.weaponInventory.profileOrSkillSlotsInvalid");
                    target.WeaponInventory.Inventories[persisted.Owner] = new WeaponLibrary();
                    target.SkillInventory.WeaponRegistries[persisted.Owner] = new SkillInstallationRegistry();
                }
            }

            foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
            {
                if (!loadedWeaponOwners.Contains(owner))
                    target.PreserveArchive($"archive.weaponInventory.missing:{owner}");
            }
        }
        else
        {
            foreach (var pair in target.CharacterCompositions.Selections.ToArray())
            {
                if (!target.CharacterInventory.TryGet(pair.Key, out var host))
                    continue;
                try
                {
                    target.CharacterCompositions.Save(pair.Key, target.EnsureWeaponInstances(host.Owner, pair.Key, pair.Value, migrateLegacyIds: true));
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    target.CharacterCompositions.Remove(pair.Key);
                    target.PreserveArchive("archive.composition.weaponMigrationInvalid");
                }
            }
        }

        if (migratedWeaponSkillSchema)
            target.MigrateWeaponSkillSlotsFromCompositions();
        else
        {
            foreach (var pair in target.CharacterCompositions.Selections)
            {
                if ((pair.Value.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0
                    || (pair.Value.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                    target.PreserveArchive("archive.composition.weaponSkillsEmbedded");
            }
        }

        if (document.SchemaVersion >= 11)
        {
            var loadedArmorOwners = new HashSet<PlayerSide>();
            var claimedArmorIds = new HashSet<ArmorInstanceId>();
            foreach (var persisted in document.SeatArmorInventories ?? [])
            {
                if (persisted is null || !Enum.IsDefined(persisted.Owner) || !loadedArmorOwners.Add(persisted.Owner))
                {
                    target.PreserveArchive("archive.armorInventory.invalid");
                    continue;
                }
                var instances = new List<ArmorInstance>();
                foreach (var armor in persisted.Instances ?? [])
                {
                    if (armor is null || string.IsNullOrWhiteSpace(armor.InstanceId)
                        || string.IsNullOrWhiteSpace(armor.DefinitionId)
                        || !claimedArmorIds.Add(new ArmorInstanceId(armor.InstanceId))
                        || !target.ArmorDefinitions.TryGetValue(armor.DefinitionId, out var definition))
                    {
                        target.PreserveArchive("archive.armorInstance.unknownOrInvalid");
                        continue;
                    }
                    if (armor.Profile is null) target.PreserveArchive("archive.armorInstance.profile.missing");
                    try { instances.Add(new ArmorInstance(new ArmorInstanceId(armor.InstanceId), definition, armor.Profile)); }
                    catch (ArgumentException) { target.PreserveArchive("archive.armorInstance.profileInvalid"); }
                }
                target.ArmorInventory.Inventories[persisted.Owner] = new ArmorLibrary(instances);
            }
            foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
                if (!loadedArmorOwners.Contains(owner)) target.PreserveArchive($"archive.armorInventory.missing:{owner}");
        }
        else
        {
            foreach (var pair in target.CharacterCompositions.Selections.ToArray())
            {
                if (!target.CharacterInventory.TryGet(pair.Key, out var host)) continue;
                try { target.CharacterCompositions.Save(pair.Key, target.EnsureArmorInstances(host.Owner, pair.Key, pair.Value, migrateLegacyIds: true)); }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    target.PreserveArchive("archive.composition.armorMigrationInvalid");
                }
            }
        }

        ValidateCompositionSkillReferences(target);
        ValidateCompositionWeaponReferences(target);
        ValidateCompositionArmorReferences(target);
        ReconcileSkillInventories(target);
        if ((migratedProfileSchema || migratedSkillInventorySchema || migratedCompositionSchema || migratedWeaponInventorySchema || migratedWeaponSkillSchema || migratedWeaponProfileSchema || migratedArmorInventorySchema) && !target.ArchivePreserved)
            target.Save();
    }

    private static void ValidateCompositionArmorReferences(IPlayerCollectionMigrationTarget target)
    {
        var equipped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in target.CharacterCompositions.Selections)
        {
            if (!target.CharacterInventory.TryGet(pair.Key, out var host))
            { target.PreserveArchive("archive.composition.armorHostMissing"); continue; }
            var ids = pair.Value.ArmorInstanceIds ?? [];
            if (ids.Count != (pair.Value.ArmorIds?.Count ?? 0))
                target.PreserveArchive("archive.composition.armorCountMismatch");
            if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
                target.PreserveArchive("archive.composition.armorDuplicate");
            for (var index = 0; index < ids.Count; index++)
            {
                var id = ids[index];
                if (!target.ArmorInventory.Inventories[host.Owner].TryGet(new ArmorInstanceId(id), out var armor)
                    || index >= (pair.Value.ArmorIds?.Count ?? 0)
                    || !string.Equals(armor.Definition.Id, pair.Value.ArmorIds![index], StringComparison.Ordinal)
                    || !equipped.Add($"{host.Owner}:{id}"))
                    target.PreserveArchive("archive.composition.armorReferenceInvalid");
            }
        }
    }

    private static void ValidateCompositionWeaponReferences(IPlayerCollectionMigrationTarget target)
    {
        var equipped = new HashSet<WeaponInstanceId>();
        foreach (var pair in target.CharacterCompositions.Selections)
        {
            if (!target.CharacterInventory.TryGet(pair.Key, out var host))
                continue;
            foreach (var (definitionId, instanceId) in new[]
            {
                (pair.Value.CurrentWeaponId, pair.Value.CurrentWeaponInstanceId),
                (pair.Value.ReserveWeaponId, pair.Value.ReserveWeaponInstanceId),
            })
            {
                if (string.IsNullOrWhiteSpace(definitionId) && string.IsNullOrWhiteSpace(instanceId))
                    continue;
                if (string.IsNullOrWhiteSpace(definitionId) || string.IsNullOrWhiteSpace(instanceId)
                    || !target.WeaponInventory.Inventories[host.Owner].TryGet(new WeaponInstanceId(instanceId), out var weapon)
                    || !string.Equals(weapon.Definition.Id, definitionId, StringComparison.Ordinal)
                    || !equipped.Add(weapon.Id))
                    target.PreserveArchive("archive.composition.weaponReferenceInvalid");
            }
        }
    }

    private static void ValidateCompositionSkillReferences(IPlayerCollectionMigrationTarget target)
    {
        var installed = new HashSet<SkillInstanceId>();
        foreach (var pair in target.CharacterCompositions.Selections)
        {
            if (!target.CharacterInventory.TryGet(pair.Key, out var host))
            {
                target.PreserveArchive("archive.composition.hostMissing");
                continue;
            }

            if ((pair.Value.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0
                || (pair.Value.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                target.PreserveArchive("archive.composition.weaponSkillsEmbedded");

            foreach (var rawId in pair.Value.CharacterSkillInstanceIds ?? [])
            {
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    target.PreserveArchive("archive.composition.skillIdInvalid");
                    continue;
                }
                var id = new SkillInstanceId(rawId);
                if (!target.SkillInventory.Inventories[host.Owner].Any(instance => instance.Id == id && instance.Kind == SkillKind.Character))
                    target.PreserveArchive("archive.composition.characterSkillMissingOrWrongKind");
                if (!installed.Add(id))
                    target.PreserveArchive("archive.composition.skillInstalledMoreThanOnce");
            }
        }

        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            foreach (var weapon in target.WeaponInventory.Inventories[owner].Instances)
            {
                foreach (var slot in weapon.Skills.Slots)
                {
                    if (slot.InstalledSkillId is not { } id)
                        continue;
                    if (!target.SkillInventory.Inventories[owner].Any(instance => instance.Id == id && instance.Kind == SkillKind.Weapon))
                        target.PreserveArchive("archive.weaponSkill.missingOrWrongKind");
                    if (!installed.Add(id))
                        target.PreserveArchive("archive.composition.skillInstalledMoreThanOnce");
                }
            }
        }
    }

    /// <summary>修复各席位库存，同时保留玩家有意设置的空库存。</summary>
    private static void ReconcileSkillInventories(IPlayerCollectionMigrationTarget target)
    {
        var changed = false;
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            var existing = target.SkillInventory.Inventories[owner];
            var reconciled = SkillInventoryFactory.Reconcile(target.SkillDefinitions.Values, existing).Instances.ToList();
            if (!SameInstances(existing, reconciled))
            {
                target.SkillInventory.Inventories[owner] = reconciled;
                changed = true;
            }
        }
        if (changed)
            target.Save();
    }

    private static bool SameInstances(IReadOnlyList<SkillInstance> left, IReadOnlyList<SkillInstance> right)
    {
        if (left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
        {
            if (!ReferenceEquals(left[index], right[index]))
                return false;
        }

        return true;
    }

    internal static void SeedStarterCharacters(IPlayerCollectionMigrationTarget target)
    {
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            target.SkillInventory.Inventories[owner] = CharacterSkillLibrary
                .BuildFresh($"seat:{owner}", target.SkillDefinitions.Values)
                .Instances.ToList();
            foreach (var role in target.Roles.Values.OrderBy(role => role.Id, StringComparer.Ordinal))
            {
                var id = "char-" + Guid.NewGuid().ToString("N");
                var character = new PlayerOwnedCharacterProfile(
                    id, owner, role.Id, role.Name, null, CharacterInstanceProfile.FromDefinition(role));
                _ = character.Instance;
                target.CharacterInventory.Add(character);
            }
        }
    }
}

/// <summary>
/// schema 3 档案的具名迁移步骤。
///
/// schema 3 与当前 schema 的差异只有两处：角色记录没有 profile 字段；
/// 技能库存放在顶层 <c>skillInventories</c>，按席位所有，
/// 记录形状与 <see cref="PersistedSeatSkillInventory"/> 完全一致，
/// 因此不需要自定义 JSON 转换器，只需按正确的键名读取。
///
/// 编成仍内联在角色记录上，武器/护甲/武器技能槽沿用既有阶梯逐级升级。
/// </summary>
internal static class Schema3ArchiveMigration
{
    /// <summary>3 版档案缺少角色 Profile，必须按角色模板派生，不得判为档案异常。</summary>
    public const bool ProfileDerivedFromRoleTemplate = true;

    /// <summary>
    /// 校验 3 版档案的版式：3 版只使用角色内联编成与顶层 skillInventories。
    /// 文档若同时带有更晚版本的键，说明其自述版本与实际版式矛盾，属于档案异常。
    /// </summary>
    public static bool MatchesLayout(PersistedDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.CharacterSkillLibraries is null
            && document.SeatSkillInventories is null
            && document.Compositions is null
            && document.SeatWeaponInventories is null
            && document.SeatArmorInventories is null;
    }

    /// <summary>读取 3 版档案中按席位所有的技能库存。</summary>
    public static IReadOnlyList<PersistedSeatSkillInventory> ReadSeatSkillInventories(PersistedDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.SkillInventories ?? [];
    }
}


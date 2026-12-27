using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Archive hydration, schema migration, and cross-inventory consistency repair.
/// Kept separate from live inventory commands so persistence recovery does not
/// become part of ordinary character/weapon/armor/skill operations.
/// </summary>
internal sealed partial class PlayerCharacterCollectionStore
{
    private void Load()
    {
        var document = PlayerCharacterCollectionFileAdapter.Read(_path!);
        if (document is null || document.Characters is null)
        {
            PreserveArchive("archive.incomplete");
            SeedStarterCharacters();
            return;
        }
        if (document.SchemaVersion is not (4 or 5 or 6 or 7 or 8 or 9 or 10 or CurrentSchemaVersion))
        {
            PreserveArchive($"archive.schema.unsupported:{document.SchemaVersion}");
            SeedStarterCharacters();
            return;
        }
        var migratedProfileSchema = document.SchemaVersion == 4;
        var migratedSkillInventorySchema = document.SchemaVersion < 6;
        var migratedCompositionSchema = document.SchemaVersion < 7;
        var migratedWeaponInventorySchema = document.SchemaVersion < 8;
        var migratedWeaponSkillSchema = document.SchemaVersion < 9;
        var migratedWeaponProfileSchema = document.SchemaVersion < 10;
        var migratedArmorInventorySchema = document.SchemaVersion < CurrentSchemaVersion;

        foreach (var character in document.Characters)
        {
            if (character is null)
            {
                PreserveArchive("archive.character.invalid");
                continue;
            }
            if (string.IsNullOrWhiteSpace(character.CharacterInstanceId)
                || !_roles.TryGetValue(character.RoleId, out var role)
                || string.IsNullOrWhiteSpace(character.Name)
                || !Enum.IsDefined(character.Owner))
            {
                PreserveArchive("archive.character.invalid");
                continue;
            }

            var profile = character.Profile;
            if (profile is null)
            {
                if (!migratedProfileSchema)
                    PreserveArchive("archive.character.profile.missing");
                profile = CharacterInstanceProfile.FromDefinition(role);
            }
            else
            {
                try
                {
                    profile = profile.Validate(role, _shapes, _weaponCategoryIds);
                }
                catch (ArgumentException)
                {
                    PreserveArchive("archive.character.profile.invalid");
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
                PreserveArchive("archive.character.invalid");
                continue;
            }
            if (!_characterInventory.TryAdd(normalizedCharacter))
            {
                PreserveArchive("archive.character.invalid");
                continue;
            }

            if (inlineLoadout is not null)
            {
                if (document.SchemaVersion >= CurrentSchemaVersion
                    || !string.Equals(inlineLoadout.CharacterInstanceId, character.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(inlineLoadout.RoleId, character.RoleId, StringComparison.Ordinal)
                    || !_characterCompositions.TryAdd(character.CharacterInstanceId, inlineLoadout))
                {
                    _characterInventory.Remove(character.CharacterInstanceId);
                    _characterCompositions.Remove(character.CharacterInstanceId);
                    PreserveArchive("archive.composition.inlineOrMismatch");
                }
            }
        }

        if (document.SchemaVersion >= 7)
        {
            foreach (var persisted in document.Compositions ?? [])
            {
                if (persisted is null
                    || string.IsNullOrWhiteSpace(persisted.CharacterInstanceId)
                    || !_characterInventory.TryGet(persisted.CharacterInstanceId, out var host)
                    || persisted.Selection is null
                    || !string.Equals(persisted.Selection.CharacterInstanceId, persisted.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(persisted.Selection.RoleId, host.RoleId, StringComparison.Ordinal)
                    || !_characterCompositions.TryAdd(persisted.CharacterInstanceId, persisted.Selection))
                {
                    PreserveArchive("archive.composition.invalid");
                }
            }
        }

        var claimedSkillInstanceIds = new HashSet<SkillInstanceId>();
        var loadedSkillOwners = new HashSet<PlayerSide>();
        if (document.SchemaVersion >= 6)
        {
            foreach (var persisted in document.SeatSkillInventories ?? [])
            {
                if (persisted is null || !Enum.IsDefined(persisted.Owner)
                    || !loadedSkillOwners.Add(persisted.Owner))
                {
                    PreserveArchive("archive.skillInventory.invalid");
                    continue;
                }
                var raw = persisted.Instances ?? [];
                var valid = raw.Where(instance => instance is not null
                    && _skillDefinitions.TryGetValue(instance.DefinitionId, out var definition)
                    && definition.Kind == instance.Kind
                    && claimedSkillInstanceIds.Add(instance.Id)).ToArray();
                if (valid.Length != raw.Count)
                    PreserveArchive("archive.skillInstance.unknownOrDuplicated");
                try
                {
                    _skillInventory.Inventories[persisted.Owner] = SkillInventoryFactory.Reconcile(_skillDefinitions.Values, valid).Instances.ToList();
                }
                catch (ArgumentException)
                {
                    PreserveArchive("archive.skillInventory.invalid");
                }
            }
        }
        else
        {
            foreach (var persisted in document.CharacterSkillLibraries ?? [])
            {
                if (persisted is null || string.IsNullOrWhiteSpace(persisted.CharacterInstanceId)
                    || !_characterInventory.TryGet(persisted.CharacterInstanceId, out var character))
                {
                    PreserveArchive("archive.skillLibrary.invalid");
                    continue;
                }
                loadedSkillOwners.Add(character.Owner);
                var raw = persisted.Instances ?? [];
                var valid = raw.Where(instance => instance is not null
                    && _skillDefinitions.TryGetValue(instance.DefinitionId, out var definition)
                    && definition.Kind == instance.Kind
                    && claimedSkillInstanceIds.Add(instance.Id)).ToArray();
                if (valid.Length != raw.Count)
                    PreserveArchive("archive.skillInstance.unknownOrDuplicated");
                var merged = _skillInventory.Inventories[character.Owner].Concat(valid).ToArray();
                try
                {
                    _skillInventory.Inventories[character.Owner] = SkillInventoryFactory.Reconcile(_skillDefinitions.Values, merged).Instances.ToList();
                }
                catch (ArgumentException)
                {
                    PreserveArchive("archive.skillInventory.invalid");
                }
            }
        }

        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            if (!loadedSkillOwners.Contains(owner))
            {
                if (document.SchemaVersion >= 6)
                    PreserveArchive($"archive.skillInventory.missing:{owner}");
                _skillInventory.Inventories[owner] = CharacterSkillLibrary
                    .BuildFresh($"seat:{owner}", _skillDefinitions.Values)
                    .Instances.ToList();
            }
        }

        if (_characterInventory.Records.Count == 0)
        {
            SeedStarterCharacters();
        }

        if (document.SchemaVersion >= 8)
        {
            var loadedWeaponOwners = new HashSet<PlayerSide>();
            var claimedWeaponInstanceIds = new HashSet<WeaponInstanceId>();
            foreach (var persisted in document.SeatWeaponInventories ?? [])
            {
                if (persisted is null || !Enum.IsDefined(persisted.Owner) || !loadedWeaponOwners.Add(persisted.Owner))
                {
                    PreserveArchive("archive.weaponInventory.invalid");
                    continue;
                }

                var seeds = new List<WeaponInstanceSeed>();
                foreach (var weapon in persisted.Instances ?? [])
                {
                    if (weapon is null
                        || string.IsNullOrWhiteSpace(weapon.InstanceId)
                        || string.IsNullOrWhiteSpace(weapon.DefinitionId)
                        || !claimedWeaponInstanceIds.Add(new WeaponInstanceId(weapon.InstanceId))
                        || !_weaponDefinitions.TryGetValue(weapon.DefinitionId, out var definition))
                    {
                        PreserveArchive("archive.weaponInstance.unknownOrInvalid");
                        continue;
                    }
                    if (weapon.Profile is null && document.SchemaVersion >= CurrentSchemaVersion)
                        PreserveArchive("archive.weaponInstance.profile.missing");
                    seeds.Add(new WeaponInstanceSeed(
                        new WeaponInstanceId(weapon.InstanceId),
                        definition,
                        weapon.SkillSlotInstanceIds ?? [],
                        weapon.Profile ?? WeaponInstanceProfile.FromDefinition(definition)));
                }
                try
                {
                    RebuildWeaponInventory(persisted.Owner, seeds);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    PreserveArchive("archive.weaponInventory.profileOrSkillSlotsInvalid");
                    _weaponInventory.Inventories[persisted.Owner] = new WeaponLibrary();
                    _skillInventory.WeaponRegistries[persisted.Owner] = new SkillInstallationRegistry();
                }
            }

            foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
            {
                if (!loadedWeaponOwners.Contains(owner))
                    PreserveArchive($"archive.weaponInventory.missing:{owner}");
            }
        }
        else
        {
            foreach (var pair in _characterCompositions.Selections.ToArray())
            {
                if (!_characterInventory.TryGet(pair.Key, out var host))
                    continue;
                try
                {
                    _characterCompositions.Save(pair.Key, EnsureWeaponInstances(host.Owner, pair.Key, pair.Value, migrateLegacyIds: true));
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    _characterCompositions.Remove(pair.Key);
                    PreserveArchive("archive.composition.weaponMigrationInvalid");
                }
            }
        }

        if (migratedWeaponSkillSchema)
            MigrateWeaponSkillSlotsFromCompositions();
        else
        {
            foreach (var pair in _characterCompositions.Selections)
            {
                if ((pair.Value.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0
                    || (pair.Value.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                    PreserveArchive("archive.composition.weaponSkillsEmbedded");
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
                    PreserveArchive("archive.armorInventory.invalid");
                    continue;
                }
                var instances = new List<ArmorInstance>();
                foreach (var armor in persisted.Instances ?? [])
                {
                    if (armor is null || string.IsNullOrWhiteSpace(armor.InstanceId)
                        || string.IsNullOrWhiteSpace(armor.DefinitionId)
                        || !claimedArmorIds.Add(new ArmorInstanceId(armor.InstanceId))
                        || !_armorDefinitions.TryGetValue(armor.DefinitionId, out var definition))
                    {
                        PreserveArchive("archive.armorInstance.unknownOrInvalid");
                        continue;
                    }
                    if (armor.Profile is null) PreserveArchive("archive.armorInstance.profile.missing");
                    try { instances.Add(new ArmorInstance(new ArmorInstanceId(armor.InstanceId), definition, armor.Profile)); }
                    catch (ArgumentException) { PreserveArchive("archive.armorInstance.profileInvalid"); }
                }
                _armorInventory.Inventories[persisted.Owner] = new ArmorLibrary(instances);
            }
            foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
                if (!loadedArmorOwners.Contains(owner)) PreserveArchive($"archive.armorInventory.missing:{owner}");
        }
        else
        {
            foreach (var pair in _characterCompositions.Selections.ToArray())
            {
                if (!_characterInventory.TryGet(pair.Key, out var host)) continue;
                try { _characterCompositions.Save(pair.Key, EnsureArmorInstances(host.Owner, pair.Key, pair.Value, migrateLegacyIds: true)); }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    PreserveArchive("archive.composition.armorMigrationInvalid");
                }
            }
        }

        ValidateCompositionSkillReferences();
        ValidateCompositionWeaponReferences();
        ValidateCompositionArmorReferences();
        ReconcileSkillInventories();
        if ((migratedProfileSchema || migratedSkillInventorySchema || migratedCompositionSchema || migratedWeaponInventorySchema || migratedWeaponSkillSchema || migratedWeaponProfileSchema || migratedArmorInventorySchema) && !_archivePreserved)
            Save();
    }

    private void ValidateCompositionArmorReferences()
    {
        var equipped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in _characterCompositions.Selections)
        {
            if (!_characterInventory.TryGet(pair.Key, out var host))
            { PreserveArchive("archive.composition.armorHostMissing"); continue; }
            var ids = pair.Value.ArmorInstanceIds ?? [];
            if (ids.Count != (pair.Value.ArmorIds?.Count ?? 0))
                PreserveArchive("archive.composition.armorCountMismatch");
            if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
                PreserveArchive("archive.composition.armorDuplicate");
            for (var index = 0; index < ids.Count; index++)
            {
                var id = ids[index];
                if (!_armorInventory.Inventories[host.Owner].TryGet(new ArmorInstanceId(id), out var armor)
                    || index >= (pair.Value.ArmorIds?.Count ?? 0)
                    || !string.Equals(armor.Definition.Id, pair.Value.ArmorIds![index], StringComparison.Ordinal)
                    || !equipped.Add($"{host.Owner}:{id}"))
                    PreserveArchive("archive.composition.armorReferenceInvalid");
            }
        }
    }

    private void ValidateCompositionWeaponReferences()
    {
        var equipped = new HashSet<WeaponInstanceId>();
        foreach (var pair in _characterCompositions.Selections)
        {
            if (!_characterInventory.TryGet(pair.Key, out var host))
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
                    || !_weaponInventory.Inventories[host.Owner].TryGet(new WeaponInstanceId(instanceId), out var weapon)
                    || !string.Equals(weapon.Definition.Id, definitionId, StringComparison.Ordinal)
                    || !equipped.Add(weapon.Id))
                    PreserveArchive("archive.composition.weaponReferenceInvalid");
            }
        }
    }

    private void ValidateCompositionSkillReferences()
    {
        var installed = new HashSet<SkillInstanceId>();
        foreach (var pair in _characterCompositions.Selections)
        {
            if (!_characterInventory.TryGet(pair.Key, out var host))
            {
                PreserveArchive("archive.composition.hostMissing");
                continue;
            }

            if ((pair.Value.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0
                || (pair.Value.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                PreserveArchive("archive.composition.weaponSkillsEmbedded");

            foreach (var rawId in pair.Value.CharacterSkillInstanceIds ?? [])
            {
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    PreserveArchive("archive.composition.skillIdInvalid");
                    continue;
                }
                var id = new SkillInstanceId(rawId);
                if (!_skillInventory.Inventories[host.Owner].Any(instance => instance.Id == id && instance.Kind == SkillKind.Character))
                    PreserveArchive("archive.composition.characterSkillMissingOrWrongKind");
                if (!installed.Add(id))
                    PreserveArchive("archive.composition.skillInstalledMoreThanOnce");
            }
        }

        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            foreach (var weapon in _weaponInventory.Inventories[owner].Instances)
            {
                foreach (var slot in weapon.Skills.Slots)
                {
                    if (slot.InstalledSkillId is not { } id)
                        continue;
                    if (!_skillInventory.Inventories[owner].Any(instance => instance.Id == id && instance.Kind == SkillKind.Weapon))
                        PreserveArchive("archive.weaponSkill.missingOrWrongKind");
                    if (!installed.Add(id))
                        PreserveArchive("archive.composition.skillInstalledMoreThanOnce");
                }
            }
        }
    }

    private void PreserveArchive(string reason)
    {
        _archivePreserved = true;
        LoadWarning ??= reason;
    }

    /// <summary>修复各席位库存，同时保留玩家有意设置的空库存。</summary>
    private void ReconcileSkillInventories()
    {
        var changed = false;
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            var existing = _skillInventory.Inventories[owner];
            var reconciled = SkillInventoryFactory.Reconcile(_skillDefinitions.Values, existing).Instances.ToList();
            if (!SameInstances(existing, reconciled))
            {
                _skillInventory.Inventories[owner] = reconciled;
                changed = true;
            }
        }
        if (changed)
            Save();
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

    private void SeedStarterCharacters()
    {
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            _skillInventory.Inventories[owner] = CharacterSkillLibrary
                .BuildFresh($"seat:{owner}", _skillDefinitions.Values)
                .Instances.ToList();
            foreach (var role in _roles.Values.OrderBy(role => role.Id, StringComparer.Ordinal))
            {
                var id = "char-" + Guid.NewGuid().ToString("N");
                var character = new PlayerOwnedCharacterProfile(
                    id, owner, role.Id, role.Name, null, CharacterInstanceProfile.FromDefinition(role));
                _ = character.Instance;
                _characterInventory.Add(character);
            }
        }
    }
}

using System.Text.Json.Serialization;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

internal sealed record PlayerOwnedCharacterProfile(
    string CharacterInstanceId,
    PlayerSide Owner,
    string RoleId,
    string Name,
    PreparationSlotSelection? Loadout,
    CharacterInstanceProfile? Profile = null)
{
    [JsonIgnore]
    public CharacterInstance Instance => new CharacterInstance(
        new CharacterInstanceId(CharacterInstanceId),
        RoleId,
        Name,
        Profile).Validate();
}

/// <summary>
/// 按席位持久化管理角色个体库存。RoleCoreDefinition 始终是共享模板；
/// 每份 Profile 对应一个可独立寻址的角色个体，并保存其独立装配关系。
/// 战斗阵容只引用角色个体 ID，不负责创建或持有个体归属记录。
/// </summary>
internal sealed partial class PlayerCharacterCollectionStore : IDisposable, IPlayerCollectionMigrationTarget
{
    internal const int CurrentSchemaVersion = 11;

    internal sealed record WeaponInstanceSeed(
        WeaponInstanceId Id,
        WeaponDefinition Definition,
        IReadOnlyList<string?> SkillSlotInstanceIds,
        WeaponInstanceProfile? Profile = null);

    // Character identity/profile and editable composition are separate inventory owners.
    private readonly PlayerCharacterInventory _characterInventory = new();
    private readonly PlayerCharacterCompositionStore _characterCompositions = new();
    private readonly IReadOnlyDictionary<string, RoleCoreDefinition> _roles;
    private readonly IReadOnlyDictionary<string, SkillDefinition> _skillDefinitions;
    private readonly IReadOnlyDictionary<string, WeaponDefinition> _weaponDefinitions;
    private readonly IReadOnlyDictionary<string, ArmorDefinition> _armorDefinitions;
    private readonly IReadOnlyCollection<string> _weaponCategoryIds;
    private readonly ShapeCatalog _shapes;
    // Skill instances and weapon-skill installation indexes are owned by their subdomain.
    private readonly PlayerSkillInventory _skillInventory;
    private readonly PlayerArmorInventory _armorInventory;
    private readonly PlayerWeaponInventory _weaponInventory = new();
    private readonly string? _path;
    private readonly Action<string, PersistedDocument> _archiveWriter;
    private CharacterCollectionArchiveLock? _archiveLock;
    private bool _archivePreserved;
    private bool _suppressWrites;

    /// <summary>
    /// 磁盘库存档案被保留为只读、而没有重置或重写的原因。
    /// 档案正常载入或原本不存在时为 null。
    /// </summary>
    public string? LoadWarning { get; private set; }

    /// <summary>
    /// 是否已独占持有该档案的跨进程写锁。未持锁时档案为只读保护状态。
    /// </summary>
    public bool ArchiveLockHeld => _archiveLock is not null;

    /// <summary>
    /// 创建库存档案。持久化时使用 <paramref name="archivePath"/>，为空则读取环境变量，
    /// 再为空则落到本地应用数据目录。非持久化实例不取档案写锁，也不写盘。
    /// </summary>
    public PlayerCharacterCollectionStore(
        ContentPackV2 content,
        bool persistent,
        bool suppressWrites = false,
        string? archivePath = null,
        Action<string, PersistedDocument>? archiveWriter = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        _archiveWriter = archiveWriter ?? ((path, document) => PlayerCharacterCollectionFileAdapter.WriteAtomic(path, document));
        _roles = content.Roles.ToDictionary(role => role.Id, StringComparer.Ordinal);
        _suppressWrites = suppressWrites;
        _skillDefinitions = content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
        _skillInventory = new PlayerSkillInventory(_skillDefinitions);
        _weaponDefinitions = content.Weapons.ToDictionary(weapon => weapon.Id, StringComparer.Ordinal);
        _armorDefinitions = content.ArmorLibrary.ToDictionary(armor => armor.Id, StringComparer.Ordinal);
        _armorInventory = new PlayerArmorInventory(_armorDefinitions);
        _weaponCategoryIds = content.WeaponCategories.Select(category => category.Id).ToArray();
        _shapes = content.Shapes;
        if (persistent)
        {
            _path = string.IsNullOrWhiteSpace(archivePath)
                ? Environment.GetEnvironmentVariable("ATBDUEL_CHARACTER_COLLECTION_PATH")
                : Path.GetFullPath(archivePath);
            if (string.IsNullOrWhiteSpace(_path))
            {
                var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _path = Path.Combine(localData, "ATBDuel", "player-characters.v1.json");
            }
        }

        if (_path is not null)
        {
            // 跨进程写锁：拿不到锁的会话只能只读，绝不写盘。
            _archiveLock = CharacterCollectionArchiveLock.TryAcquire(_path);
            if (_archiveLock is null)
            {
                PreserveArchive("archive.locked.byOtherProcess");
            }
        }

        if (_path is not null && File.Exists(_path))
        {
            try
            {
                Load();
            }
            catch (System.Text.Json.JsonException)
            {
                // 不覆盖无法读取的档案：保留原文件不变，
                // 仅为当前会话创建内存初始库存。
                PreserveArchive("archive.unreadable");
                SeedStarterCharacters();
            }
        }
        else
        {
            SeedStarterCharacters();
            Save();
        }
    }

    public IReadOnlyList<HostOwnedCharacterDto> GetFor(PlayerSide owner)
        => _characterInventory.Records.Values
            .Where(character => character.Owner == owner)
            .OrderBy(character => character.Name, StringComparer.Ordinal)
            .ThenBy(character => character.CharacterInstanceId, StringComparer.Ordinal)
            .Select(character => new HostOwnedCharacterDto(
                character.CharacterInstanceId,
                character.Name,
                character.RoleId,
                _roles[character.RoleId].Name,
                WithComposition(character).Loadout,
                character.Profile ?? CharacterInstanceProfile.FromDefinition(_roles[character.RoleId])))
            .ToArray();

    /// <summary>
    /// 创建用于概念重建和转录预检的隔离内存副本。
    /// 对副本的修改不会写入用户的持久化库存。
    /// </summary>
    public PlayerCharacterCollectionStore CreateIsolatedCopy(ContentPackV2 content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var copy = new PlayerCharacterCollectionStore(content, persistent: false, suppressWrites: true);
        copy._characterInventory.Clear();
        foreach (var pair in _characterInventory.Records)
            copy._characterInventory.Add(pair.Value);
        foreach (var pair in _characterCompositions.Selections)
            copy._characterCompositions.Add(pair.Key, pair.Value);
        foreach (var pair in _skillInventory.Inventories)
            copy._skillInventory.Inventories[pair.Key] = pair.Value.ToList();
        foreach (var pair in _armorInventory.Inventories)
            copy._armorInventory.Inventories[pair.Key] = new ArmorLibrary(pair.Value.Instances.Select(instance =>
                new ArmorInstance(instance.Id, instance.Definition, instance.Profile)));
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            var seeds = _weaponInventory.Inventories[owner].Instances.Select(instance =>
                new WeaponInstanceSeed(instance.Id, instance.Definition, GetWeaponSkillSlotIds(instance), instance.Profile));
            copy.RebuildWeaponInventory(owner, seeds);
        }
        copy._archivePreserved = _archivePreserved;
        copy.LoadWarning = LoadWarning;
        return copy;
    }

    public bool TryGet(PlayerSide owner, string characterInstanceId, out PlayerOwnedCharacterProfile character)
    {
        if (_characterInventory.TryGet(characterInstanceId, out var found) && found.Owner == owner)
        {
            character = WithComposition(found);
            return true;
        }

        character = null!;
        return false;
    }

    public PlayerOwnedCharacterProfile TransferOwner(PlayerSide from, PlayerSide to, string characterInstanceId)
    {
        EnsureArchiveEditable();
        if (from == to)
            throw new ArgumentException("A character transfer must target the other seat.", nameof(to));
        if (!_characterInventory.TryGet(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist.");
        if (character.Owner == to)
            return character;
        if (character.Owner != from)
            throw new InvalidOperationException($"Character '{characterInstanceId}' is not owned by {from}.");

        // 席位所有的技能个体不会随角色移交。移除原席位中的安装引用，
        // 但保留技能个体本身在来源席位库存中。
        var previousComposition = _characterCompositions.GetOrDefault(characterInstanceId);
        var transferredComposition = previousComposition is null ? null : previousComposition with
        {
            CurrentWeaponId = null,
            ReserveWeaponId = null,
            CurrentWeaponInstanceId = null,
            ReserveWeaponInstanceId = null,
            CharacterSkillInstanceIds = [],
            CurrentWeaponSkillInstanceIds = [],
            ReserveWeaponSkillInstanceIds = [],
            ArmorIds = [],
            ArmorInstanceIds = [],
        };
        var transferred = character with { Owner = to, Loadout = null };
        _characterInventory.Replace(transferred);
        if (transferredComposition is null)
            _characterCompositions.Remove(characterInstanceId);
        else
            _characterCompositions.Save(characterInstanceId, transferredComposition);
        try
        {
            Save();
        }
        catch
        {
            _characterInventory.Replace(character);
            if (previousComposition is null) _characterCompositions.Remove(characterInstanceId);
            else _characterCompositions.Selections[characterInstanceId] = previousComposition;
            throw;
        }
        return WithComposition(transferred);
    }

    /// <summary>Returns the unique skill inventory owned by the requested player seat.</summary>
    public SkillLibrary GetSkillInventory(PlayerSide owner)
        => _skillInventory.Get(owner);

    public IReadOnlyDictionary<string, SkillLibrary> GetSkillLibraries(PlayerSide owner)
        => _skillInventory.GetLibraries(owner);

    public bool TryGetSkillInventory(PlayerSide owner, out SkillLibrary library)
        => _skillInventory.TryGet(owner, out library);

    public void SaveSkillInventory(PlayerSide owner, SkillLibrary library)
    {
        EnsureArchiveEditable();
        _skillInventory.Save(owner, library, _archivePreserved, Save);
    }

    public WeaponLibrary GetWeaponInventory(PlayerSide owner)
        => _weaponInventory.Get(owner);

    public ArmorLibrary GetArmorInventory(PlayerSide owner)
        => _armorInventory.Get(owner);

    public IReadOnlyList<HostOwnedArmorDto> GetArmorsFor(PlayerSide owner)
        => _armorInventory.GetFor(owner);

    public ArmorInstance CreateArmorInstance(PlayerSide owner, string definitionId, string? instanceId = null, bool persist = true)
    {
        EnsureArchiveEditable();
        return _armorInventory.Create(owner, definitionId, instanceId, _archivePreserved, Save, persist);
    }

    public ArmorInstance UpdateArmorProfile(PlayerSide owner, ArmorInstanceId id, ArmorInstanceProfile profile)
    {
        EnsureArchiveEditable();
        return _armorInventory.UpdateProfile(owner, id, profile, _archivePreserved, Save);
    }

    public void RemoveArmorInstance(PlayerSide owner, ArmorInstanceId id, bool persist = true)
    {
        EnsureArchiveEditable();
        _armorInventory.Remove(
            owner,
            id,
            _archivePreserved,
            installed: candidate => _characterCompositions.Selections.Values.Any(selection =>
                (selection.ArmorInstanceIds ?? []).Contains(candidate.Value, StringComparer.Ordinal)),
            persist: persist ? Save : static () => { });
    }

    /// <summary>
    /// Rewinds a transcript-created armor individual, releasing any staged composition that
    /// still references it before removing the instance from the inventory.
    /// </summary>
    public void RemoveTranscriptCreatedArmor(PlayerSide owner, ArmorInstanceId id)
    {
        foreach (var pair in _characterCompositions.Selections.ToArray())
        {
            if ((pair.Value.ArmorInstanceIds ?? []).Contains(id.Value, StringComparer.Ordinal))
                _characterCompositions.TryRemove(pair.Key, out _);
        }
        if (GetArmorInventory(owner).Contains(id))
            RemoveArmorInstance(owner, id, persist: false);
    }

    public PreparationSlotSelection PrepareLoadout(
        PlayerSide owner,
        PreparationSlotSelection selection,
        bool persist = true)
    {
        EnsureArchiveEditable();
        if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId) || !TryGet(owner, selection.CharacterInstanceId, out _))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");

        var previous = _armorInventory.Inventories[owner];
        try
        {
            var normalized = EnsureArmorInstances(owner, selection.CharacterInstanceId, selection);
            if (persist)
                Save();
            return normalized;
        }
        catch
        {
            // EnsureArmorInstances can add several individuals before a later reference fails.
            // Restore the exact immutable inventory snapshot on every failed preparation.
            _armorInventory.Inventories[owner] = previous;
            throw;
        }
    }

    /// <summary>
    /// Restores the immutable armor-inventory snapshot captured before an uncommitted
    /// preparation candidate. The caller must hold the duel's aggregate lock.
    /// </summary>
    public void RestoreArmorInventory(PlayerSide owner, ArmorLibrary snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _armorInventory.Inventories[owner] = snapshot;
    }

    public IReadOnlyList<HostOwnedWeaponDto> GetWeaponsFor(PlayerSide owner)
        => _weaponInventory.GetFor(owner, GetWeaponSkillIds);

    public WeaponInstance UpdateWeaponProfile(PlayerSide owner, WeaponInstanceId id, WeaponInstanceProfile profile)
    {
        EnsureArchiveEditable();
        return _weaponInventory.UpdateProfile(owner, id, profile, _archivePreserved, Save);
    }

    public WeaponInstance CreateWeaponInstance(
        PlayerSide owner,
        string definitionId,
        string? instanceId = null,
        IReadOnlyList<string?>? skillSlotInstanceIds = null,
        bool persist = true)
    {
        EnsureArchiveEditable();
        if (!_weaponDefinitions.TryGetValue(definitionId, out var definition))
            throw new ArgumentException($"Unknown weapon definition '{definitionId}'.", nameof(definitionId));

        var id = new WeaponInstanceId(string.IsNullOrWhiteSpace(instanceId)
            ? $"weapon:{Guid.NewGuid():N}"
            : instanceId.Trim());
        if (_weaponInventory.Inventories[owner].Contains(id)
            || _weaponInventory.Inventories[owner == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0].Contains(id))
            throw new InvalidOperationException($"Weapon instance '{id}' already exists in a player inventory.");

        var previous = _weaponInventory.Inventories[owner];
        var previousRegistry = _skillInventory.WeaponRegistries[owner];
        var seeds = previous.Instances.Select(instance =>
            new WeaponInstanceSeed(instance.Id, instance.Definition, GetWeaponSkillSlotIds(instance), instance.Profile))
            .Append(new WeaponInstanceSeed(id, definition, skillSlotInstanceIds ?? []));
        try
        {
            RebuildWeaponInventory(owner, seeds);
            if (persist) Save();
        }
        catch
        {
            _weaponInventory.Inventories[owner] = previous;
            _skillInventory.WeaponRegistries[owner] = previousRegistry;
            throw;
        }
        _weaponInventory.Inventories[owner].TryGet(id, out var created);
        return created;
    }

    public void RemoveWeaponInstance(PlayerSide owner, WeaponInstanceId id, bool persist = true)
    {
        EnsureArchiveEditable();
        if (!_weaponInventory.Inventories[owner].TryGet(id, out _))
            throw new InvalidOperationException($"Weapon instance '{id}' is not in the {owner} inventory.");
        if (_characterCompositions.Selections.Values.Any(selection =>
            selection.CurrentWeaponInstanceId == id.Value || selection.ReserveWeaponInstanceId == id.Value))
            throw new InvalidOperationException($"Weapon instance '{id}' is still installed in a character composition.");

        var previous = _weaponInventory.Inventories[owner];
        var previousRegistry = _skillInventory.WeaponRegistries[owner];
        var seeds = previous.Instances.Where(instance => instance.Id != id).Select(instance =>
            new WeaponInstanceSeed(instance.Id, instance.Definition, GetWeaponSkillSlotIds(instance), instance.Profile));
        try
        {
            RebuildWeaponInventory(owner, seeds);
            if (persist) Save();
        }
        catch
        {
            _weaponInventory.Inventories[owner] = previous;
            _skillInventory.WeaponRegistries[owner] = previousRegistry;
            throw;
        }
    }

    /// <summary>Persists already-staged inventory changes as one archive replacement.</summary>
    public void SavePendingChanges()
    {
        EnsureArchiveEditable();
        Save();
    }

    // 兼容旧版 Host 路由：角色 ID 仅用于定位所属席位，
    // 不表示技能库存由该角色拥有或按角色拆分。
    public bool TryGetCharacterSkillLibrary(string characterInstanceId, out SkillLibrary library)
    {
        if (_characterInventory.TryGet(characterInstanceId, out var character))
        {
            library = GetSkillInventory(character.Owner);
            return true;
        }
        library = null!;
        return false;
    }

    public void SaveCharacterSkillLibrary(string characterInstanceId, SkillLibrary library)
    {
        if (!_characterInventory.TryGet(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist in the collection.");
        SaveSkillInventory(character.Owner, library);
    }

    /// <summary>
    /// 在角色技能库之间移动一个既有技能个体，不改变其身份或内部订单。
    /// 技能库键表达当前安装归属，SkillInstanceId 则保持全局稳定。
    /// </summary>
    public bool IsSkillInstanceUniquelyHeldBy(string characterInstanceId, SkillInstanceId skillInstanceId)
    {
        return _characterInventory.TryGet(characterInstanceId, out var character)
            && _skillInventory.Inventories[character.Owner].Count(instance => instance.Id == skillInstanceId) == 1;
    }

    public void TransferSkillInstance(string sourceCharacterInstanceId, string targetCharacterInstanceId, SkillInstanceId skillInstanceId)
        => throw new InvalidOperationException("Skill instances belong to the player seat inventory. Install or uninstall the instance instead of transferring it between characters.");

    public void RemoveSkillInstance(string characterInstanceId, SkillInstanceId skillInstanceId)
    {
        if (!_characterInventory.TryGet(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist in the collection.");
        RemoveSkillInstance(character.Owner, skillInstanceId);
    }

    public void RemoveSkillInstance(PlayerSide owner, SkillInstanceId skillInstanceId)
    {
        EnsureArchiveEditable();
        var library = GetSkillInventory(owner);
        if (!library.Contains(skillInstanceId))
            throw new InvalidOperationException($"Skill instance '{skillInstanceId}' is not in the {owner} inventory.");

        var previousInventory = _skillInventory.Inventories[owner];
        var previousCompositions = _characterCompositions.Selections.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var previousWeapons = _weaponInventory.Inventories[owner];
        var previousRegistry = _skillInventory.WeaponRegistries[owner];
        _skillInventory.Inventories[owner] = library.Remove(skillInstanceId).Instances.ToList();
        foreach (var pair in _characterCompositions.Selections.ToArray())
        {
            if (!_characterInventory.TryGet(pair.Key, out var host) || host.Owner != owner)
                continue;
            var composition = pair.Value;
            var characterSkillIds = (composition.CharacterSkillInstanceIds ?? [])
                .Where(id => !string.Equals(id, skillInstanceId.Value, StringComparison.Ordinal))
                .ToArray();
            _characterCompositions.Selections[pair.Key] = composition with { CharacterSkillInstanceIds = characterSkillIds };
        }

        var weaponSeeds = _weaponInventory.Inventories[owner].Instances.Select(instance =>
            new WeaponInstanceSeed(
                instance.Id,
                instance.Definition,
                GetWeaponSkillSlotIds(instance)
                    .Select(id => string.Equals(id, skillInstanceId.Value, StringComparison.Ordinal) ? null : id)
                    .ToArray(),
                instance.Profile));
        RebuildWeaponInventory(owner, weaponSeeds);
        try
        {
            Save();
        }
        catch
        {
            _skillInventory.Inventories[owner] = previousInventory;
            _weaponInventory.Inventories[owner] = previousWeapons;
            _skillInventory.WeaponRegistries[owner] = previousRegistry;
            _characterCompositions.Clear();
            foreach (var pair in previousCompositions)
                _characterCompositions.Selections[pair.Key] = pair.Value;
            throw;
        }
    }

    public PlayerOwnedCharacterProfile Create(PlayerSide owner, string roleId, string? name, bool persist = true)
    {
        EnsureArchiveEditable();
        if (!_roles.TryGetValue(roleId, out var role))
            throw new ArgumentException($"Unknown role template '{roleId}'.", nameof(roleId));

        var ordinal = _characterInventory.Records.Values.Count(character => character.Owner == owner && character.RoleId == roleId) + 1;
        var displayName = string.IsNullOrWhiteSpace(name) ? $"{role.Name} #{ordinal}" : name.Trim();
        if (displayName.Length > 48)
            throw new ArgumentException("Character name cannot exceed 48 characters.", nameof(name));

        var id = "char-" + Guid.NewGuid().ToString("N");
        var character = new PlayerOwnedCharacterProfile(
            id, owner, role.Id, displayName, null, CharacterInstanceProfile.FromDefinition(role));
        _ = character.Instance;
        _characterInventory.Add(character);
        try
        {
            if (persist)
                Save();
        }
        catch
        {
            _characterInventory.Remove(id);
            throw;
        }
        return WithComposition(character);
    }

    /// <summary>
    /// Restores a transcript-recorded character individual with its original identity.
    /// Existing instances with the same identity must agree on owner and role template.
    /// </summary>
    public PlayerOwnedCharacterProfile RestoreCharacterInstance(
        PlayerSide owner,
        string characterInstanceId,
        string roleId,
        string name,
        bool persist = false)
    {
        EnsureArchiveEditable();
        if (!_roles.TryGetValue(roleId, out var role))
            throw new ArgumentException($"Unknown role template '{roleId}'.", nameof(roleId));
        if (_characterInventory.TryGet(characterInstanceId, out var existing))
        {
            if (existing.Owner != owner || !string.Equals(existing.RoleId, role.Id, StringComparison.Ordinal))
                throw new InvalidOperationException($"Transcript character '{characterInstanceId}' conflicts with the existing individual.");
            return WithComposition(existing);
        }

        var character = new PlayerOwnedCharacterProfile(
            characterInstanceId, owner, role.Id, name, null, CharacterInstanceProfile.FromDefinition(role));
        _ = character.Instance;
        _characterInventory.Add(character);
        try
        {
            if (persist)
                Save();
        }
        catch
        {
            _characterInventory.Remove(characterInstanceId);
            throw;
        }
        return WithComposition(character);
    }

    /// <summary>
    /// Rewinds a transcript-created character together with any composition attached to it;
    /// forward replay re-establishes the composition through the recorded preparation commands.
    /// </summary>
    public void RemoveTranscriptCreatedCharacter(string characterInstanceId)
    {
        _characterCompositions.TryRemove(characterInstanceId, out _);
        _characterInventory.Remove(characterInstanceId);
    }

    /// <summary>Removes a character created as part of an uncommitted loadout candidate.</summary>
    public void RemoveUncommittedCharacter(string characterInstanceId)
    {
        if (_characterCompositions.TryGet(characterInstanceId, out _))
            throw new InvalidOperationException("An uncommitted character unexpectedly acquired a composition.");
        _characterInventory.Remove(characterInstanceId);
    }

    /// <summary>角色从阵容槽位清除后，删除其独立装配记录。</summary>
    public void ClearLoadout(PlayerSide owner, string characterInstanceId)
    {
        EnsureArchiveEditable();
        if (!TryGet(owner, characterInstanceId, out _)
            || !_characterCompositions.TryRemove(characterInstanceId, out var previous))
            return;
        try { Save(); }
        catch
        {
            _characterCompositions.Save(characterInstanceId, previous);
            throw;
        }
    }

    public void SaveLoadout(
        PlayerSide owner,
        PreparationSlotSelection selection,
        SkillLibrary? skillInventory = null,
        string? displacedCharacterInstanceId = null)
    {
        EnsureArchiveEditable();
        if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId)
            || !TryGet(owner, selection.CharacterInstanceId, out var character))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");

        if (!string.Equals(character.RoleId, selection.RoleId, StringComparison.Ordinal))
            throw new InvalidOperationException("A character's role template cannot be changed by editing its composition.");

        // 被本槽位换下的角色离开阵容后，它的武器、防具与技能安装必须
        // 一并释放；否则存档里的残留引用会让这些实例对所有其它角色
        // 显示为「已被其它角色装备」。
        var displaced = !string.IsNullOrWhiteSpace(displacedCharacterInstanceId)
            && !string.Equals(displacedCharacterInstanceId, character.CharacterInstanceId, StringComparison.Ordinal)
            && _characterCompositions.TryRemove(displacedCharacterInstanceId!, out var displacedComposition)
            ? displacedComposition
            : null;

        var previous = _characterCompositions.GetOrDefault(character.CharacterInstanceId);
        var previousWeapons = _weaponInventory.Inventories[owner];
        var previousRegistry = _skillInventory.WeaponRegistries[owner];
        var previousArmors = _armorInventory.Inventories[owner];
        var previousSkills = _skillInventory.Inventories[owner];
        // 本次提交从其它角色手里接管的实例引用：失败时必须一并归还。
        IReadOnlyDictionary<string, PreparationSlotSelection> released =
            new Dictionary<string, PreparationSlotSelection>(StringComparer.Ordinal);
        try
        {
            // Stage the Authority's accepted seat inventory alongside the composition.
            // Save() below writes both into the same atomic archive replacement.
            if (skillInventory is not null)
                _skillInventory.Replace(owner, skillInventory);

            // 安装即独占：被本次提交占用的实例，先从同一席位其它角色的
            // 已保存组成中释放，避免它对所有其它角色显示为「已被其它角色装备」。
            released = ReleaseExclusiveOwnership(owner, character.CharacterInstanceId, selection);

            var normalized = EnsureWeaponInstances(owner, character.CharacterInstanceId, selection);
            normalized = EnsureArmorInstances(owner, character.CharacterInstanceId, normalized);
            ValidateCompositionArmorReferences(owner, character.CharacterInstanceId, normalized);
            ValidateCompositionSkillInstallation(owner, character.CharacterInstanceId, normalized);
            if (normalized.CurrentWeaponInstanceId is { } currentWeaponId)
                SetWeaponSkillSlots(owner, new WeaponInstanceId(currentWeaponId), selection.CurrentWeaponSkillInstanceIds);
            else if ((selection.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0)
                throw new InvalidOperationException("Current weapon skills require a current weapon individual.");
            if (normalized.ReserveWeaponInstanceId is { } reserveWeaponId)
                SetWeaponSkillSlots(owner, new WeaponInstanceId(reserveWeaponId), selection.ReserveWeaponSkillInstanceIds);
            else if ((selection.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                throw new InvalidOperationException("Reserve weapon skills require a reserve weapon individual.");

            _characterCompositions.Selections[character.CharacterInstanceId] = normalized with
            {
                CurrentWeaponSkillInstanceIds = [],
                ReserveWeaponSkillInstanceIds = [],
            };
            Save();
        }
        catch
        {
            _weaponInventory.Inventories[owner] = previousWeapons;
            _skillInventory.WeaponRegistries[owner] = previousRegistry;
            _armorInventory.Inventories[owner] = previousArmors;
            _skillInventory.Inventories[owner] = previousSkills;
            if (previous is null) _characterCompositions.Remove(character.CharacterInstanceId);
            else _characterCompositions.Selections[character.CharacterInstanceId] = previous;
            // 被换下角色的组成关系必须一并恢复：释放是这次提交的一部分，
            // 提交失败时不得留下单边释放。
            if (displaced is not null) _characterCompositions.Save(displacedCharacterInstanceId!, displaced);
            // 接管的实例引用必须一并归还：释放是这次提交的一部分，
            // 提交失败时不得留下单边释放。
            foreach (var pair in released)
                _characterCompositions.Selections[pair.Key] = pair.Value;
            throw;
        }
    }

    public PlayerOwnedCharacterProfile UpdateProfile(
        PlayerSide owner,
        string characterInstanceId,
        CharacterInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        EnsureArchiveEditable();
        if (!TryGet(owner, characterInstanceId, out var character))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");
        var normalized = profile.Validate(_roles[character.RoleId], _shapes, _weaponCategoryIds);
        var updated = character with { Profile = normalized, Loadout = null };
        _ = updated.Instance;
        _characterInventory.Replace(updated);
        try
        {
            Save();
            return WithComposition(updated);
        }
        catch
        {
            _characterInventory.Replace(character with { Loadout = null });
            throw;
        }
    }

    /// <summary>回放候选会话通过验证并接管后，重新启用持久化写入。</summary>
    public void ResumePersistence()
    {
        EnsureArchiveEditable();
        _suppressWrites = false;
        Save();
    }

    private void EnsureArchiveEditable()
    {
        if (_archivePreserved)
            throw new HostConflictException("The collection archive is preserved for recovery; inventory and loadout edits are disabled until it is repaired.");
    }

    private void Save()
    {
        if (_path is null || _archivePreserved || _suppressWrites)
            return;

        var document = new PersistedDocument(CurrentSchemaVersion, _characterInventory.Records.Values
            .Select(character => character with { Loadout = null })
            .OrderBy(character => character.Owner)
            .ThenBy(character => character.CharacterInstanceId, StringComparer.Ordinal)
            .ToList(),
            SeatSkillInventories: _skillInventory.Inventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSeatSkillInventory(pair.Key, pair.Value))
                .ToList(),
            Compositions: _characterCompositions.Selections.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new PersistedCharacterComposition(pair.Key, pair.Value))
                .ToList(),
            SeatWeaponInventories: _weaponInventory.Inventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSeatWeaponInventory(pair.Key, pair.Value.Instances
                    .Select(instance => new PersistedWeaponInstance(
                        instance.Id.Value,
                        instance.Definition.Id,
                        instance.Skills.Slots.Select(slot => slot.InstalledSkillId?.Value).ToList(),
                        instance.Profile))
                    .ToList()))
                .ToList(),
            SeatArmorInventories: _armorInventory.Inventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSeatArmorInventory(pair.Key, pair.Value.Instances
                    .Select(instance => new PersistedArmorInstance(instance.Id.Value, instance.Definition.Id, instance.Profile))
                    .ToList()))
                .ToList());
        _archiveWriter(_path, document);
    }

    /// <summary>
    /// 释放档案写锁。锁由内核句柄把持：进程退出时句柄被内核回收，
    /// 崩溃留下的空锁文件不会阻塞下一次启动。
    /// </summary>
    public void Dispose()
    {
        var archiveLock = Interlocked.Exchange(ref _archiveLock, null);
        archiveLock?.Dispose();
    }
}

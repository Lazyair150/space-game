using System.Text.Json;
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
/// Persistent per-seat collection of owned character individuals. RoleCoreDefinition remains a
/// shared template; each profile is an independently addressable individual with its own saved
/// loadout. The battle roster stores references to these IDs and never creates ownership records.
/// </summary>
internal sealed class PlayerCharacterCollectionStore
{
    private const int CurrentSchemaVersion = 11;

    private sealed record PersistedDocument(
        int SchemaVersion,
        List<PlayerOwnedCharacterProfile> Characters,
        List<PersistedCharacterSkillLibrary>? CharacterSkillLibraries = null,
        List<PersistedSeatSkillInventory>? SeatSkillInventories = null,
        List<PersistedCharacterComposition>? Compositions = null,
        List<PersistedSeatWeaponInventory>? SeatWeaponInventories = null,
        List<PersistedSeatArmorInventory>? SeatArmorInventories = null);

    private sealed record PersistedCharacterSkillLibrary(string CharacterInstanceId, List<SkillInstance> Instances);
    private sealed record PersistedSeatSkillInventory(PlayerSide Owner, List<SkillInstance> Instances);
    private sealed record PersistedCharacterComposition(string CharacterInstanceId, PreparationSlotSelection Selection);
    private sealed record PersistedWeaponInstance(
        string InstanceId,
        string DefinitionId,
        List<string?>? SkillSlotInstanceIds = null,
        WeaponInstanceProfile? Profile = null);
    private sealed record PersistedSeatWeaponInventory(PlayerSide Owner, List<PersistedWeaponInstance> Instances);
    private sealed record PersistedArmorInstance(string InstanceId, string DefinitionId, ArmorInstanceProfile? Profile = null);
    private sealed record PersistedSeatArmorInventory(PlayerSide Owner, List<PersistedArmorInstance> Instances);
    private sealed record WeaponInstanceSeed(
        WeaponInstanceId Id,
        WeaponDefinition Definition,
        IReadOnlyList<string?> SkillSlotInstanceIds,
        WeaponInstanceProfile? Profile = null);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, PlayerOwnedCharacterProfile> _characters = new(StringComparer.Ordinal);
    // Composition is persisted independently from character identity and intrinsic profile.
    private readonly Dictionary<string, PreparationSlotSelection> _compositions = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, RoleCoreDefinition> _roles;
    private readonly IReadOnlyDictionary<string, SkillDefinition> _skillDefinitions;
    private readonly IReadOnlyDictionary<string, WeaponDefinition> _weaponDefinitions;
    private readonly IReadOnlyDictionary<string, ArmorDefinition> _armorDefinitions;
    private readonly IReadOnlyCollection<string> _weaponCategoryIds;
    private readonly ShapeCatalog _shapes;
    // Skill individuals belong to the player seat. Character/weapon compositions store references only.
    private readonly Dictionary<PlayerSide, List<SkillInstance>> _skillInventories = new()
    {
        [PlayerSide.Player0] = [],
        [PlayerSide.Player1] = [],
    };
    private readonly Dictionary<PlayerSide, SkillInstallationRegistry> _weaponSkillRegistries = new()
    {
        [PlayerSide.Player0] = new SkillInstallationRegistry(),
        [PlayerSide.Player1] = new SkillInstallationRegistry(),
    };
    private readonly Dictionary<PlayerSide, ArmorLibrary> _armorInventories = new()
    {
        [PlayerSide.Player0] = new ArmorLibrary(),
        [PlayerSide.Player1] = new ArmorLibrary(),
    };
    private readonly Dictionary<PlayerSide, WeaponLibrary> _weaponInventories = new()
    {
        [PlayerSide.Player0] = new WeaponLibrary(),
        [PlayerSide.Player1] = new WeaponLibrary(),
    };
    private readonly string? _path;
    private bool _archivePreserved;
    private bool _suppressWrites;

    /// <summary>
    /// Reason the on-disk collection was preserved read-only instead of being reset or rewritten.
    /// Null when the archive loaded cleanly or no archive existed.
    /// </summary>
    public string? LoadWarning { get; private set; }

    public PlayerCharacterCollectionStore(ContentPackV2 content, bool persistent, bool suppressWrites = false)
    {
        ArgumentNullException.ThrowIfNull(content);
        _roles = content.Roles.ToDictionary(role => role.Id, StringComparer.Ordinal);
        _suppressWrites = suppressWrites;
        _skillDefinitions = content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
        _weaponDefinitions = content.Weapons.ToDictionary(weapon => weapon.Id, StringComparer.Ordinal);
        _armorDefinitions = content.ArmorLibrary.ToDictionary(armor => armor.Id, StringComparer.Ordinal);
        _weaponCategoryIds = content.WeaponCategories.Select(category => category.Id).ToArray();
        _shapes = content.Shapes;
        if (persistent)
        {
            _path = Environment.GetEnvironmentVariable("ATBDUEL_CHARACTER_COLLECTION_PATH");
            if (string.IsNullOrWhiteSpace(_path))
            {
                var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _path = Path.Combine(localData, "ATBDuel", "player-characters.v1.json");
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
                // Never overwrite an unreadable archive: keep the file intact and use an
                // in-memory starter collection for this session only.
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
        => _characters.Values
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
    /// Creates a detached in-memory copy for concept rebuild and transcript preflight. Mutations
    /// to this copy never write the user's persistent collection.
    /// </summary>
    public PlayerCharacterCollectionStore CreateIsolatedCopy(ContentPackV2 content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var copy = new PlayerCharacterCollectionStore(content, persistent: false, suppressWrites: true);
        copy._characters.Clear();
        foreach (var pair in _characters)
            copy._characters.Add(pair.Key, pair.Value);
        foreach (var pair in _compositions)
            copy._compositions.Add(pair.Key, pair.Value);
        foreach (var pair in _skillInventories)
            copy._skillInventories[pair.Key] = pair.Value.ToList();
        foreach (var pair in _armorInventories)
            copy._armorInventories[pair.Key] = new ArmorLibrary(pair.Value.Instances.Select(instance =>
                new ArmorInstance(instance.Id, instance.Definition, instance.Profile)));
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            var seeds = _weaponInventories[owner].Instances.Select(instance =>
                new WeaponInstanceSeed(instance.Id, instance.Definition, GetWeaponSkillSlotIds(instance), instance.Profile));
            copy.RebuildWeaponInventory(owner, seeds);
        }
        copy._archivePreserved = _archivePreserved;
        copy.LoadWarning = LoadWarning;
        return copy;
    }

    public bool TryGet(PlayerSide owner, string characterInstanceId, out PlayerOwnedCharacterProfile character)
    {
        if (_characters.TryGetValue(characterInstanceId, out var found) && found.Owner == owner)
        {
            character = WithComposition(found);
            return true;
        }

        character = null!;
        return false;
    }

    public PlayerOwnedCharacterProfile TransferOwner(PlayerSide from, PlayerSide to, string characterInstanceId)
    {
        if (from == to)
            throw new ArgumentException("A character transfer must target the other seat.", nameof(to));
        if (!_characters.TryGetValue(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist.");
        if (character.Owner == to)
            return character;
        if (character.Owner != from)
            throw new InvalidOperationException($"Character '{characterInstanceId}' is not owned by {from}.");

        // Seat-owned skill scrolls do not follow a character transfer. Detach the old seat's
        // installation references while preserving the scroll instances in the source inventory.
        var previousComposition = _compositions.GetValueOrDefault(characterInstanceId);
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
        _characters[characterInstanceId] = transferred;
        if (transferredComposition is null)
            _compositions.Remove(characterInstanceId);
        else
            _compositions[characterInstanceId] = transferredComposition;
        try
        {
            Save();
        }
        catch
        {
            _characters[characterInstanceId] = character;
            if (previousComposition is null) _compositions.Remove(characterInstanceId);
            else _compositions[characterInstanceId] = previousComposition;
            throw;
        }
        return WithComposition(transferred);
    }

    /// <summary>Returns the one skill inventory owned by a player seat.</summary>
    public SkillLibrary GetSkillInventory(PlayerSide owner)
        => new(_skillInventories[owner]);

    public IReadOnlyDictionary<string, SkillLibrary> GetSkillLibraries(PlayerSide owner)
        => new Dictionary<string, SkillLibrary>(StringComparer.Ordinal)
        {
            [$"seat:{owner}"] = GetSkillInventory(owner),
        };

    public bool TryGetSkillInventory(PlayerSide owner, out SkillLibrary library)
    {
        library = GetSkillInventory(owner);
        return true;
    }

    public void SaveSkillInventory(PlayerSide owner, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; skill inventory edits are disabled until it is repaired.");
        var instances = library.Instances.Select(instance => instance.Validate()).ToList();
        var otherSeat = owner == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
        var otherIds = _skillInventories[otherSeat].Select(instance => instance.Id).ToHashSet();
        var seen = new HashSet<SkillInstanceId>();
        foreach (var instance in instances)
        {
            if (!_skillDefinitions.TryGetValue(instance.DefinitionId, out var definition)
                || definition.Kind != instance.Kind)
                throw new InvalidOperationException($"Skill instance '{instance.Id}' references an unknown or incompatible skill definition.");
            if (!seen.Add(instance.Id) || otherIds.Contains(instance.Id))
                throw new InvalidOperationException($"Skill instance '{instance.Id}' is already owned by another inventory.");
        }

        var previous = _skillInventories[owner];
        _skillInventories[owner] = instances;
        try { Save(); }
        catch { _skillInventories[owner] = previous; throw; }
    }

    public WeaponLibrary GetWeaponInventory(PlayerSide owner)
        => _weaponInventories[owner];

    public ArmorLibrary GetArmorInventory(PlayerSide owner)
        => _armorInventories[owner];

    public IReadOnlyList<HostOwnedArmorDto> GetArmorsFor(PlayerSide owner)
        => _armorInventories[owner].Instances.Select(instance => new HostOwnedArmorDto(
            instance.Id.Value, instance.Definition.Id, instance.Profile.Name, instance.Profile)).ToArray();

    public ArmorInstance CreateArmorInstance(PlayerSide owner, string definitionId, string? instanceId = null)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; armor inventory edits are disabled until it is repaired.");
        if (!_armorDefinitions.TryGetValue(definitionId, out var definition))
            throw new ArgumentException($"Unknown armor definition '{definitionId}'.", nameof(definitionId));
        var id = new ArmorInstanceId(string.IsNullOrWhiteSpace(instanceId) ? $"armor:{Guid.NewGuid():N}" : instanceId.Trim());
        if (_armorInventories[owner].Contains(id)
            || _armorInventories[owner == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0].Contains(id))
            throw new InvalidOperationException($"Armor instance '{id}' already exists in a player inventory.");
        var previous = _armorInventories[owner];
        _armorInventories[owner] = previous.Add(new ArmorInstance(id, definition));
        try { Save(); }
        catch { _armorInventories[owner] = previous; throw; }
        _armorInventories[owner].TryGet(id, out var created);
        return created;
    }

    public ArmorInstance UpdateArmorProfile(PlayerSide owner, ArmorInstanceId id, ArmorInstanceProfile profile)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; armor inventory edits are disabled until it is repaired.");
        if (!_armorInventories[owner].TryGet(id, out var existing))
            throw new InvalidOperationException($"Armor instance '{id}' is not in the {owner} inventory.");
        var updated = new ArmorInstance(id, existing.Definition, profile);
        var previous = _armorInventories[owner];
        _armorInventories[owner] = previous.Replace(updated);
        try { Save(); }
        catch { _armorInventories[owner] = previous; throw; }
        return updated;
    }

    public void RemoveArmorInstance(PlayerSide owner, ArmorInstanceId id)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; armor inventory edits are disabled until it is repaired.");
        if (!_armorInventories[owner].TryGet(id, out _))
            throw new InvalidOperationException($"Armor instance '{id}' is not in the {owner} inventory.");
        if (_compositions.Values.Any(selection => (selection.ArmorInstanceIds ?? []).Contains(id.Value, StringComparer.Ordinal)))
            throw new InvalidOperationException($"Armor instance '{id}' is still installed in a character composition.");
        var previous = _armorInventories[owner];
        _armorInventories[owner] = previous.Remove(id);
        try { Save(); }
        catch { _armorInventories[owner] = previous; throw; }
    }

    public PreparationSlotSelection PrepareLoadout(PlayerSide owner, PreparationSlotSelection selection)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; loadout edits are disabled until it is repaired.");
        if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId) || !TryGet(owner, selection.CharacterInstanceId, out _))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");
        var previous = _armorInventories[owner];
        var normalized = EnsureArmorInstances(owner, selection.CharacterInstanceId, selection);
        try { Save(); }
        catch { _armorInventories[owner] = previous; throw; }
        return normalized;
    }

    public IReadOnlyList<HostOwnedWeaponDto> GetWeaponsFor(PlayerSide owner)
        => _weaponInventories[owner].Instances
            .Select(instance => new HostOwnedWeaponDto(
                instance.Id.Value,
                instance.Definition.Id,
                instance.Profile.Name,
                instance.Definition.Category,
                instance.Definition.SkillSlotCapacity,
                GetWeaponSkillIds(instance),
                instance.Profile))
            .ToArray();


    public WeaponInstance UpdateWeaponProfile(PlayerSide owner, WeaponInstanceId id, WeaponInstanceProfile profile)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; weapon inventory edits are disabled until it is repaired.");
        if (!_weaponInventories[owner].TryGet(id, out var instance))
            throw new InvalidOperationException($"Weapon instance '{id}' is not in the {owner} inventory.");
        var previous = instance.Profile;
        instance.UpdateProfile(profile);
        try
        {
            Save();
            return instance;
        }
        catch
        {
            instance.UpdateProfile(previous);
            throw;
        }
    }

    public WeaponInstance CreateWeaponInstance(
        PlayerSide owner,
        string definitionId,
        string? instanceId = null,
        IReadOnlyList<string?>? skillSlotInstanceIds = null)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; weapon inventory edits are disabled until it is repaired.");
        if (!_weaponDefinitions.TryGetValue(definitionId, out var definition))
            throw new ArgumentException($"Unknown weapon definition '{definitionId}'.", nameof(definitionId));

        var id = new WeaponInstanceId(string.IsNullOrWhiteSpace(instanceId)
            ? $"weapon:{Guid.NewGuid():N}"
            : instanceId.Trim());
        if (_weaponInventories[owner].Contains(id)
            || _weaponInventories[owner == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0].Contains(id))
            throw new InvalidOperationException($"Weapon instance '{id}' already exists in a player inventory.");

        var previous = _weaponInventories[owner];
        var previousRegistry = _weaponSkillRegistries[owner];
        var seeds = previous.Instances.Select(instance =>
            new WeaponInstanceSeed(instance.Id, instance.Definition, GetWeaponSkillSlotIds(instance), instance.Profile))
            .Append(new WeaponInstanceSeed(id, definition, skillSlotInstanceIds ?? []));
        try
        {
            RebuildWeaponInventory(owner, seeds);
            Save();
        }
        catch
        {
            _weaponInventories[owner] = previous;
            _weaponSkillRegistries[owner] = previousRegistry;
            throw;
        }
        _weaponInventories[owner].TryGet(id, out var created);
        return created;
    }

    public void RemoveWeaponInstance(PlayerSide owner, WeaponInstanceId id)
    {
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; weapon inventory edits are disabled until it is repaired.");
        if (!_weaponInventories[owner].TryGet(id, out _))
            throw new InvalidOperationException($"Weapon instance '{id}' is not in the {owner} inventory.");
        if (_compositions.Values.Any(selection =>
            selection.CurrentWeaponInstanceId == id.Value || selection.ReserveWeaponInstanceId == id.Value))
            throw new InvalidOperationException($"Weapon instance '{id}' is still installed in a character composition.");

        var previous = _weaponInventories[owner];
        var previousRegistry = _weaponSkillRegistries[owner];
        var seeds = previous.Instances.Where(instance => instance.Id != id).Select(instance =>
            new WeaponInstanceSeed(instance.Id, instance.Definition, GetWeaponSkillSlotIds(instance), instance.Profile));
        try
        {
            RebuildWeaponInventory(owner, seeds);
            Save();
        }
        catch
        {
            _weaponInventories[owner] = previous;
            _weaponSkillRegistries[owner] = previousRegistry;
            throw;
        }
    }

    // Compatibility adapter for older Host routes: the character ID identifies the seat only;
    // it does not own or partition the returned inventory.
    public bool TryGetCharacterSkillLibrary(string characterInstanceId, out SkillLibrary library)
    {
        if (_characters.TryGetValue(characterInstanceId, out var character))
        {
            library = GetSkillInventory(character.Owner);
            return true;
        }
        library = null!;
        return false;
    }

    public void SaveCharacterSkillLibrary(string characterInstanceId, SkillLibrary library)
    {
        if (!_characters.TryGetValue(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist in the collection.");
        SaveSkillInventory(character.Owner, library);
    }

    /// <summary>
    /// Moves one existing scroll between character inventories without changing its identity or
    /// nested orders. The library key is the ownership relation; the SkillInstanceId is global.
    /// </summary>
    public bool IsSkillInstanceUniquelyHeldBy(string characterInstanceId, SkillInstanceId skillInstanceId)
    {
        return _characters.TryGetValue(characterInstanceId, out var character)
            && _skillInventories[character.Owner].Count(instance => instance.Id == skillInstanceId) == 1;
    }

    public void TransferSkillInstance(string sourceCharacterInstanceId, string targetCharacterInstanceId, SkillInstanceId skillInstanceId)
        => throw new InvalidOperationException("Skill instances belong to the player seat inventory. Install or uninstall the instance instead of transferring it between characters.");

    public void RemoveSkillInstance(string characterInstanceId, SkillInstanceId skillInstanceId)
    {
        if (!_characters.TryGetValue(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist in the collection.");
        RemoveSkillInstance(character.Owner, skillInstanceId);
    }

    public void RemoveSkillInstance(PlayerSide owner, SkillInstanceId skillInstanceId)
    {
        var library = GetSkillInventory(owner);
        if (!library.Contains(skillInstanceId))
            throw new InvalidOperationException($"Skill instance '{skillInstanceId}' is not in the {owner} inventory.");

        var previousInventory = _skillInventories[owner];
        var previousCompositions = _compositions.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var previousWeapons = _weaponInventories[owner];
        var previousRegistry = _weaponSkillRegistries[owner];
        _skillInventories[owner] = library.Remove(skillInstanceId).Instances.ToList();
        foreach (var pair in _compositions.ToArray())
        {
            if (!_characters.TryGetValue(pair.Key, out var host) || host.Owner != owner)
                continue;
            var composition = pair.Value;
            var characterSkillIds = (composition.CharacterSkillInstanceIds ?? [])
                .Where(id => !string.Equals(id, skillInstanceId.Value, StringComparison.Ordinal))
                .ToArray();
            _compositions[pair.Key] = composition with { CharacterSkillInstanceIds = characterSkillIds };
        }

        var weaponSeeds = _weaponInventories[owner].Instances.Select(instance =>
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
            _skillInventories[owner] = previousInventory;
            _weaponInventories[owner] = previousWeapons;
            _weaponSkillRegistries[owner] = previousRegistry;
            _compositions.Clear();
            foreach (var pair in previousCompositions)
                _compositions[pair.Key] = pair.Value;
            throw;
        }
    }

    public PlayerOwnedCharacterProfile Create(PlayerSide owner, string roleId, string? name)
    {
        if (!_roles.TryGetValue(roleId, out var role))
            throw new ArgumentException($"Unknown role template '{roleId}'.", nameof(roleId));

        var ordinal = _characters.Values.Count(character => character.Owner == owner && character.RoleId == roleId) + 1;
        var displayName = string.IsNullOrWhiteSpace(name) ? $"{role.Name} #{ordinal}" : name.Trim();
        if (displayName.Length > 48)
            throw new ArgumentException("Character name cannot exceed 48 characters.", nameof(name));

        var id = "char-" + Guid.NewGuid().ToString("N");
        var character = new PlayerOwnedCharacterProfile(
            id, owner, role.Id, displayName, null, CharacterInstanceProfile.FromDefinition(role));
        _ = character.Instance;
        _characters.Add(id, character);
        Save();
        return WithComposition(character);
    }

    /// <summary>Drops the independent composition after the character's lineup slot is cleared.</summary>
    public void ClearLoadout(PlayerSide owner, string characterInstanceId)
    {
        if (!TryGet(owner, characterInstanceId, out _)
            || !_compositions.Remove(characterInstanceId, out var previous))
            return;
        try { Save(); }
        catch
        {
            _compositions[characterInstanceId] = previous;
            throw;
        }
    }

    public void SaveLoadout(PlayerSide owner, PreparationSlotSelection selection)
    {
        if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId)
            || !TryGet(owner, selection.CharacterInstanceId, out var character))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");

        if (!string.Equals(character.RoleId, selection.RoleId, StringComparison.Ordinal))
            throw new InvalidOperationException("A character's role template cannot be changed by editing its composition.");

        var previous = _compositions.GetValueOrDefault(character.CharacterInstanceId);
        var previousWeapons = _weaponInventories[owner];
        var previousRegistry = _weaponSkillRegistries[owner];
        var previousArmors = _armorInventories[owner];
        try
        {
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

            _compositions[character.CharacterInstanceId] = normalized with
            {
                CurrentWeaponSkillInstanceIds = [],
                ReserveWeaponSkillInstanceIds = [],
            };
            Save();
        }
        catch
        {
            _weaponInventories[owner] = previousWeapons;
            _weaponSkillRegistries[owner] = previousRegistry;
            _armorInventories[owner] = previousArmors;
            if (previous is null) _compositions.Remove(character.CharacterInstanceId);
            else _compositions[character.CharacterInstanceId] = previous;
            throw;
        }
    }

    public PlayerOwnedCharacterProfile UpdateProfile(
        PlayerSide owner,
        string characterInstanceId,
        CharacterInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (_archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; profile edits are disabled until it is repaired.");
        if (!TryGet(owner, characterInstanceId, out var character))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");
        var normalized = profile.Validate(_roles[character.RoleId], _shapes, _weaponCategoryIds);
        var updated = character with { Profile = normalized, Loadout = null };
        _ = updated.Instance;
        _characters[characterInstanceId] = updated;
        try
        {
            Save();
            return WithComposition(updated);
        }
        catch
        {
            _characters[characterInstanceId] = character with { Loadout = null };
            throw;
        }
    }

    private void Load()
    {
        var json = File.ReadAllText(_path!);
        var document = JsonSerializer.Deserialize<PersistedDocument>(json, SerializerOptions);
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
            if (!_characters.TryAdd(normalizedCharacter.CharacterInstanceId, normalizedCharacter))
            {
                PreserveArchive("archive.character.invalid");
                continue;
            }

            if (inlineLoadout is not null)
            {
                if (document.SchemaVersion >= CurrentSchemaVersion
                    || !string.Equals(inlineLoadout.CharacterInstanceId, character.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(inlineLoadout.RoleId, character.RoleId, StringComparison.Ordinal)
                    || !_compositions.TryAdd(character.CharacterInstanceId, inlineLoadout))
                {
                    _characters.Remove(character.CharacterInstanceId);
                    _compositions.Remove(character.CharacterInstanceId);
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
                    || !_characters.TryGetValue(persisted.CharacterInstanceId, out var host)
                    || persisted.Selection is null
                    || !string.Equals(persisted.Selection.CharacterInstanceId, persisted.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(persisted.Selection.RoleId, host.RoleId, StringComparison.Ordinal)
                    || !_compositions.TryAdd(persisted.CharacterInstanceId, persisted.Selection))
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
                    _skillInventories[persisted.Owner] = SkillInventoryFactory.Reconcile(_skillDefinitions.Values, valid).Instances.ToList();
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
                    || !_characters.TryGetValue(persisted.CharacterInstanceId, out var character))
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
                var merged = _skillInventories[character.Owner].Concat(valid).ToArray();
                try
                {
                    _skillInventories[character.Owner] = SkillInventoryFactory.Reconcile(_skillDefinitions.Values, merged).Instances.ToList();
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
                _skillInventories[owner] = CharacterSkillLibrary
                    .BuildFresh($"seat:{owner}", _skillDefinitions.Values)
                    .Instances.ToList();
            }
        }

        if (_characters.Count == 0)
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
                    _weaponInventories[persisted.Owner] = new WeaponLibrary();
                    _weaponSkillRegistries[persisted.Owner] = new SkillInstallationRegistry();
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
            foreach (var pair in _compositions.ToArray())
            {
                if (!_characters.TryGetValue(pair.Key, out var host))
                    continue;
                try
                {
                    _compositions[pair.Key] = EnsureWeaponInstances(host.Owner, pair.Key, pair.Value, migrateLegacyIds: true);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    _compositions.Remove(pair.Key);
                    PreserveArchive("archive.composition.weaponMigrationInvalid");
                }
            }
        }

        if (migratedWeaponSkillSchema)
            MigrateWeaponSkillSlotsFromCompositions();
        else
        {
            foreach (var pair in _compositions)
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
                _armorInventories[persisted.Owner] = new ArmorLibrary(instances);
            }
            foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
                if (!loadedArmorOwners.Contains(owner)) PreserveArchive($"archive.armorInventory.missing:{owner}");
        }
        else
        {
            foreach (var pair in _compositions.ToArray())
            {
                if (!_characters.TryGetValue(pair.Key, out var host)) continue;
                try { _compositions[pair.Key] = EnsureArmorInstances(host.Owner, pair.Key, pair.Value, migrateLegacyIds: true); }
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

    private PlayerOwnedCharacterProfile WithComposition(PlayerOwnedCharacterProfile character)
    {
        if (!_compositions.TryGetValue(character.CharacterInstanceId, out var selection))
            return character with { Loadout = null };
        return character with
        {
            Loadout = selection with
            {
                CurrentWeaponSkillInstanceIds = ResolveWeaponSkills(character.Owner, selection.CurrentWeaponInstanceId),
                ReserveWeaponSkillInstanceIds = ResolveWeaponSkills(character.Owner, selection.ReserveWeaponInstanceId),
            },
        };
    }

    private IReadOnlyList<string> ResolveWeaponSkills(PlayerSide owner, string? instanceId)
        => !string.IsNullOrWhiteSpace(instanceId)
            && _weaponInventories[owner].TryGet(new WeaponInstanceId(instanceId), out var weapon)
                ? GetWeaponSkillIds(weapon)
                : [];

    private PreparationSlotSelection EnsureWeaponInstances(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection,
        bool migrateLegacyIds = false)
    {
        string? Ensure(string? definitionId, string? instanceId, string slot)
        {
            if (string.IsNullOrWhiteSpace(definitionId))
            {
                if (!string.IsNullOrWhiteSpace(instanceId))
                    throw new InvalidOperationException("A weapon instance reference cannot exist without a weapon definition.");
                return null;
            }
            if (!_weaponDefinitions.TryGetValue(definitionId, out var definition))
                throw new InvalidOperationException($"Unknown weapon definition '{definitionId}'.");
            var id = migrateLegacyIds
                ? $"weapon:migrated:{owner}:{characterInstanceId}:{slot}:{definitionId}"
                : string.IsNullOrWhiteSpace(instanceId)
                    ? $"weapon:{Guid.NewGuid():N}"
                    : instanceId.Trim();
            var key = new WeaponInstanceId(id);
            if (_compositions.Any(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
                && (pair.Value.CurrentWeaponInstanceId == id || pair.Value.ReserveWeaponInstanceId == id)))
                throw new InvalidOperationException($"Weapon instance '{id}' is already installed on another character.");
            if (_weaponInventories[owner].TryGet(key, out var existing))
            {
                if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Weapon instance '{id}' points to a different definition.");
            }
            else
            {
                _weaponInventories[owner] = _weaponInventories[owner].Add(
                    new WeaponInstance(key, definition, _weaponSkillRegistries[owner]));
            }
            return id;
        }

        var currentId = Ensure(selection.CurrentWeaponId, selection.CurrentWeaponInstanceId, "current");
        var reserveId = Ensure(selection.ReserveWeaponId, selection.ReserveWeaponInstanceId, "reserve");
        if (currentId is not null && currentId == reserveId)
            throw new InvalidOperationException("Current and reserve weapon slots must reference different weapon instances.");
        return selection with { CurrentWeaponInstanceId = currentId, ReserveWeaponInstanceId = reserveId };
    }

    private static IReadOnlyList<string> GetWeaponSkillIds(WeaponInstance instance)
        => instance.Skills.Slots
            .Where(slot => slot.InstalledSkillId is not null)
            .Select(slot => slot.InstalledSkillId!.Value.Value)
            .ToArray();

    private static IReadOnlyList<string?> GetWeaponSkillSlotIds(WeaponInstance instance)
        => instance.Skills.Slots
            .Select(slot => slot.InstalledSkillId?.Value)
            .ToArray();

    private WeaponInstance BuildWeaponInstance(
        PlayerSide owner,
        WeaponInstanceSeed seed,
        SkillInstallationRegistry registry,
        SkillLibrary inventory)
    {
        var instance = new WeaponInstance(seed.Id, seed.Definition, registry, seed.Profile);
        if (seed.SkillSlotInstanceIds.Count > instance.Skills.Capacity)
            throw new InvalidOperationException($"Weapon '{seed.Id}' has more skill assignments than its slot capacity.");
        for (var index = 0; index < seed.SkillSlotInstanceIds.Count; index++)
        {
            var rawId = seed.SkillSlotInstanceIds[index];
            if (rawId is null)
                continue;
            if (string.IsNullOrWhiteSpace(rawId))
                throw new InvalidOperationException($"Weapon '{seed.Id}' contains an empty skill instance reference.");
            var result = instance.Skills.Install(index, new SkillInstanceId(rawId), inventory);
            if (!result.Accepted)
                throw new InvalidOperationException($"Weapon '{seed.Id}' cannot install skill '{rawId}': {result.Reject}.");
        }
        return instance;
    }

    private void RebuildWeaponInventory(PlayerSide owner, IEnumerable<WeaponInstanceSeed> seeds)
    {
        var registry = new SkillInstallationRegistry();
        var inventory = GetSkillInventory(owner);
        var instances = seeds.Select(seed => BuildWeaponInstance(owner, seed, registry, inventory)).ToArray();
        _weaponSkillRegistries[owner] = registry;
        _weaponInventories[owner] = new WeaponLibrary(instances);
    }

    private void ValidateCompositionSkillInstallation(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection)
    {
        var characterIds = selection.CharacterSkillInstanceIds ?? [];
        var currentWeaponIds = selection.CurrentWeaponSkillInstanceIds ?? [];
        var reserveWeaponIds = selection.ReserveWeaponSkillInstanceIds ?? [];
        var desired = characterIds.Concat(currentWeaponIds).Concat(reserveWeaponIds).ToArray();
        if (desired.Any(string.IsNullOrWhiteSpace)
            || desired.Distinct(StringComparer.Ordinal).Count() != desired.Length)
            throw new InvalidOperationException("A skill instance must be installed in at most one slot.");

        foreach (var rawId in characterIds)
        {
            if (!_skillInventories[owner].Any(instance =>
                instance.Id.Value == rawId && instance.Kind == SkillKind.Character))
                throw new InvalidOperationException($"Character skill '{rawId}' is not a character skill held by {owner}.");
        }
        foreach (var rawId in currentWeaponIds.Concat(reserveWeaponIds))
        {
            if (!_skillInventories[owner].Any(instance =>
                instance.Id.Value == rawId && instance.Kind == SkillKind.Weapon))
                throw new InvalidOperationException($"Weapon skill '{rawId}' is not a weapon skill held by {owner}.");
        }

        var installedOnOtherCharacters = _compositions
            .Where(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
                && _characters.TryGetValue(pair.Key, out var host)
                && host.Owner == owner)
            .SelectMany(pair => pair.Value.CharacterSkillInstanceIds ?? [])
            .ToHashSet(StringComparer.Ordinal);
        if (characterIds.Any(installedOnOtherCharacters.Contains)
            || currentWeaponIds.Concat(reserveWeaponIds).Any(installedOnOtherCharacters.Contains))
            throw new InvalidOperationException("A skill instance is already installed on another character.");

        var selectedWeapons = new HashSet<string>(StringComparer.Ordinal);
        if (selection.CurrentWeaponInstanceId is { } current) selectedWeapons.Add(current);
        if (selection.ReserveWeaponInstanceId is { } reserve) selectedWeapons.Add(reserve);
        var installedOnOtherWeapons = _weaponInventories[owner].Instances
            .Where(instance => !selectedWeapons.Contains(instance.Id.Value))
            .SelectMany(GetWeaponSkillIds)
            .ToHashSet(StringComparer.Ordinal);
        if (desired.Any(installedOnOtherWeapons.Contains))
            throw new InvalidOperationException("A skill instance is already installed on another weapon individual.");
    }

    private void SetWeaponSkillSlots(PlayerSide owner, WeaponInstanceId weaponId, IReadOnlyList<string>? skillInstanceIds)
    {
        if (!_weaponInventories[owner].TryGet(weaponId, out var target))
            throw new InvalidOperationException($"Weapon instance '{weaponId}' is not in the {owner} inventory.");
        var ids = (skillInstanceIds ?? []).Select(id => (string?)id).ToArray();
        if (ids.Length > target.Skills.Capacity)
            throw new InvalidOperationException($"Weapon instance '{weaponId}' has only {target.Skills.Capacity} skill slots.");

        var seeds = _weaponInventories[owner].Instances.Select(instance =>
            new WeaponInstanceSeed(
                instance.Id,
                instance.Definition,
                instance.Id == weaponId ? ids : GetWeaponSkillSlotIds(instance), instance.Profile));
        RebuildWeaponInventory(owner, seeds);
    }

    private void MigrateWeaponSkillSlotsFromCompositions()
    {
        foreach (var pair in _compositions.ToArray())
        {
            if (!_characters.TryGetValue(pair.Key, out var host))
                continue;
            var selection = pair.Value;
            try
            {
                if ((selection.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0)
                {
                    if (string.IsNullOrWhiteSpace(selection.CurrentWeaponInstanceId))
                        throw new InvalidOperationException("Current weapon skill assignments have no weapon instance reference.");
                    SetWeaponSkillSlots(host.Owner, new WeaponInstanceId(selection.CurrentWeaponInstanceId), selection.CurrentWeaponSkillInstanceIds);
                }
                if ((selection.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                {
                    if (string.IsNullOrWhiteSpace(selection.ReserveWeaponInstanceId))
                        throw new InvalidOperationException("Reserve weapon skill assignments have no weapon instance reference.");
                    SetWeaponSkillSlots(host.Owner, new WeaponInstanceId(selection.ReserveWeaponInstanceId), selection.ReserveWeaponSkillInstanceIds);
                }
                _compositions[pair.Key] = selection with
                {
                    CurrentWeaponSkillInstanceIds = [],
                    ReserveWeaponSkillInstanceIds = [],
                };
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                _compositions.Remove(pair.Key);
                PreserveArchive("archive.composition.weaponSkillsInvalid");
            }
        }
    }

    private PreparationSlotSelection EnsureArmorInstances(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection,
        bool migrateLegacyIds = false)
    {
        var requestedIds = migrateLegacyIds ? null : selection.ArmorInstanceIds;
        var definitions = requestedIds is not null
            ? requestedIds.Select(id => _armorInventories[owner].TryGet(new ArmorInstanceId(id), out var existing) ? existing.Definition.Id : null).ToArray()
            : (selection.ArmorIds ?? _roles[selection.RoleId].Defaults?.ArmorIds ?? []).ToArray();
        var result = new List<string>(definitions.Length);
        var previousIds = _compositions.TryGetValue(characterInstanceId, out var old)
            ? old.ArmorInstanceIds ?? [] : [];
        for (var index = 0; index < definitions.Length; index++)
        {
            var definitionId = definitions[index];
            if (string.IsNullOrWhiteSpace(definitionId))
                throw new InvalidOperationException("Armor instance references must resolve to a known armor definition.");
            if (!_armorDefinitions.TryGetValue(definitionId, out var definition))
                throw new InvalidOperationException($"Unknown armor definition '{definitionId}'.");
            string id;
            if (requestedIds is not null)
            {
                id = requestedIds[index];
                if (!_armorInventories[owner].TryGet(new ArmorInstanceId(id), out var existing)
                    || !string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Armor instance '{id}' is missing from the {owner} inventory or references a different definition.");
            }
            else if (index < previousIds.Count
                && _armorInventories[owner].TryGet(new ArmorInstanceId(previousIds[index]), out var previous)
                && string.Equals(previous.Definition.Id, definitionId, StringComparison.Ordinal))
            {
                id = previous.Id.Value;
            }
            else
            {
                id = migrateLegacyIds
                    ? $"armor:migrated:{owner}:{characterInstanceId}:{index + 1}:{definitionId}"
                    : $"armor:{Guid.NewGuid():N}";
                var key = new ArmorInstanceId(id);
                if (_armorInventories[owner].Contains(key))
                    throw new InvalidOperationException($"Armor migration generated duplicate instance id '{id}'.");
                _armorInventories[owner] = _armorInventories[owner].Add(new ArmorInstance(key, definition));
            }
            result.Add(id);
        }
        return selection with { ArmorIds = definitions!, ArmorInstanceIds = result };
    }

    private void ValidateCompositionArmorReferences(PlayerSide owner, string characterInstanceId, PreparationSlotSelection selection)
    {
        var ids = selection.ArmorInstanceIds ?? [];
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new InvalidOperationException("A character composition cannot install the same armor individual more than once.");
        foreach (var id in ids)
            if (!_armorInventories[owner].TryGet(new ArmorInstanceId(id), out var armor)
                || !(selection.ArmorIds ?? []).Contains(armor.Definition.Id, StringComparer.Ordinal))
                throw new InvalidOperationException($"Armor instance '{id}' does not belong to the {owner} inventory or match the selected definition.");
        if (_compositions.Any(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
            && _characters.TryGetValue(pair.Key, out var host) && host.Owner == owner
            && (pair.Value.ArmorInstanceIds ?? []).Any(ids.Contains)))
            throw new InvalidOperationException("An armor individual is already installed on another character.");
    }

    private void ValidateCompositionArmorReferences()
    {
        var equipped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in _compositions)
        {
            if (!_characters.TryGetValue(pair.Key, out var host))
            { PreserveArchive("archive.composition.armorHostMissing"); continue; }
            var ids = pair.Value.ArmorInstanceIds ?? [];
            if (ids.Count != (pair.Value.ArmorIds?.Count ?? 0))
                PreserveArchive("archive.composition.armorCountMismatch");
            if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
                PreserveArchive("archive.composition.armorDuplicate");
            for (var index = 0; index < ids.Count; index++)
            {
                var id = ids[index];
                if (!_armorInventories[host.Owner].TryGet(new ArmorInstanceId(id), out var armor)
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
        foreach (var pair in _compositions)
        {
            if (!_characters.TryGetValue(pair.Key, out var host))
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
                    || !_weaponInventories[host.Owner].TryGet(new WeaponInstanceId(instanceId), out var weapon)
                    || !string.Equals(weapon.Definition.Id, definitionId, StringComparison.Ordinal)
                    || !equipped.Add(weapon.Id))
                    PreserveArchive("archive.composition.weaponReferenceInvalid");
            }
        }
    }

    private void ValidateCompositionSkillReferences()
    {
        var installed = new HashSet<SkillInstanceId>();
        foreach (var pair in _compositions)
        {
            if (!_characters.TryGetValue(pair.Key, out var host))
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
                if (!_skillInventories[host.Owner].Any(instance => instance.Id == id && instance.Kind == SkillKind.Character))
                    PreserveArchive("archive.composition.characterSkillMissingOrWrongKind");
                if (!installed.Add(id))
                    PreserveArchive("archive.composition.skillInstalledMoreThanOnce");
            }
        }

        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            foreach (var weapon in _weaponInventories[owner].Instances)
            {
                foreach (var slot in weapon.Skills.Slots)
                {
                    if (slot.InstalledSkillId is not { } id)
                        continue;
                    if (!_skillInventories[owner].Any(instance => instance.Id == id && instance.Kind == SkillKind.Weapon))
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

    /// <summary>Repairs each seat inventory while preserving intentionally empty inventories.</summary>
    private void ReconcileSkillInventories()
    {
        var changed = false;
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            var existing = _skillInventories[owner];
            var reconciled = SkillInventoryFactory.Reconcile(_skillDefinitions.Values, existing).Instances.ToList();
            if (!SameInstances(existing, reconciled))
            {
                _skillInventories[owner] = reconciled;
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
            _skillInventories[owner] = CharacterSkillLibrary
                .BuildFresh($"seat:{owner}", _skillDefinitions.Values)
                .Instances.ToList();
            foreach (var role in _roles.Values.OrderBy(role => role.Id, StringComparer.Ordinal))
            {
                var id = "char-" + Guid.NewGuid().ToString("N");
                var character = new PlayerOwnedCharacterProfile(
                    id, owner, role.Id, role.Name, null, CharacterInstanceProfile.FromDefinition(role));
                _ = character.Instance;
                _characters.Add(id, character);
            }
        }
    }

    /// <summary>Re-enables durable writes after a replay candidate has been verified and adopted.</summary>
    public void ResumePersistence()
    {
        _suppressWrites = false;
        Save();
    }

    private void Save()
    {
        if (_path is null || _archivePreserved || _suppressWrites)
            return;

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var document = new PersistedDocument(CurrentSchemaVersion, _characters.Values
            .Select(character => character with { Loadout = null })
            .OrderBy(character => character.Owner)
            .ThenBy(character => character.CharacterInstanceId, StringComparer.Ordinal)
            .ToList(),
            SeatSkillInventories: _skillInventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSeatSkillInventory(pair.Key, pair.Value))
                .ToList(),
            Compositions: _compositions.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new PersistedCharacterComposition(pair.Key, pair.Value))
                .ToList(),
            SeatWeaponInventories: _weaponInventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSeatWeaponInventory(pair.Key, pair.Value.Instances
                    .Select(instance => new PersistedWeaponInstance(
                        instance.Id.Value,
                        instance.Definition.Id,
                        instance.Skills.Slots.Select(slot => slot.InstalledSkillId?.Value).ToList(),
                        instance.Profile))
                    .ToList()))
                .ToList(),
            SeatArmorInventories: _armorInventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSeatArmorInventory(pair.Key, pair.Value.Instances
                    .Select(instance => new PersistedArmorInstance(instance.Id.Value, instance.Definition.Id, instance.Profile))
                    .ToList()))
                .ToList());
        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(document, SerializerOptions));
            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}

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
    private const int CurrentSchemaVersion = 5;

    private sealed record PersistedDocument(
        int SchemaVersion,
        List<PlayerOwnedCharacterProfile> Characters,
        List<PersistedCharacterSkillLibrary>? CharacterSkillLibraries = null);

    private sealed record PersistedCharacterSkillLibrary(string CharacterInstanceId, List<SkillInstance> Instances);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, PlayerOwnedCharacterProfile> _characters = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, RoleCoreDefinition> _roles;
    private readonly IReadOnlyDictionary<string, SkillDefinition> _skillDefinitions;
    private readonly IReadOnlyCollection<string> _weaponCategoryIds;
    private readonly ShapeCatalog _shapes;
    // Skill individuals belong to character individuals; the library is keyed by character instance id.
    private readonly Dictionary<string, List<SkillInstance>> _skillLibraries = new(StringComparer.Ordinal);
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
                character.Loadout,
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
        copy._skillLibraries.Clear();
        foreach (var pair in _characters)
            copy._characters.Add(pair.Key, pair.Value);
        foreach (var pair in _skillLibraries)
            copy._skillLibraries.Add(pair.Key, pair.Value.ToList());
        copy._archivePreserved = _archivePreserved;
        copy.LoadWarning = LoadWarning;
        return copy;
    }

    public bool TryGet(PlayerSide owner, string characterInstanceId, out PlayerOwnedCharacterProfile character)
    {
        if (_characters.TryGetValue(characterInstanceId, out var found) && found.Owner == owner)
        {
            character = found;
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

        var transferred = character with { Owner = to };
        _characters[characterInstanceId] = transferred;
        Save();
        return transferred;
    }

    /// <summary>Per-character skill libraries owned by one seat, keyed by character instance id.</summary>
    public IReadOnlyDictionary<string, SkillLibrary> GetSkillLibraries(PlayerSide owner)
    {
        var result = new Dictionary<string, SkillLibrary>(StringComparer.Ordinal);
        foreach (var character in _characters.Values.Where(character => character.Owner == owner))
        {
            if (_skillLibraries.TryGetValue(character.CharacterInstanceId, out var instances))
            {
                result[character.CharacterInstanceId] = new SkillLibrary(instances);
            }
        }

        return result;
    }

    public bool TryGetCharacterSkillLibrary(string characterInstanceId, out SkillLibrary library)
    {
        if (_characters.ContainsKey(characterInstanceId)
            && _skillLibraries.TryGetValue(characterInstanceId, out var instances))
        {
            library = new SkillLibrary(instances);
            return true;
        }

        library = null!;
        return false;
    }

    public void SaveCharacterSkillLibrary(string characterInstanceId, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (!_characters.ContainsKey(characterInstanceId))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist in the collection.");
        var instances = library.Instances.ToList();
        foreach (var instance in instances)
        {
            if (!_skillDefinitions.ContainsKey(instance.DefinitionId))
                throw new InvalidOperationException($"Skill instance '{instance.Id}' references an unknown skill definition.");
            if (_skillLibraries.Any(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
                && pair.Value.Any(existing => existing.Id == instance.Id)))
                throw new InvalidOperationException($"Skill instance '{instance.Id}' is already owned by another character.");
        }

        _skillLibraries[characterInstanceId] = instances;
        Save();
    }

    /// <summary>
    /// Moves one existing scroll between character inventories without changing its identity or
    /// nested orders. The library key is the ownership relation; the SkillInstanceId is global.
    /// </summary>
    public bool IsSkillInstanceUniquelyHeldBy(string characterInstanceId, SkillInstanceId skillInstanceId)
    {
        var holders = _skillLibraries
            .Where(pair => pair.Value.Any(instance => instance.Id == skillInstanceId))
            .Select(pair => pair.Key)
            .ToArray();
        return holders.Length == 1
            && string.Equals(holders[0], characterInstanceId, StringComparison.Ordinal);
    }

    public void TransferSkillInstance(string sourceCharacterInstanceId, string targetCharacterInstanceId, SkillInstanceId skillInstanceId)
    {
        if (string.IsNullOrWhiteSpace(sourceCharacterInstanceId)
            || string.IsNullOrWhiteSpace(targetCharacterInstanceId)
            || string.Equals(sourceCharacterInstanceId, targetCharacterInstanceId, StringComparison.Ordinal))
            throw new ArgumentException("A scroll transfer requires two different character individuals.");
        if (!_characters.TryGetValue(sourceCharacterInstanceId, out var sourceCharacter)
            || !_characters.ContainsKey(targetCharacterInstanceId))
            throw new InvalidOperationException("Both source and target characters must belong to the active collection.");
        if (!_skillLibraries.TryGetValue(sourceCharacterInstanceId, out var sourceInstances)
            || !_skillLibraries.TryGetValue(targetCharacterInstanceId, out var targetInstances))
            throw new InvalidOperationException("Both characters must have a skill inventory.");

        var source = new SkillLibrary(sourceInstances);
        var target = new SkillLibrary(targetInstances);
        if (!source.TryGet(skillInstanceId, out var instance))
            throw new InvalidOperationException($"Skill instance '{skillInstanceId}' is not held by the source character.");
        if (target.Contains(skillInstanceId)
            || _skillLibraries.Any(pair => !string.Equals(pair.Key, sourceCharacterInstanceId, StringComparison.Ordinal)
                && !string.Equals(pair.Key, targetCharacterInstanceId, StringComparison.Ordinal)
                && pair.Value.Any(existing => existing.Id == skillInstanceId)))
            throw new InvalidOperationException($"Skill instance '{skillInstanceId}' is already held by another inventory.");

        _skillLibraries[sourceCharacterInstanceId] = source.Remove(skillInstanceId).Instances.ToList();
        _skillLibraries[targetCharacterInstanceId] = target.Add(instance).Instances.ToList();
        if (sourceCharacter.Loadout is { } loadout)
        {
            static IReadOnlyList<string> Without(IReadOnlyList<string>? ids, string removed)
                => (ids ?? []).Where(id => !string.Equals(id, removed, StringComparison.Ordinal)).ToArray();

            _characters[sourceCharacterInstanceId] = sourceCharacter with
            {
                Loadout = loadout with
                {
                    CharacterSkillInstanceIds = Without(loadout.CharacterSkillInstanceIds, skillInstanceId.Value),
                    CurrentWeaponSkillInstanceIds = Without(loadout.CurrentWeaponSkillInstanceIds, skillInstanceId.Value),
                    ReserveWeaponSkillInstanceIds = Without(loadout.ReserveWeaponSkillInstanceIds, skillInstanceId.Value),
                },
            };
        }

        Save();
    }

    public void RemoveSkillInstance(string characterInstanceId, SkillInstanceId skillInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId)
            || !_characters.TryGetValue(characterInstanceId, out var character))
            throw new InvalidOperationException($"Character '{characterInstanceId}' does not exist in the collection.");
        if (!_skillLibraries.TryGetValue(characterInstanceId, out var instances))
            throw new InvalidOperationException($"Character '{characterInstanceId}' has no skill inventory.");

        var library = new SkillLibrary(instances);
        if (!library.Contains(skillInstanceId))
            throw new InvalidOperationException($"Skill instance '{skillInstanceId}' does not belong to character '{characterInstanceId}'.");

        _skillLibraries[characterInstanceId] = library.Remove(skillInstanceId).Instances.ToList();
        if (character.Loadout is { } loadout)
        {
            static IReadOnlyList<string> Without(IReadOnlyList<string>? ids, string removed)
                => (ids ?? []).Where(id => !string.Equals(id, removed, StringComparison.Ordinal)).ToArray();

            _characters[characterInstanceId] = character with
            {
                Loadout = loadout with
                {
                    CharacterSkillInstanceIds = Without(loadout.CharacterSkillInstanceIds, skillInstanceId.Value),
                    CurrentWeaponSkillInstanceIds = Without(loadout.CurrentWeaponSkillInstanceIds, skillInstanceId.Value),
                    ReserveWeaponSkillInstanceIds = Without(loadout.ReserveWeaponSkillInstanceIds, skillInstanceId.Value),
                },
            };
        }

        Save();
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
        _skillLibraries[id] = CharacterSkillLibrary
            .BuildFresh(new CharacterInstanceId(id), _skillDefinitions.Values)
            .Instances.ToList();
        Save();
        return character;
    }

    /// <summary>Drops the saved loadout snapshot after the character's lineup slot is cleared.</summary>
    public void ClearLoadout(PlayerSide owner, string characterInstanceId)
    {
        if (!TryGet(owner, characterInstanceId, out var character) || character.Loadout is null)
            return;

        _characters[characterInstanceId] = character with { Loadout = null };
        Save();
    }

    public void SaveLoadout(PlayerSide owner, PreparationSlotSelection selection)
    {
        if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId)
            || !TryGet(owner, selection.CharacterInstanceId, out var character))
            throw new InvalidOperationException("The selected character does not belong to the active player's collection.");

        if (!string.Equals(character.RoleId, selection.RoleId, StringComparison.Ordinal))
            throw new InvalidOperationException("A character's role template cannot be changed by editing its loadout.");

        _characters[character.CharacterInstanceId] = character with { Loadout = selection };
        Save();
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
        var updated = character with { Profile = normalized };
        _ = updated.Instance;
        _characters[characterInstanceId] = updated;
        try
        {
            Save();
            return updated;
        }
        catch
        {
            _characters[characterInstanceId] = character;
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
        if (document.SchemaVersion is not (4 or CurrentSchemaVersion))
        {
            PreserveArchive($"archive.schema.unsupported:{document.SchemaVersion}");
            SeedStarterCharacters();
            return;
        }
        var migratedProfileSchema = document.SchemaVersion == 4;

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
            var normalizedCharacter = character with { Profile = profile };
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

            if (character.Loadout is { } loadout
                && (!string.Equals(loadout.CharacterInstanceId, character.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(loadout.RoleId, character.RoleId, StringComparison.Ordinal)))
            {
                _characters.Remove(character.CharacterInstanceId);
                PreserveArchive("archive.loadout.mismatch");
            }
        }

        var claimedSkillInstanceIds = new HashSet<SkillInstanceId>();
        foreach (var persisted in document.CharacterSkillLibraries ?? [])
        {
            if (persisted is null
                || string.IsNullOrWhiteSpace(persisted.CharacterInstanceId)
                || !_characters.ContainsKey(persisted.CharacterInstanceId)
                || _skillLibraries.ContainsKey(persisted.CharacterInstanceId))
            {
                PreserveArchive("archive.skillLibrary.invalid");
                continue;
            }

            var raw = persisted.Instances ?? [];
            var valid = raw
                .Where(instance => instance is not null
                    && _skillDefinitions.ContainsKey(instance.DefinitionId)
                    && claimedSkillInstanceIds.Add(instance.Id))
                .ToArray();
            if (valid.Length != raw.Count)
            {
                PreserveArchive("archive.skillInstance.unknownOrDuplicated");
            }

            try
            {
                var library = CharacterSkillLibrary.Reconcile(_skillDefinitions.Values, valid);
                _skillLibraries.Add(persisted.CharacterInstanceId, library.Instances.ToList());
            }
            catch (ArgumentException)
            {
                PreserveArchive("archive.skillLibrary.invalid");
            }
        }

        if (_characters.Count == 0)
        {
            SeedStarterCharacters();
        }

        ReconcileSkillLibraries();
        if (migratedProfileSchema && !_archivePreserved)
            Save();
    }

    private void PreserveArchive(string reason)
    {
        _archivePreserved = true;
        LoadWarning ??= reason;
    }

    /// <summary>
    /// Repairs identity/definition references in each saved inventory without treating the
    /// definition catalog as an inventory template. New characters receive starter instances at
    /// creation time; an intentionally empty or reduced inventory stays that way after reload.
    /// </summary>
    private void ReconcileSkillLibraries()
    {
        var changed = false;
        foreach (var character in _characters.Values.OrderBy(item => item.CharacterInstanceId, StringComparer.Ordinal))
        {
            _skillLibraries.TryGetValue(character.CharacterInstanceId, out var existing);
            var reconciled = (existing is null
                ? CharacterSkillLibrary.BuildFresh(new CharacterInstanceId(character.CharacterInstanceId), _skillDefinitions.Values)
                : CharacterSkillLibrary.Reconcile(_skillDefinitions.Values, existing)).Instances.ToList();
            if (existing is null || !SameInstances(existing, reconciled))
            {
                _skillLibraries[character.CharacterInstanceId] = reconciled;
                changed = true;
            }
        }

        foreach (var stale in _skillLibraries.Keys.Where(id => !_characters.ContainsKey(id)).ToArray())
        {
            _skillLibraries.Remove(stale);
            changed = true;
        }

        if (changed)
        {
            Save();
        }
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
            foreach (var role in _roles.Values.OrderBy(role => role.Id, StringComparer.Ordinal))
            {
                var id = "char-" + Guid.NewGuid().ToString("N");
                var character = new PlayerOwnedCharacterProfile(
                    id, owner, role.Id, role.Name, null, CharacterInstanceProfile.FromDefinition(role));
                _ = character.Instance;
                _characters.Add(id, character);
                _skillLibraries[id] = CharacterSkillLibrary
                    .BuildFresh(new CharacterInstanceId(id), _skillDefinitions.Values)
                    .Instances.ToList();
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
            .OrderBy(character => character.Owner)
            .ThenBy(character => character.CharacterInstanceId, StringComparer.Ordinal)
            .ToList(),
            _skillLibraries.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new PersistedCharacterSkillLibrary(pair.Key, pair.Value))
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

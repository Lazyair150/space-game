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
    PreparationSlotSelection? Loadout)
{
    [JsonIgnore]
    public CharacterInstance Instance => new CharacterInstance(
        new CharacterInstanceId(CharacterInstanceId),
        RoleId,
        Name).Validate();
}

/// <summary>
/// Persistent per-seat collection of owned character individuals. RoleCoreDefinition remains a
/// shared template; each profile is an independently addressable individual with its own saved
/// loadout. The battle roster stores references to these IDs and never creates ownership records.
/// </summary>
internal sealed class PlayerCharacterCollectionStore
{
    private sealed record PersistedDocument(int SchemaVersion, List<PlayerOwnedCharacterProfile> Characters, List<PersistedSkillInventory>? SkillInventories = null);
    private sealed record PersistedSkillInventory(PlayerSide Owner, List<SkillInstance> Instances);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, PlayerOwnedCharacterProfile> _characters = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, RoleCoreDefinition> _roles;
    private readonly IReadOnlySet<string> _skillDefinitionIds;
    private readonly Dictionary<PlayerSide, List<SkillInstance>> _skillInventories = [];
    private readonly string? _path;

    public PlayerCharacterCollectionStore(ContentPackV2 content, bool persistent)
    {
        ArgumentNullException.ThrowIfNull(content);
        _roles = content.Roles.ToDictionary(role => role.Id, StringComparer.Ordinal);
        _skillDefinitionIds = content.Skills.Select(skill => skill.Id).ToHashSet(StringComparer.Ordinal);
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
                _characters.Clear();
                _skillInventories.Clear();
                SeedStarterCharacters();
                Save();
            }
            catch (InvalidDataException)
            {
                _characters.Clear();
                _skillInventories.Clear();
                SeedStarterCharacters();
                Save();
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
                character.Loadout))
            .ToArray();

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

    public bool TryGetSkillInventory(PlayerSide owner, out SkillLibrary inventory)
    {
        if (_skillInventories.TryGetValue(owner, out var instances))
        {
            inventory = new SkillLibrary(instances);
            return true;
        }

        inventory = null!;
        return false;
    }

    public void SaveSkillInventory(PlayerSide owner, SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var instances = inventory.Instances.ToList();
        foreach (var instance in instances)
        {
            if (!_skillDefinitionIds.Contains(instance.DefinitionId))
                throw new InvalidOperationException($"Skill instance '{instance.Id}' references an unknown skill definition.");
        }

        _skillInventories[owner] = instances;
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
        var character = new PlayerOwnedCharacterProfile(id, owner, role.Id, displayName, null);
        _ = character.Instance;
        _characters.Add(id, character);
        Save();
        return character;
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

    private void Load()
    {
        var json = File.ReadAllText(_path!);
        var document = JsonSerializer.Deserialize<PersistedDocument>(json, SerializerOptions)
            ?? throw new InvalidDataException("Player character collection file is empty or invalid.");
        if (document.SchemaVersion != 3)
            throw new InvalidDataException($"Unsupported player character collection schema: {document.SchemaVersion}.");
        if (document.Characters is null)
            throw new InvalidDataException("Player character collection is missing its character records.");

        foreach (var character in document.Characters)
        {
            _ = character.Instance;
            if (string.IsNullOrWhiteSpace(character.CharacterInstanceId)
                || !_roles.ContainsKey(character.RoleId)
                || string.IsNullOrWhiteSpace(character.Name)
                || !Enum.IsDefined(character.Owner)
                || !_characters.TryAdd(character.CharacterInstanceId, character))
                throw new InvalidDataException("Player character collection contains an invalid or duplicate character record.");

            if (character.Loadout is { } loadout
                && (!string.Equals(loadout.CharacterInstanceId, character.CharacterInstanceId, StringComparison.Ordinal)
                    || !string.Equals(loadout.RoleId, character.RoleId, StringComparison.Ordinal)))
                throw new InvalidDataException($"Saved loadout identity does not match owned character '{character.CharacterInstanceId}'.");
        }

        foreach (var persisted in document.SkillInventories ?? [])
        {
            if (!Enum.IsDefined(persisted.Owner) || _skillInventories.ContainsKey(persisted.Owner))
                throw new InvalidDataException("Player character collection contains duplicate or invalid skill-library ownership.");
            var library = new SkillLibrary(persisted.Instances ?? []);
            if (library.Instances.Any(instance => !_skillDefinitionIds.Contains(instance.DefinitionId)))
                throw new InvalidDataException($"Persisted skill library for {persisted.Owner} contains an invalid instance.");
            _skillInventories.Add(persisted.Owner, library.Instances.ToList());
        }
    }

    private void SeedStarterCharacters()
    {
        foreach (var owner in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            foreach (var role in _roles.Values.OrderBy(role => role.Id, StringComparer.Ordinal))
            {
                var id = "char-" + Guid.NewGuid().ToString("N");
                var character = new PlayerOwnedCharacterProfile(id, owner, role.Id, role.Name, null);
                _ = character.Instance;
                _characters.Add(id, character);
            }
        }
    }

    private void Save()
    {
        if (_path is null)
            return;

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var document = new PersistedDocument(3, _characters.Values
            .OrderBy(character => character.Owner)
            .ThenBy(character => character.CharacterInstanceId, StringComparer.Ordinal)
            .ToList(),
            _skillInventories.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedSkillInventory(pair.Key, pair.Value))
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

using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Owns seat-scoped skill instances and the weapon-skill installation registries that index
/// their installation references. Character and weapon compositions store references only.
/// Persistence remains an outer concern supplied through the commit callback.
/// </summary>
internal sealed class PlayerSkillInventory
{
    private readonly IReadOnlyDictionary<string, SkillDefinition> _definitions;

    internal Dictionary<PlayerSide, List<SkillInstance>> Inventories { get; } = new()
    {
        [PlayerSide.Player0] = [],
        [PlayerSide.Player1] = [],
    };

    internal Dictionary<PlayerSide, SkillInstallationRegistry> WeaponRegistries { get; } = new()
    {
        [PlayerSide.Player0] = new SkillInstallationRegistry(),
        [PlayerSide.Player1] = new SkillInstallationRegistry(),
    };

    public PlayerSkillInventory(IReadOnlyDictionary<string, SkillDefinition> definitions)
        => _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));

    public SkillLibrary Get(PlayerSide owner) => new(Inventories[owner]);

    public IReadOnlyDictionary<string, SkillLibrary> GetLibraries(PlayerSide owner)
        => new Dictionary<string, SkillLibrary>(StringComparer.Ordinal)
        {
            [$"seat:{owner}"] = Get(owner),
        };

    public bool TryGet(PlayerSide owner, out SkillLibrary library)
    {
        library = Get(owner);
        return true;
    }

    /// <summary>Validates and stages a seat inventory without performing persistence.</summary>
    public List<SkillInstance> Replace(PlayerSide owner, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        var instances = library.Instances.Select(instance => instance.Validate()).ToList();
        var otherSeat = owner == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
        var otherIds = Inventories[otherSeat].Select(instance => instance.Id).ToHashSet();
        var seen = new HashSet<SkillInstanceId>();
        foreach (var instance in instances)
        {
            if (!_definitions.TryGetValue(instance.DefinitionId, out var definition)
                || definition.Kind != instance.Kind)
                throw new InvalidOperationException($"Skill instance '{instance.Id}' references an unknown or incompatible skill definition.");
            if (!seen.Add(instance.Id) || otherIds.Contains(instance.Id))
                throw new InvalidOperationException($"Skill instance '{instance.Id}' is already owned by another inventory.");
        }

        var previous = Inventories[owner];
        Inventories[owner] = instances;
        return previous;
    }

    public void Save(PlayerSide owner, SkillLibrary library, bool archivePreserved, Action persist)
    {
        ArgumentNullException.ThrowIfNull(persist);
        if (archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; skill inventory edits are disabled until it is repaired.");

        var previous = Replace(owner, library);
        try
        {
            persist();
        }
        catch
        {
            Inventories[owner] = previous;
            throw;
        }
    }
}

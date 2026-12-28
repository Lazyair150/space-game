using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Owns the per-seat armor-instance inventories and their identity/profile lifecycle.
/// Composition checks and archive persistence are explicit ports supplied by the collection root.
/// </summary>
internal sealed class PlayerArmorInventory
{
    private readonly IReadOnlyDictionary<string, ArmorDefinition> _definitions;

    internal Dictionary<PlayerSide, ArmorLibrary> Inventories { get; } = new()
    {
        [PlayerSide.Player0] = new ArmorLibrary(),
        [PlayerSide.Player1] = new ArmorLibrary(),
    };

    public PlayerArmorInventory(IReadOnlyDictionary<string, ArmorDefinition> definitions)
        => _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));

    public ArmorLibrary Get(PlayerSide owner) => Inventories[owner];

    public IReadOnlyList<HostOwnedArmorDto> GetFor(PlayerSide owner)
        => Get(owner).Instances.Select(instance => new HostOwnedArmorDto(
            instance.Id.Value, instance.Definition.Id, instance.Profile.Name, instance.Profile)).ToArray();

    public ArmorInstance Create(
        PlayerSide owner,
        string definitionId,
        string? instanceId,
        bool archivePreserved,
        Action persist,
        bool save = true)
    {
        EnsureEditable(archivePreserved);
        if (!_definitions.TryGetValue(definitionId, out var definition))
            throw new ArgumentException($"Unknown armor definition '{definitionId}'.", nameof(definitionId));

        var id = new ArmorInstanceId(string.IsNullOrWhiteSpace(instanceId) ? $"armor:{Guid.NewGuid():N}" : instanceId.Trim());
        var otherSeat = owner == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
        if (Get(owner).Contains(id) || Get(otherSeat).Contains(id))
            throw new InvalidOperationException($"Armor instance '{id}' already exists in a player inventory.");

        var previous = Get(owner);
        Inventories[owner] = previous.Add(new ArmorInstance(id, definition));
        try { if (save) persist(); }
        catch { Inventories[owner] = previous; throw; }
        Get(owner).TryGet(id, out var created);
        return created;
    }

    public ArmorInstance UpdateProfile(
        PlayerSide owner,
        ArmorInstanceId id,
        ArmorInstanceProfile profile,
        bool archivePreserved,
        Action persist)
    {
        EnsureEditable(archivePreserved);
        if (!Get(owner).TryGet(id, out var existing))
            throw new InvalidOperationException($"Armor instance '{id}' is not in the {owner} inventory.");

        var updated = new ArmorInstance(id, existing.Definition, profile);
        var previous = Get(owner);
        Inventories[owner] = previous.Replace(updated);
        try { persist(); }
        catch { Inventories[owner] = previous; throw; }
        return updated;
    }

    public void Remove(
        PlayerSide owner,
        ArmorInstanceId id,
        bool archivePreserved,
        Func<ArmorInstanceId, bool> installed,
        Action persist)
    {
        EnsureEditable(archivePreserved);
        if (!Get(owner).TryGet(id, out _))
            throw new InvalidOperationException($"Armor instance '{id}' is not in the {owner} inventory.");
        if (installed(id))
            throw new InvalidOperationException($"Armor instance '{id}' is still installed in a character composition.");

        var previous = Get(owner);
        Inventories[owner] = previous.Remove(id);
        try { persist(); }
        catch { Inventories[owner] = previous; throw; }
    }

    private static void EnsureEditable(bool archivePreserved)
    {
        if (archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; armor inventory edits are disabled until it is repaired.");
    }
}

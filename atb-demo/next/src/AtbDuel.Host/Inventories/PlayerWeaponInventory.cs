using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Owns per-seat weapon-instance libraries and individual profile updates. Weapon skill slots
/// remain indexed by PlayerSkillInventory; the projection receives those installed references
/// through a read-only callback.
/// </summary>
internal sealed class PlayerWeaponInventory
{
    internal Dictionary<PlayerSide, WeaponLibrary> Inventories { get; } = new()
    {
        [PlayerSide.Player0] = new WeaponLibrary(),
        [PlayerSide.Player1] = new WeaponLibrary(),
    };

    public WeaponLibrary Get(PlayerSide owner) => Inventories[owner];

    public IReadOnlyList<HostOwnedWeaponDto> GetFor(
        PlayerSide owner,
        Func<WeaponInstance, IReadOnlyList<string>> getInstalledSkillIds)
        => Get(owner).Instances
            .Select(instance => new HostOwnedWeaponDto(
                instance.Id.Value,
                instance.Definition.Id,
                instance.Profile.Name,
                instance.Definition.Category,
                instance.Definition.SkillSlotCapacity,
                getInstalledSkillIds(instance),
                instance.Profile))
            .ToArray();

    public WeaponInstance UpdateProfile(
        PlayerSide owner,
        WeaponInstanceId id,
        WeaponInstanceProfile profile,
        bool archivePreserved,
        Action persist)
    {
        if (archivePreserved)
            throw new InvalidOperationException("The collection archive is preserved for recovery; weapon inventory edits are disabled until it is repaired.");
        if (!Get(owner).TryGet(id, out var instance))
            throw new InvalidOperationException($"Weapon instance '{id}' is not in the {owner} inventory.");

        var previous = instance.Profile;
        instance.UpdateProfile(profile);
        try
        {
            persist();
            return instance;
        }
        catch
        {
            instance.UpdateProfile(previous);
            throw;
        }
    }
}

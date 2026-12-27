using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Detached immutable representation of one character's preparation composition and deployment
/// cell. It is the persistence boundary between mutable session state and saved lineup data.
/// </summary>
public sealed record PreparationSlotSnapshot(
    string RoleId,
    int Cell,
    string? CurrentWeaponId,
    string? ReserveWeaponId,
    IReadOnlyList<PreparationProducerSelection>? Producers,
    IReadOnlyList<PreparationWorkbenchSelection>? Workbenches,
    IReadOnlyList<string>? CharacterSkillInstanceIds,
    IReadOnlyList<string>? CurrentWeaponSkillInstanceIds,
    IReadOnlyList<string>? ReserveWeaponSkillInstanceIds,
    string? CharacterInstanceId,
    string? CurrentWeaponInstanceId,
    string? ReserveWeaponInstanceId,
    IReadOnlyList<string>? ArmorIds,
    IReadOnlyList<string>? ArmorInstanceIds)
{
    public static PreparationSlotSnapshot Capture(PreparationSlotSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return new PreparationSlotSnapshot(
            selection.RoleId,
            selection.Cell,
            selection.CurrentWeaponId,
            selection.ReserveWeaponId,
            Copy(selection.Producers),
            Copy(selection.Workbenches),
            Copy(selection.CharacterSkillInstanceIds),
            Copy(selection.CurrentWeaponSkillInstanceIds),
            Copy(selection.ReserveWeaponSkillInstanceIds),
            selection.CharacterInstanceId,
            selection.CurrentWeaponInstanceId,
            selection.ReserveWeaponInstanceId,
            Copy(selection.ArmorIds),
            Copy(selection.ArmorInstanceIds));
    }

    public PreparationSlotSelection ToSelection()
        => new(
            RoleId,
            Cell,
            CurrentWeaponId,
            ReserveWeaponId,
            Copy(Producers),
            Copy(Workbenches),
            Copy(CharacterSkillInstanceIds),
            Copy(CurrentWeaponSkillInstanceIds),
            Copy(ReserveWeaponSkillInstanceIds),
            CharacterInstanceId,
            CurrentWeaponInstanceId,
            ReserveWeaponInstanceId,
            Copy(ArmorIds),
            Copy(ArmorInstanceIds));

    private static IReadOnlyList<T>? Copy<T>(IReadOnlyList<T>? values)
        => values?.ToArray();
}

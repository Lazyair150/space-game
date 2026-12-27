using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Resolves character and weapon skill-slot assignments against a seat-owned inventory.
/// The validator has no session, revision or deployment state.
/// </summary>
internal static class PreparationSkillAssignmentValidator
{
    internal static bool TryResolve(
        SkillLibrary inventory,
        RoleCoreDefinition role,
        WeaponDefinition? currentWeapon,
        WeaponDefinition? reserveWeapon,
        PreparationSlotSelection selection,
        out IReadOnlyList<SkillInstanceId> characterSkillIds,
        out IReadOnlyList<SkillInstanceId> currentWeaponSkillIds,
        out IReadOnlyList<SkillInstanceId> reserveWeaponSkillIds,
        out PreparationRejectCode reject)
    {
        characterSkillIds = [];
        currentWeaponSkillIds = [];
        reserveWeaponSkillIds = [];
        reject = PreparationRejectCode.None;
        var chosenCharacter = selection.CharacterSkillInstanceIds ?? [];
        var chosenCurrent = selection.CurrentWeaponSkillInstanceIds ?? [];
        var chosenReserve = selection.ReserveWeaponSkillInstanceIds ?? [];

        if (chosenCharacter.Count > role.SkillSlotCapacity
            || chosenCurrent.Count > (currentWeapon?.SkillSlotCapacity ?? 0)
            || chosenReserve.Count > (reserveWeapon?.SkillSlotCapacity ?? 0))
        {
            reject = PreparationRejectCode.SkillSlotCapacityExceeded;
            return false;
        }

        var assigned = new HashSet<string>(StringComparer.Ordinal);
        if (!Resolve(chosenCharacter, SkillKind.Character, out characterSkillIds, out reject)
            || !Resolve(chosenCurrent, SkillKind.Weapon, out currentWeaponSkillIds, out reject)
            || !Resolve(chosenReserve, SkillKind.Weapon, out reserveWeaponSkillIds, out reject))
        {
            return false;
        }

        return true;

        bool Resolve(
            IReadOnlyList<string> selectedIds,
            SkillKind expectedKind,
            out IReadOnlyList<SkillInstanceId> resolved,
            out PreparationRejectCode localReject)
        {
            localReject = PreparationRejectCode.None;
            var values = new List<SkillInstanceId>(selectedIds.Count);
            foreach (var selectedId in selectedIds)
            {
                if (string.IsNullOrWhiteSpace(selectedId)
                    || !inventory.TryGet(new SkillInstanceId(selectedId), out var instance))
                {
                    localReject = PreparationRejectCode.SkillNotFound;
                    resolved = [];
                    return false;
                }

                if (instance.Kind != expectedKind)
                {
                    localReject = PreparationRejectCode.SkillKindMismatch;
                    resolved = [];
                    return false;
                }

                if (!assigned.Add(selectedId))
                {
                    localReject = PreparationRejectCode.SkillAlreadyInstalled;
                    resolved = [];
                    return false;
                }

                values.Add(instance.Id);
            }

            resolved = Array.AsReadOnly(values.ToArray());
            return true;
        }

    }
}

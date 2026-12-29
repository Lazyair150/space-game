using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

public sealed partial class PreparationSession
{
    private bool CanMutate(PlayerSide seat, long expectedRevision, int slotIndex, out PreparationRejectCode reject)
    {
        reject = PreparationRejectCode.None;
        if (IsConsumed)
        {
            reject = PreparationRejectCode.AlreadyConsumed;
            return false;
        }

        if (IsRevealed)
        {
            reject = PreparationRejectCode.RosterLocked;
            return false;
        }

        if (seat != ActingSeat)
        {
            reject = PreparationRejectCode.NotCurrentSeat;
            return false;
        }

        if (expectedRevision != _revision)
        {
            reject = PreparationRejectCode.StaleRevision;
            return false;
        }

        if (slotIndex < 0 || slotIndex >= _seatCapacity[SeatIndex(seat)])
        {
            reject = PreparationRejectCode.InvalidSlot;
            return false;
        }

        return true;
    }

    private PreparationCommandResult Reject(PreparationRejectCode code)
        => new(false, code, _revision);

    private PlayerSide ActingSeat => DraftingSeat
        ?? throw new InvalidOperationException($"Preparation protocol '{_protocol.Id}' has no drafting seat at node '{_node}'.");

    private static int SeatIndex(PlayerSide seat) => seat == PlayerSide.Player0 ? 0 : 1;

    private WeaponDefinition? FindWeapon(string? weaponId, out PreparationRejectCode? reject)
    {
        reject = null;
        if (string.IsNullOrWhiteSpace(weaponId))
            return null;
        if (_weapons.TryGetValue(weaponId, out var weapon))
            return weapon;
        reject = PreparationRejectCode.UnknownWeapon;
        return null;
    }

    private Composition FindSelection(PlayerSide side, int unitId, out int seatIndex)
    {
        seatIndex = SeatIndex(side);
        var slotIndex = unitId - _seatUnitOffset[seatIndex] - 1;
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex]
            || _deployments[seatIndex][slotIndex] is not { } characterInstanceId
            || !_compositions[seatIndex].TryGetValue(characterInstanceId, out var composition))
        {
            throw new InvalidOperationException($"Compiled unit {unitId} has no deployed character composition.");
        }

        return composition;
    }

    private WeaponInstanceProfile? FindWeaponProfile(int seatIndex, string? weaponInstanceId)
        => weaponInstanceId is not null
            && _weaponProfiles[seatIndex].TryGetValue(weaponInstanceId, out var profile)
                ? profile
                : null;

}

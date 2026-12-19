using AtbDuel.Contracts;

namespace AtbDuel.Authority;

public enum PreparationStage
{
    PreparingPlayer0 = 0,
    PreparingPlayer1 = 1,
    Revealed = 2,
    Consumed = 3,
}

public enum PreparationRejectCode
{
    None = 0,
    NotCurrentSeat,
    RosterLocked,
    NotReady,
    InvalidSlot,
    UnknownRole,
    UnknownWeapon,
    WeaponNotAllowed,
    DuplicateRole,
    DuplicateWeapon,
    CellOutOfRange,
    CellOccupied,
    IncompleteRoster,
    StaleRevision,
    AlreadyConsumed,
}

/// <summary>Atomic selection for one roster slot. Empty slots are represented by absence in the session, never by placeholder IDs.</summary>
public sealed record PreparationSlotSelection(
    string RoleId,
    int Cell,
    string CurrentWeaponId,
    string ReserveWeaponId);

/// <summary>
/// A seat-private draft slot. Nullable selection fields mean the slot is empty. Reserve is only
/// ever returned inside the current seat's Preparing view, never in a revealed view.
/// </summary>
public sealed record PreparationDraftSlotView(
    int SlotIndex,
    string? RoleId,
    int? Cell,
    string? CurrentWeaponId,
    string? ReserveWeaponId,
    string? RoleName,
    string? CurrentWeaponName,
    string? ReserveWeaponName);

public sealed record PreparationRevealedSlotView(
    int UnitId,
    int SlotIndex,
    PlayerSide Seat,
    int Cell,
    string RoleId,
    string RoleName,
    string CurrentWeaponId,
    string CurrentWeaponName);

/// <summary>
/// Only the view the Host is allowed to show. During preparation DraftSlots contains exactly the
/// seating player's slots; after both locks RevealedSlots contains both sides without reserves.
/// </summary>
public sealed record PreparationView(
    PreparationStage Stage,
    long Revision,
    PlayerSide? ActingSeat,
    bool Player0Locked,
    bool Player1Locked,
    IReadOnlyList<PreparationDraftSlotView> DraftSlots,
    IReadOnlyList<PreparationRevealedSlotView> RevealedSlots,
    bool CanStartBattle);

public sealed record PreparationCommandResult(
    bool Accepted,
    PreparationRejectCode Reject,
    long Revision);

public sealed record PreparationCompileResult(
    bool Accepted,
    PreparationRejectCode Reject,
    AuthoritySession? Session);

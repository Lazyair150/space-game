using AtbDuel.Contracts;
using AtbDuel.Characters;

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
    PositionUnassigned,
    IncompleteRoster,
    StaleRevision,
    AlreadyConsumed,
    InvalidLoadout,
    SkillNotFound,
    SkillKindMismatch,
    SkillSlotCapacityExceeded,
    SkillAlreadyInstalled,
    UnknownCharacter,
    DuplicateCharacter,
    CharacterRoleMismatch,
}

/// <summary>One editable runtime module instance in a prepared loadout. Key is seat-draft identity only.</summary>
public sealed record PreparationProducerSelection(
    string Key,
    ProducerModuleDefinition Definition,
    bool Enabled = true);

public sealed record PreparationWorkbenchSelection(
    string Key,
    WorkbenchModuleDefinition Definition,
    bool Enabled = true);

public sealed record PreparationOrderSelection(
    string Key,
    OrderModuleDefinition Definition,
    bool Enabled = true);

/// <summary>Character/loadout configuration for one roster slot. Cell is retained only for old serialized clients and is ignored; every character must be placed independently through PreparationSession.SetPosition.</summary>
public sealed record PreparationSlotSelection(
    string RoleId,
    int Cell,
    string CurrentWeaponId,
    string ReserveWeaponId,
    IReadOnlyList<PreparationProducerSelection>? Producers = null,
    IReadOnlyList<PreparationWorkbenchSelection>? Workbenches = null,
    IReadOnlyList<PreparationOrderSelection>? Orders = null,
    IReadOnlyList<string>? CharacterSkillInstanceIds = null,
    IReadOnlyList<string>? CurrentWeaponSkillInstanceIds = null,
    IReadOnlyList<string>? ReserveWeaponSkillInstanceIds = null,
    IReadOnlyList<PreparationSkillOrderPlanSelection>? SkillOrderPlans = null,
    IReadOnlyList<PreparationSkillLevelSelection>? SkillLevels = null,
    string? CharacterInstanceId = null);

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
    string? ReserveWeaponName,
    IReadOnlyList<PreparationProducerSelection>? Producers = null,
    IReadOnlyList<PreparationWorkbenchSelection>? Workbenches = null,
    IReadOnlyList<PreparationOrderSelection>? Orders = null,
    IReadOnlyList<string>? CharacterSkillInstanceIds = null,
    IReadOnlyList<string>? CurrentWeaponSkillInstanceIds = null,
    IReadOnlyList<string>? ReserveWeaponSkillInstanceIds = null,
    string? RoleInstanceId = null,
    string? CurrentWeaponInstanceId = null,
    string? ReserveWeaponInstanceId = null,
    string? CharacterInstanceId = null);

public sealed record PreparationRevealedSlotView(
    int UnitId,
    int SlotIndex,
    PlayerSide Seat,
    int Cell,
    string RoleId,
    string RoleName,
    string CurrentWeaponId,
    string CurrentWeaponName,
    string? CharacterInstanceId = null);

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
    bool CanStartBattle,
    int MaxUnitsPerSide,
    int CellsPerSide,
    IReadOnlyList<PreparationSkillInstanceView>? SkillInventory = null);

public sealed record PreparationCommandResult(
    bool Accepted,
    PreparationRejectCode Reject,
    long Revision);

public sealed record PreparationCompileResult(
    bool Accepted,
    PreparationRejectCode Reject,
    AuthoritySession? Session);

/// <summary>Seat-private public-inventory entry. Level is legacy instance metadata; effect level is resolved per delivered order from Jar demand.</summary>
public sealed record PreparationSkillInstanceView(
    string InstanceId,
    string DefinitionId,
    string Name,
    SkillKind Kind,
    int Level,
    IReadOnlyList<SkillOrderPlanDefinition> OrderPlans,
    SkillDefinition? Definition = null);

/// <summary>One configured startup order binding owned by a concrete public SkillInstance.</summary>
public sealed record PreparationSkillOrderPlanSelection(
    string SkillInstanceId,
    string PlanId,
    string OrderDefinitionId,
    int Difficulty,
    SkillEffectProfileDefinition? EffectProfile = null);

/// <summary>Legacy request field retained for compatibility; the Authority ignores manual instance-level selections.</summary>
public sealed record PreparationSkillLevelSelection(string SkillInstanceId, int Level);

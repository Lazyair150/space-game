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
    ExclusiveSkillMismatch,
    OrderBelowMinimumTier,
    OrderLiquidMismatch,
    UnknownArmor,
    DuplicateArmor,
    DuplicateOrderRequirement,
}

/// <summary>One editable producer module instance in a prepared loadout.</summary>
public sealed record PreparationProducerSelection(
    string Key,
    ProducerModuleDefinition Definition,
    bool Enabled = true);

/// <summary>One editable workbench module instance in a prepared loadout.</summary>
public sealed record PreparationWorkbenchSelection(
    string Key,
    WorkbenchModuleDefinition Definition,
    bool Enabled = true);

/// <summary>
/// Character individual plus its equipment and skill-slot configuration for one lineup slot.
/// Weapons are referenced by concrete WeaponInstance ids (two different individuals may share
/// one template). Orders are not configured here: they belong to the seat's SkillInstance order
/// slots and are edited through ConfigureSkillOrders.
/// </summary>
public sealed record PreparationSlotSelection(
    string RoleId,
    int Cell,
    string? CurrentWeaponId,
    string? ReserveWeaponId,
    IReadOnlyList<PreparationProducerSelection>? Producers = null,
    IReadOnlyList<PreparationWorkbenchSelection>? Workbenches = null,
    IReadOnlyList<string>? CharacterSkillInstanceIds = null,
    IReadOnlyList<string>? CurrentWeaponSkillInstanceIds = null,
    IReadOnlyList<string>? ReserveWeaponSkillInstanceIds = null,
    string? CharacterInstanceId = null,
    string? CurrentWeaponInstanceId = null,
    string? ReserveWeaponInstanceId = null,
    IReadOnlyList<string>? ArmorIds = null,
    IReadOnlyList<string>? ArmorInstanceIds = null);

/// <summary>Seat-private draft slot. Nullable selection fields mean the slot is empty.</summary>
public sealed record PreparationChannelResistanceView(
    DamageChannel Channel,
    int BasisPoints,
    IReadOnlyList<string> SourceArmorInstanceIds);

public sealed record PreparationArmorAttributeSourceView(
    string InstanceId,
    string Name,
    int PhysicalArmor,
    int MagicArmor);

public sealed record PreparationWeaponAttributeSourceView(
    string InstanceId,
    string Name,
    int TickModifier,
    int HitCount,
    int Range,
    WeaponTargetMode TargetMode,
    WeaponAttackKind AttackKind);

/// <summary>
/// Authority-computed preparation preview. Values are resolved from the selected character,
/// concrete weapon and armor individuals; the browser never recomputes effective attributes.
/// </summary>
public sealed record PreparationResourceJarStockView(string ShapeId, string Liquid, int Count);

public sealed record PreparationWeaponProfileSourceView(
    string Slot,
    string InstanceId,
    bool IsCurrent,
    WeaponDefinition TemplateDefaults,
    WeaponInstanceProfile IndividualValues,
    WeaponDefinition EffectiveValues);

public sealed record PreparationArmorProfileSourceView(
    string InstanceId,
    ArmorDefinition TemplateDefaults,
    ArmorInstanceProfile IndividualValues,
    ArmorInstanceProfile EffectiveValues);

public sealed record PreparationInstalledSkillSourceView(
    string Slot,
    PreparationSkillInstanceView Skill);

public sealed record PreparationEffectiveAttributesView(
    string CharacterInstanceId,
    int MaxHp,
    int BaseTick,
    int CurrentWeaponTickModifier,
    int EffectiveTickTarget,
    int PhysicalAttack,
    int MagicAttack,
    string? ResourceShapeId,
    string? ResourceLiquid,
    int? ResourceZoneInitialCapacity,
    PreparationWeaponAttributeSourceView? CurrentWeapon,
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<PreparationArmorAttributeSourceView> ArmorSources,
    IReadOnlyList<PreparationChannelResistanceView> ChannelResistances,
    IReadOnlyList<string> InstalledSkillInstanceIds,
    IReadOnlyList<PreparationResourceJarStockView>? ResourceJarStocks = null,
    RoleCoreDefinition? CharacterTemplateDefaults = null,
    CharacterInstanceProfile? CharacterIndividualValues = null,
    IReadOnlyList<PreparationWeaponProfileSourceView>? WeaponProfileSources = null,
    IReadOnlyList<PreparationArmorProfileSourceView>? ArmorProfileSources = null,
    IReadOnlyList<PreparationInstalledSkillSourceView>? InstalledSkillSources = null);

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
    IReadOnlyList<string>? CharacterSkillInstanceIds = null,
    IReadOnlyList<string>? CurrentWeaponSkillInstanceIds = null,
    IReadOnlyList<string>? ReserveWeaponSkillInstanceIds = null,
    string? RoleInstanceId = null,
    string? CurrentWeaponInstanceId = null,
    string? ReserveWeaponInstanceId = null,
    string? CharacterInstanceId = null,
    IReadOnlyList<string>? ArmorIds = null,
    IReadOnlyList<string>? ArmorNames = null,
    IReadOnlyList<string>? ArmorInstanceIds = null)
{
    public PreparationEffectiveAttributesView? EffectiveAttributes { get; init; }
}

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
/// The viewer-scoped preparation view. DraftSlots is populated only for the active seat while
/// preparing; RevealedSlots contains both sides after both locks without reserves or skill data.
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
    BattlefieldDefinition Battlefield,
    // Legacy API projection retained as an empty list; ownership is exposed by SkillInventory.
    IReadOnlyList<PreparationCharacterSkillLibraryView>? CharacterSkillLibraries = null,
    string? ProtocolId = null)
{
    /// <summary>The seat authorized by the protocol's initial node; used for the final public confirmation.</summary>
    public PlayerSide? InitialActingSeat { get; init; }

    /// <summary>The acting seat's independently owned skill inventory, separate from installations.</summary>
    public PreparationSeatSkillInventoryView? SkillInventory { get; init; }
}

/// <summary>Seat-owned skill instances available for installation on any compatible character or weapon.</summary>
public sealed record PreparationSeatSkillInventoryView(
    PlayerSide Owner,
    IReadOnlyList<PreparationSkillInstanceView> Instances);

/// <summary>Legacy character-scoped view shape. New preparation views leave this collection empty.</summary>
public sealed record PreparationCharacterSkillLibraryView(
    string CharacterInstanceId,
    IReadOnlyList<PreparationSkillInstanceView> Instances);

public sealed record PreparationCommandResult(
    bool Accepted,
    PreparationRejectCode Reject,
    long Revision);

public sealed record PreparationCompileResult(
    bool Accepted,
    PreparationRejectCode Reject,
    AuthoritySession? Session);

/// <summary>Authoritative per-order projection: total Jars and resolved Lv.1/2/3 trigger level.</summary>
public sealed record PreparationSkillOrderView(
    string Id,
    IReadOnlyList<OrderRequirement> Requirements,
    bool Enabled,
    long TotalJars,
    int ResolvedLevel,
    SkillPowerTierDefinition? ResolvedTier);

/// <summary>Seat-private owned skill instance with its configured orders and resolved levels.</summary>
public sealed record PreparationSkillInstanceView(
    string InstanceId,
    string DefinitionId,
    string Name,
    SkillKind Kind,
    SkillDefinition Definition,
    IReadOnlyList<PreparationSkillOrderView> Orders);

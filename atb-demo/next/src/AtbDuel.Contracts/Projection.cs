namespace AtbDuel.Contracts;

/// <summary>
/// Who is reading a projection. Player scopes receive their own character-domain details;
/// Spectator (and public replay) receives only public facts under the conservative default.
/// </summary>
public enum ViewerScope
{
    Player0 = 0,
    Player1 = 1,
    Spectator = 2,
}

/// <summary>Authority session lifecycle; distinct from rule phases and from pause of the clock.</summary>
public enum AuthoritySessionStatus
{
    Setup = 0,
    Active = 1,
    Paused = 2,
    Completed = 3,
    Closed = 4,
    /// <summary>
    /// Terminal quarantine: an embedded CommitFaulted world can never be resumed, adopted from a
    /// draft, advanced, or submitted to. A new game is the only path forward (ADR-0026).
    /// </summary>
    Faulted = 5,
}

public enum ProjectedModuleKind
{
    Producer = 0,
    Workbench = 1,
    Order = 2,
}

public enum ProjectedEventKind
{
    RoundStarted = 0,
    TickAdvanced = 1,
    ReadySelected = 2,
    PendingCancelled = 3,
    ActionConsumed = 4,
    ActionStepExecuted = 5,
    ActionSkipped = 6,
    DamageDealt = 7,
    Healed = 8,
    UnitDied = 9,
    UnitsSwapped = 10,
    WeaponSwitched = 11,
    WeaponConsumed = 12,
    OrderActionResolved = 13,
    AssemblyChanged = 14,
    RoundEnded = 15,
    UnitRemoved = 16,
    UnitAdvanced = 17,
    GameEnded = 18,
    OrderStageReached = 19,
    UnitMoved = 20,
}

public sealed record ModuleProjection
{
    public required int ModuleId { get; init; }
    public required string DefinitionId { get; init; }
    public required ProjectedModuleKind Kind { get; init; }
    public required bool Installed { get; init; }
    public required bool Enabled { get; init; }
    public string? RuntimeBlockReason { get; init; }
    public ProjectedProducerParameters? Producer { get; init; }
    public ProjectedWorkbenchParameters? Workbench { get; init; }
    public ProjectedOrderParameters? Order { get; init; }
}

/// <summary>Complete owner-visible configuration/runtime state of one producer instance.</summary>
public sealed record ProjectedProducerParameters
{
    public required int IntervalTicks { get; init; }
    public required int OutputKind { get; init; }
    public required int AmountPerCycle { get; init; }
    public required int BufferCapacity { get; init; }
    public string? Shape { get; init; }
    public required int Liquid { get; init; }
    public required int ElapsedTicks { get; init; }
    public required int Buffered { get; init; }
}

/// <summary>Complete owner-visible workbench loadout/parameters (including liquid ledger).</summary>
public sealed record ProjectedWorkbenchParameters
{
    public required int Slot { get; init; }
    public required int JarCapacity { get; init; }
    public required int LiquidCapacity { get; init; }
    public required int StoredLiquidType { get; init; }
    public required int StoredLiquidCount { get; init; }
    public required IReadOnlyList<string> MainShapes { get; init; }
    public required IReadOnlyList<string> ExtraShapes { get; init; }
    public required IReadOnlyList<int> AcceptedLiquids { get; init; }
    public string? BackendHandle { get; init; }
}

public sealed record ProjectedOrderRequirement(string Shape, int Liquid, int Count);

/// <summary>Complete owner-visible order definition and its content-bound skill.</summary>
public sealed record ProjectedOrderParameters
{
    public required int Type { get; init; }
    public required IReadOnlyList<ProjectedOrderRequirement> Requirements { get; init; }
}

/// <summary>One jar in an owner's private resource zone. Id is a local opaque identity.</summary>
public sealed record ProjectedJar
{
    public required string Id { get; init; }
    public required string Shape { get; init; }
    public required int Liquid { get; init; }
    public required bool IsLocked { get; init; }
    public string? LockedBy { get; init; }
    public int? LockedExecutionId { get; init; }
    public required int Zone { get; init; }
}

public sealed record ProjectedLiquidLedger
{
    public required int Liquid { get; init; }
    public required int Count { get; init; }
    public required int ReservedCount { get; init; }
    public required int AvailableCount { get; init; }
}

public sealed record ProjectedLiquidReservation(int ExecutionId, int Count);

public sealed record ProjectedWorkbenchQueueEntry
{
    public required int ExecutionId { get; init; }
    public required string Operation { get; init; }
    public required string JarShape { get; init; }
    public required int JarLiquid { get; init; }
    public int? JarExecutionId { get; init; }
}

/// <summary>Owner-only resource-zone ledger: per-jar types/locks plus loose liquid accounting.</summary>
public sealed record ProjectedZoneDetail
{
    public required int Zone { get; init; }
    public required int Version { get; init; }
    public required int JarCapacity { get; init; }
    public required int LiquidCapacity { get; init; }
    public required int StoredLiquidType { get; init; }
    public required int StoredLiquidCount { get; init; }
    public required int ReservedLiquidCount { get; init; }
    public required int AvailableLiquidCount { get; init; }
    public string? WorkbenchId { get; init; }
    public required int SlotGeneration { get; init; }
    public required IReadOnlyList<ProjectedJar> Jars { get; init; }
    public required IReadOnlyList<ProjectedLiquidLedger> LiquidStocks { get; init; }
    public required IReadOnlyList<ProjectedLiquidReservation> Reservations { get; init; }
    public required IReadOnlyList<int> AcceptedLiquids { get; init; }
}

/// <summary>Backend runtime workbench state (generation, occupancy, queue) for the owner only.</summary>
public sealed record ProjectedWorkbenchState
{
    public required string Handle { get; init; }
    public required string Id { get; init; }
    public int? InstalledAt { get; init; }
    public required int Generation { get; init; }
    public required int JarCapacity { get; init; }
    public required int LiquidCapacity { get; init; }
    public required IReadOnlyList<string> MainShapes { get; init; }
    public required IReadOnlyList<string> ExtraShapes { get; init; }
    public required IReadOnlyList<int> AcceptedLiquids { get; init; }
    public required int StoredLiquidType { get; init; }
    public required int StoredLiquidCount { get; init; }
    public required int ReservedLiquidCount { get; init; }
    public required int AvailableLiquidCount { get; init; }
    public required int QueueCount { get; init; }
    public required int JarCount { get; init; }
    public required IReadOnlyList<ProjectedWorkbenchQueueEntry> Queue { get; init; }
    public required int PendingResultCount { get; init; }
}

public sealed record ProjectedExecutionState
{
    public required string Handle { get; init; }
    public required int State { get; init; }
    public required int StepCount { get; init; }
    public required int EventCount { get; init; }
    public required int DeliveredJars { get; init; }
    public required int TotalJars { get; init; }
    public required int StageIndex { get; init; }
    public required string StageName { get; init; }
    public required bool StageOk { get; init; }
    public required int ActualCost { get; init; }
    public int? ExecutionId { get; init; }
}

public sealed record ProjectedResourceWorldDetails
{
    public required IReadOnlyList<ProjectedZoneDetail> Zones { get; init; }
    public required IReadOnlyList<ProjectedWorkbenchState> Workbenches { get; init; }
    public required IReadOnlyList<ProjectedExecutionState> Executions { get; init; }
}

/// <summary>Complete owner-visible definition of a weapon held by an own unit.</summary>
public enum ProjectedDamageChannel
{
    Strike = 0,
    Slash = 1,
    Wood = 2,
    Fire = 3,
    Earth = 4,
    Metal = 5,
    Water = 6,
}

public sealed record ProjectedWeaponDamageComponent(ProjectedDamageChannel Channel, int Amount);

public sealed record ProjectedSkillEffectComponent(ProjectedDamageChannel? Channel, int Amount);

public enum ProjectedArmorLayer
{
    Physical = 0,
    Magic = 1,
}

/// <summary>
/// One structured channel result from a damage settlement. Fixed-point values use scale 10000;
/// Detail remains available as a legacy display summary.
/// </summary>
public sealed record ProjectedDamageOutcome(
    ProjectedDamageChannel? Channel,
    ProjectedArmorLayer? Layer,
    long RawDamageFixed,
    long ArmorConsumptionFixed,
    long ArmorSpentFixed,
    long OverflowFixed,
    bool BrokeArmor,
    bool BypassedArmor);

/// <summary>Final channel resistance factor k_c in basis points (10000 = 1.00).</summary>
public sealed record ProjectedChannelResistance(ProjectedDamageChannel Channel, int BasisPoints);

public sealed record ProjectedWeapon
{
    public required string Id { get; init; }
    public required string CategoryId { get; init; }
    public required int TickModifier { get; init; }
    public required int DamagePerHit { get; init; }
    public required int HitCount { get; init; }
    public required int Range { get; init; }
    public required ProjectedSkillTargetMode TargetMode { get; init; }
    public required int MaxTargets { get; init; }
    public string AttackKind { get; init; } = "Physical";
    public IReadOnlyList<ProjectedWeaponDamageComponent> DamagePanel { get; init; } = [];
    public int BaseDamage { get; init; }
    public int PhysicalCoefficientBasisPoints { get; init; }
    public int MagicCoefficientBasisPoints { get; init; }
    public IReadOnlyList<int>? SegmentMultipliersBasisPoints { get; init; }
    public bool CanSelectTargetsBehindUnits { get; init; } = true;
    public string? AttributeGrade { get; init; }
    public int PatternWidth { get; init; } = 1;
    public ProjectedPatternAffectedSide Affected { get; init; } = ProjectedPatternAffectedSide.Enemy;
    public bool RequiresOccupant { get; init; } = true;
    public ProjectedBlockerRule Blocker { get; init; } = ProjectedBlockerRule.None;
    /// <summary>是否以中心格为锚选取目标；false 表示旧式全向自由选角。</summary>
    public bool CenterAnchored { get; init; }
}

/// <summary>受影响阵营：Enemy/Ally 为旧二分，Both 表达友伤或双向作用。</summary>
public enum ProjectedPatternAffectedSide
{
    Enemy = 0,
    Ally = 1,
    Both = 2,
}

/// <summary>射线阻拦规则，与受影响阵营正交：None 可越过，FirstUnit 由首个活着的占位单位截断。</summary>
public enum ProjectedBlockerRule
{
    None = 0,
    FirstUnit = 1,
}

/// <summary>
/// Neutral projection of one liquid stock. Liquid is the ordinal of the source LiquidKind
/// (Empty=0/Yin=1/Yang=2); Contracts deliberately carries no Characters/v3 type.
/// </summary>
public sealed record ProjectedLiquidStock(int Liquid, int Count, int AvailableCount);

public enum ProjectedStateFactKind
{
    Exists = 0,
    Frozen = 1,
    Dead = 2,
    Lost = 3,
    /// <summary>Latest observed order-execution stage on an order-instance subject (owner-only).</summary>
    OrderStage = 4,
}

public enum ProjectedStateFactVisibility
{
    OwnerPrivate = 0,
    Public = 1,
}

/// <summary>One first-class state fact, visible only inside an owner-full projection.</summary>
public sealed record ProjectedStateFact
{
    public required string Subject { get; init; }
    public required ProjectedStateFactKind Kind { get; init; }
    public required bool Value { get; init; }
    public required string Source { get; init; }
    public required string Reason { get; init; }
    public required int Revision { get; init; }
    public required int Tick { get; init; }
    public required ProjectedStateFactVisibility Visibility { get; init; }
    /// <summary>Order-stage facts only: observed scheduler state name (e.g. Operating, Delivered).</summary>
    public string? Stage { get; init; }
    /// <summary>Order-stage facts only: scheduler round ordinal inside the macro.</summary>
    public int? SchedulerTick { get; init; }
    public int? StageIndex { get; init; }
    public string? StageName { get; init; }
    public bool? StageOk { get; init; }
    /// <summary>
    /// Causal link within the owner's event stream: Sequence of the owning viewer's event that
    /// caused this fact write (null if command-rooted or not visible in that stream).
    /// </summary>
    public long? CauseSequence { get; init; }
}

public enum ProjectedDomainEventKind
{
    ProducerProduced = 0,
    ResourceDelivered = 1,
    ProducerDeliveryBlocked = 2,
    OrderMonitorRefreshed = 3,
    OrderStageTransitioned = 4,
    OrderMacroCompleted = 5,
    AssemblyChanged = 6,
    DomainFrozen = 7,
    ResourceTransferred = 8,
    WorkbenchRuntimeBlocked = 9,
    ResourceTransferFaulted = 10,
}

public enum ProjectedResourceTransferDirection
{
    Outgoing = 0,
    Incoming = 1,
}

/// <summary>
/// Owner-only character-domain event with its unified causal anchor. Identity is
/// (<see cref="DomainId"/>, <see cref="Sequence"/>); <see cref="CauseSequence"/> points to the
/// Sequence of the kernel event in the owner's event stream that caused it, so domain and
/// kernel events form one causal graph inside the owner's projection. Public/spectator
/// projections never carry this list.
/// </summary>
public sealed record ProjectedDomainEvent
{
    public required int DomainId { get; init; }
    public required int Sequence { get; init; }
    public long? CauseSequence { get; init; }
    public required ProjectedDomainEventKind Kind { get; init; }
    public int? ModuleId { get; init; }
    public int? Amount { get; init; }
    public int? Buffered { get; init; }
    public string? Shape { get; init; }
    public int? Liquid { get; init; }
    public string? State { get; init; }
    public bool? Feasible { get; init; }
    public string? ErrorCode { get; init; }
    public int? StageIndex { get; init; }
    public string? StageName { get; init; }
    public bool? StageOk { get; init; }
    public int? SchedulerTick { get; init; }
    public int? DeliveredJars { get; init; }
    public int? TotalJars { get; init; }
    public int? AssemblyVersion { get; init; }
    /// <summary>Counterpart character domain for an owner-private resource transfer event.</summary>
    public int? CounterpartDomainId { get; init; }
    public ProjectedResourceTransferDirection? TransferDirection { get; init; }
    /// <summary>资源转移故障中尚未从源侧转移的 JAR 数量。</summary>
    public int? UntransferredJarCount { get; init; }
    /// <summary>资源转移故障中已经实际交付到目标侧的 JAR 标识。</summary>
    public IReadOnlyList<string>? TransferredJarIds { get; init; }
    /// <summary>资源转移故障是否需要人工恢复。</summary>
    public bool? RequiresManualRecovery { get; init; }
    public string? Detail { get; init; }
}

public enum ProjectedRegistryRecordKind
{
    Entity = 0,
    ActionSlot = 1,
    AbilitySource = 2,
    OrderExecution = 3,
}

public enum ProjectedAbilitySourceKind
{
    WeaponSkill = 0,
    OrderSkill = 1,
    CharacterSkill = 2,
}

/// <summary>One registered battle subject and its source provenance (owner-full only).</summary>
public sealed record ProjectedRegisteredSlot
{
    public required string Subject { get; init; }
    public required ProjectedRegistryRecordKind Kind { get; init; }
    public required string OwnerSubject { get; init; }
    public required string SourceId { get; init; }
    public required int Tick { get; init; }
    public required ProjectedStateFactVisibility Visibility { get; init; }
    public string? ActionSlot { get; init; }
    public ProjectedAbilitySourceKind? SourceKind { get; init; }
    public int? WeaponOrdinal { get; init; }
    public int? OrderId { get; init; }
}

/// <summary>
/// Owner-private derived "after executing this order once" resource projection. It is a
/// prediction (current snapshot plus the engine's forwarded future deltas), never a committed
/// fact, and is invalidated together with the readout token. All fields are neutral primitives.
/// </summary>
public sealed record ProjectedExpectedResource(
    int CurrentBackendVersion,
    int JarCount,
    int JarCapacity,
    IReadOnlyList<ProjectedLiquidStock> LiquidStocks,
    int LiquidConsumed,
    int LiquidRecovered,
    int LiquidTransferred,
    long SessionRevision);

public enum ProjectedSkillEffect
{
    Damage = 0,
    Heal = 1,
}

public enum ProjectedSkillTargetSide
{
    Enemy = 0,
    Ally = 1,
}

public enum ProjectedSkillTargetMode
{
    Single = 0,
    Group = 1,
    Random = 2,
}

/// <summary>
/// Neutral, read-only description of the skill bound to an owner's order definition. This is
/// rule metadata only; it carries no character-domain reference and no private opponent data.
/// </summary>
public sealed record ProjectedOrderSkill
{
    public required string SkillId { get; init; }
    public required string Name { get; init; }
    /// <summary>Skill effect level (1..3) resolved from the delivered order's total Jar demand.</summary>
    public int Level { get; init; }
    public required ProjectedSkillEffect Effect { get; init; }
    public required ProjectedSkillTargetSide TargetSide { get; init; }
    public required ProjectedSkillTargetMode TargetMode { get; init; }
    public required int Range { get; init; }
    public required int Value { get; init; }
    public required int MaxTargets { get; init; }
    public required bool AllowSelf { get; init; }
    public bool CanSelectTargetsBehindUnits { get; init; } = true;
    public string? AttributeGrade { get; init; }
    public IReadOnlyList<ProjectedSkillEffectComponent> Effects { get; init; } = [];
    public string? AttackKind { get; init; }
    public int AttributeCoefficientBasisPoints { get; init; }
    public int HitCount { get; init; } = 1;
    public IReadOnlyList<int>? SegmentMultipliersBasisPoints { get; init; }
    public int PatternWidth { get; init; } = 1;
    public ProjectedPatternAffectedSide Affected { get; init; } = ProjectedPatternAffectedSide.Enemy;
    public bool RequiresOccupant { get; init; } = true;
    public ProjectedBlockerRule Blocker { get; init; } = ProjectedBlockerRule.None;
    /// <summary>是否以中心格为锚选取目标；false 表示旧式全向自由选角。</summary>
    public bool CenterAnchored { get; init; }
}

/// <summary>Owner-private derived monitor readout. The token is an opaque cache stamp, not authority.</summary>
public sealed record ReadoutProjection
{
    public required int ModuleId { get; init; }
    public required string Token { get; init; }
    public required bool Feasible { get; init; }
    public string? ErrorCode { get; init; }
    public required int PlannerCost { get; init; }
    public required int TotalJars { get; init; }
    public ProjectedExpectedResource? ExpectedResource { get; init; }
    public ProjectedOrderSkill? Skill { get; init; }
}

/// <summary>Owner-private summary of one embedded character domain (resources, modules, readouts).</summary>
public sealed record OwnerDomainProjection
{
    public required int DomainId { get; init; }
    public required int AssemblyVersion { get; init; }
    public required int LastWorldTick { get; init; }
    public required bool Frozen { get; init; }
    public string? FrozenReason { get; init; }
    public required int BackendVersion { get; init; }
    public required int JarCount { get; init; }
    public required int JarCapacity { get; init; }
    public required int LiquidCapacity { get; init; }
    public required IReadOnlyList<ModuleProjection> Modules { get; init; }
    public required IReadOnlyList<ReadoutProjection> Readouts { get; init; }
    public ProjectedResourceWorldDetails? World { get; init; }
    /// <summary>Owner-only state ledger slice for this unit's subjects.</summary>
    public required IReadOnlyList<ProjectedStateFact> StateFacts { get; init; }
    /// <summary>Owner-only push-registration records for this unit's subjects.</summary>
    public required IReadOnlyList<ProjectedRegisteredSlot> RegisteredSlots { get; init; }
    /// <summary>Owner-only domain events causally anchored to kernel event ids.</summary>
    public required IReadOnlyList<ProjectedDomainEvent> DomainEvents { get; init; }
}

/// <summary>
/// One player-configured order instance owned by a concrete skill instance. Its requirements
/// are editable; TotalJars and ResolvedLevel are computed by the authority (Level 0 = below Lv.1).
/// </summary>
public sealed record ProjectedSkillOrderInstance
{
    public required string Id { get; init; }
    public required IReadOnlyList<ProjectedOrderRequirement> Requirements { get; init; }
    public bool Enabled { get; init; } = true;
    public required int TotalJars { get; init; }
    public required int ResolvedLevel { get; init; }
    public ProjectedOrderSkill? ResolvedEffect { get; init; }
}

/// <summary>Owner-only identity and configured order instances for one concrete skill instance.</summary>
public sealed record ProjectedSkillInstance
{
    public required string Id { get; init; }
    public required string DefinitionId { get; init; }
    public required string Name { get; init; }
    public string Kind { get; init; } = "Weapon";
    public required IReadOnlyList<ProjectedSkillOrderInstance> Orders { get; init; }
}

/// <summary>Owner-only view of one fixed-capacity installation slot.</summary>
public sealed record ProjectedSkillSlot
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public string? InstalledSkillId { get; init; }
}

/// <summary>
/// One own unit's owner-only projection: private domain summary plus own weapon slots.
/// The reserve weapon identity stays hidden from other viewers until revealed by rules.
/// </summary>
public sealed record OwnerUnitProjection
{
    public required int UnitId { get; init; }
    /// <summary>Owner-private resource-domain projection; null when the character has no resource system.</summary>
    public required OwnerDomainProjection? Domain { get; init; }
    public string? RoleInstanceId { get; init; }
    public string? CurrentWeaponId { get; init; }
    public string? ReserveWeaponId { get; init; }
    public string? CurrentWeaponInstanceId { get; init; }
    public string? ReserveWeaponInstanceId { get; init; }
    public ProjectedWeapon? CurrentWeapon { get; init; }
    public ProjectedWeapon? ReserveWeapon { get; init; }
    public IReadOnlyList<ProjectedSkillSlot> CharacterSkillSlots { get; init; } = [];
    public IReadOnlyList<ProjectedSkillSlot> CurrentWeaponSkillSlots { get; init; } = [];
    public IReadOnlyList<ProjectedSkillSlot> ReserveWeaponSkillSlots { get; init; } = [];
    public IReadOnlyList<ProjectedSkillInstance> CharacterSkills { get; init; } = [];
    public IReadOnlyList<ProjectedSkillInstance> CurrentWeaponSkills { get; init; } = [];
    public IReadOnlyList<ProjectedSkillInstance> ReserveWeaponSkills { get; init; } = [];
}

/// <summary>
/// A viewer-scoped read-only projection at one public revision. Hidden facts (opponent
/// domains, reserve weapon identity before reveal, order ids/tokens) are absent from this
/// object and from its serialized form — not merely hidden in a UI layer.
/// </summary>
public sealed record PlayerView
{
    public required string ApiVersion { get; init; }
    public required ViewerScope Viewer { get; init; }
    public required AuthoritySessionStatus Status { get; init; }
    public required MatchSnapshot Battle { get; init; }
    public required long LastEventSequence { get; init; }
    public IReadOnlyList<OwnerUnitProjection>? OwnUnits { get; init; }
}

/// <summary>
/// One viewer-visible projected event. Payload fields are optional: fields absent from the
/// viewer's classification are left null; owner-only facts (order id, jar counts, assembly
/// versions) appear only in the owner's stream. Sequences are contiguous per viewer stream
/// so hidden events never reveal their existence through gaps.
/// </summary>
public sealed record ProjectedEvent
{
    public required long Sequence { get; init; }
    public required long Revision { get; init; }
    public required ProjectedEventKind Kind { get; init; }
    public int? UnitId { get; init; }
    public int? TargetUnitId { get; init; }
    public int? Amount { get; init; }
    public int? BeforeHp { get; init; }
    public int? AfterHp { get; init; }
    public int? FromCell { get; init; }
    public int? ToCell { get; init; }
    public int? Round { get; init; }
    public int? WorldTick { get; init; }
    public int? OrderId { get; init; }
    public int? DeliveredJars { get; init; }
    public int? TotalJars { get; init; }
    public int? ActualCost { get; init; }
    public string? SkillInstanceId { get; init; }
    public string? SkillOrderInstanceId { get; init; }
    public int? EventCount { get; init; }
    public int? FromVersion { get; init; }
    public int? ToVersion { get; init; }
    public string? ActionId { get; init; }
    public ActionRejectCode? RejectCode { get; init; }
    public string? Outcome { get; init; }
    public string? WeaponId { get; init; }
    public string? OtherWeaponId { get; init; }
    /// <summary>
    /// Legacy human-readable summary. For damage events, per-channel numbers are independently
    /// rounded; use DamageOutcomes rather than parsing or summing this string.
    /// </summary>
    public string? Detail { get; init; }
    /// <summary>Structured per-channel damage settlement results; null for non-settlement events.</summary>
    public IReadOnlyList<ProjectedDamageOutcome>? DamageOutcomes { get; init; }
    /// <summary>Order-stage events only: scheduler round ordinal inside that order macro.</summary>
    public int? SchedulerTick { get; init; }
    /// <summary>Order-stage events only: embedded scheduler stage index/name and pass flag.</summary>
    public int? StageIndex { get; init; }
    public string? StageName { get; init; }
    public bool? StageOk { get; init; }
    /// <summary>
    /// Causal link within this viewer's own stream: the Sequence of the event in the same
    /// viewer stream that directly caused this event; null when the cause is not visible to
    /// this viewer or the event is command-rooted. Never a global kernel counter, so hidden
    /// events cannot be inferred from gaps.
    /// </summary>
    public long? CauseSequence { get; init; }
}

/// <summary>
/// Projected replay exported through the same single projection point as live views:
/// no authoritative seed, hidden configuration, internal scheduler trace or hidden ids.
/// </summary>
public sealed record ProjectedReplay
{
    public required string ApiVersion { get; init; }
    public required ViewerScope Viewer { get; init; }
    public required PlayerView InitialView { get; init; }
    public required IReadOnlyList<ProjectedEvent> Events { get; init; }
    public required PlayerView FinalView { get; init; }
}

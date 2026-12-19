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
}

public sealed record ModuleProjection
{
    public required int ModuleId { get; init; }
    public required string DefinitionId { get; init; }
    public required ProjectedModuleKind Kind { get; init; }
    public required bool Installed { get; init; }
    public required bool Enabled { get; init; }
}

/// <summary>
/// Neutral projection of one liquid stock. Liquid is the ordinal of the source LiquidKind
/// (Empty=0/Yin=1/Yang=2); Contracts deliberately carries no Characters/v3 type.
/// </summary>
public sealed record ProjectedLiquidStock(int Liquid, int Count, int AvailableCount);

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
}

/// <summary>
/// One own unit's owner-only projection: private domain summary plus own weapon slots.
/// The reserve weapon identity stays hidden from other viewers until revealed by rules.
/// </summary>
public sealed record OwnerUnitProjection
{
    public required int UnitId { get; init; }
    public required OwnerDomainProjection Domain { get; init; }
    public string? CurrentWeaponId { get; init; }
    public string? ReserveWeaponId { get; init; }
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
    public int? EventCount { get; init; }
    public int? FromVersion { get; init; }
    public int? ToVersion { get; init; }
    public string? ActionId { get; init; }
    public ActionRejectCode? RejectCode { get; init; }
    public string? Outcome { get; init; }
    public string? WeaponId { get; init; }
    public string? OtherWeaponId { get; init; }
    public string? Detail { get; init; }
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

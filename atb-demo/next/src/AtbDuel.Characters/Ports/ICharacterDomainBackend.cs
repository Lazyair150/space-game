namespace AtbDuel.Characters;

/// <summary>Opaque backend handle for an installed workbench module; never a v3 type.</summary>
public readonly record struct BackendModuleHandle(Guid Value)
{
    public static BackendModuleHandle New() => new(Guid.NewGuid());
}

public sealed record BackendModuleInstallResult(bool Accepted, BackendModuleHandle? Handle, string? ErrorCode);

/// <summary>
/// Backend-neutral projection of the engine's order preview. The four future-delta fields are
/// forwarded verbatim from the engine's authoritative preview (they are a prediction, not a fact):
/// no engine type ever appears here. Defaults keep older in-memory backends source-compatible.
/// </summary>
public sealed record OrderPreviewView(
    bool Feasible,
    string? ErrorCode,
    int PlannerCost,
    int TotalJars,
    int BackendVersion,
    int LiquidConsumed = 0,
    int LiquidRecovered = 0,
    int LiquidTransferred = 0,
    long SessionRevision = 0);

/// <summary>
/// Derived "after executing this order once" resource reading. It is the current resource
/// snapshot plus the engine's future liquid deltas — a prediction carried by the monitor readout,
/// never written back to the engine and never a committed fact. Invalidated by the readout stamp.
/// </summary>
public sealed record ExpectedResourceView(
    int CurrentBackendVersion,
    int JarCount,
    int JarCapacity,
    IReadOnlyList<ResourceLiquidStockView> LiquidStocks,
    int LiquidConsumed,
    int LiquidRecovered,
    int LiquidTransferred,
    long SessionRevision);

public enum OrderMacroOutcome
{
    Delivered = 0,
    Failed = 1,
    Aborted = 2,
    Faulted = 3,
    NotStarted = 4,
    Blocked = 5,
    LimitReached = 6,
    Cancelled = 7,
}

/// <summary>
/// Backend-neutral scheduler state of one order macro observation. Mirrors the embedded
/// engine's state names without leaking engine types through the port.
/// </summary>
public enum OrderExecutionStageState
{
    Created = 0,
    Locked = 1,
    Ready = 2,
    WaitingBench = 3,
    Operating = 4,
    Gate = 5,
    Delivered = 6,
    Aborted = 7,
    Failed = 8,
    Faulted = 9,
}

/// <summary>
/// One observed stage transition during a bounded order macro. <see cref="SchedulerTick"/> is
/// the scheduler round ordinal inside this macro (0 = start snapshot, n = after nth round).
/// These are observations reported by the backend, never a second authority.
/// </summary>
public sealed record OrderStageObservation(
    int SchedulerTick,
    OrderExecutionStageState State,
    int StageIndex,
    string StageName,
    bool StageOk,
    int StepCount,
    int EventCount,
    int DeliveredJars,
    int TotalJars,
    int ActualCost);

public sealed record OrderExecutionView(
    OrderMacroOutcome Outcome,
    string? ErrorCode,
    int DeliveredJars,
    int TotalJars,
    int EventCount,
    int ActualCost)
{
    /// <summary>
    /// Ordered stage transitions observed while the macro ran (start snapshot, each changed
    /// stage/state, and the terminal/abort state). Empty for backends that do not report them.
    /// </summary>
    public IReadOnlyList<OrderStageObservation> Stages { get; init; } = [];
}

public sealed record ResourceLiquidStockView(LiquidKind Liquid, int Count, int AvailableCount);

public sealed record ResourceView(
    int BackendVersion,
    int JarCount,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<ResourceLiquidStockView> LiquidStocks,
    bool Faulted = false);

// ---- Owner-full embedded-world detail (ADR-0026) -------------------------------------------
// These are backend-neutral, immutable snapshots for the owning viewer only. Authority maps them
// to Contracts types; they must never enter the public battle snapshot or spectator stream.

public sealed record ResourceJarView(
    string Id,
    string Shape,
    LiquidKind Liquid,
    bool IsLocked,
    string? LockedBy,
    int? LockedExecutionId);

public sealed record ResourceLiquidLedgerView(
    LiquidKind Liquid,
    int Count,
    int ReservedCount,
    int AvailableCount);

public sealed record ResourceReservationView(int ExecutionId, int Count);

public sealed record ResourceZoneView(
    int Zone,
    int Version,
    int JarCapacity,
    int LiquidCapacity,
    int StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    string? WorkbenchId,
    int SlotGeneration,
    IReadOnlyList<ResourceJarView> Jars,
    IReadOnlyList<ResourceLiquidLedgerView> LiquidStocks,
    IReadOnlyList<ResourceReservationView> Reservations,
    IReadOnlyList<int> AcceptedLiquids);

public sealed record ResourceWorkbenchQueueView(
    int ExecutionId,
    string Operation,
    string JarShape,
    int JarLiquid,
    int? JarExecutionId);

public sealed record ResourceWorkbenchStateView(
    Guid Handle,
    string Id,
    int? InstalledAt,
    int Generation,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<int> AcceptedLiquids,
    int StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    int QueueCount,
    int JarCount,
    IReadOnlyList<ResourceWorkbenchQueueView> Queue,
    int PendingResultCount);

public sealed record ResourceExecutionView(
    string Handle,
    int State,
    int StepCount,
    int EventCount,
    int DeliveredJars,
    int TotalJars,
    int StageIndex,
    string StageName,
    bool StageOk,
    int ActualCost,
    int? ExecutionId);

/// <summary>Full owner-facing resource-world snapshot; never a spectator/public DTO.</summary>
public sealed record ResourceWorldDetailsView(
    IReadOnlyList<ResourceZoneView> Zones,
    IReadOnlyList<ResourceWorkbenchStateView> Workbenches,
    IReadOnlyList<ResourceExecutionView> Executions);

/// <summary>
/// Capability exposed by backends that can provide their complete owner-facing snapshot.
/// Generic test backends may omit it; the real embedded v3 backend implements it.
/// </summary>
public interface ICharacterDomainDetailSource
{
    ResourceWorldDetailsView CaptureResourceDetails();
}

/// <summary>
/// Port between the character domain and its embedded production/monitor/order-macro engine.
/// Implementations isolate all v3 details; tests can substitute an in-memory implementation.
/// All members are deterministic for a fixed command sequence.
/// </summary>
public interface ICharacterDomainBackend : IDisposable
{
    string BackendId { get; }

    ResourceView CaptureResource();

    bool AddLiquid(LiquidKind liquid, int count);

    bool AddJar(ShapeId shape, LiquidKind liquid);

    BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition);

    bool RemoveWorkbench(BackendModuleHandle handle);

    OrderPreviewView PreviewOrder(OrderModuleDefinition definition);

    OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks);
}

/// <summary>
/// Optional transactional capability. A fork is an isolated backend at the same logical state;
/// committing it is done by the owning <see cref="CharacterDomain"/>, never by the backend.
/// </summary>
public interface IForkableCharacterDomainBackend : ICharacterDomainBackend
{
    ICharacterDomainBackend CreateFork();

    /// <summary>
    /// Called on the previously active backend after a fork has become the active backend.
    /// Returning true means the old backend was retained (for example as a synchronised standby)
    /// and must not be disposed by the domain.
    /// </summary>
    bool RetainAfterFork(ICharacterDomainBackend adoptedFork) => false;
}

/// <summary>Optional capability for ephemeral previews that must not consume a cached transaction standby.</summary>
public interface IPreviewForkableCharacterDomainBackend : IForkableCharacterDomainBackend
{
    ICharacterDomainBackend CreatePreviewFork();
}

/// <summary>Outcome of the optional resource-transfer capability between two character backends.</summary>
public enum ResourceTransferAttempt
{
    /// <summary>The pair cannot form a resource-transfer event; an otherwise legal swap is only a swap.</summary>
    NotEligible = 0,
    Completed = 1,
    Faulted = 2,
}

/// <summary>
/// Optional cross-world capability. The source backend owns the deterministic macro-event plan;
/// the target stays behind this port so the character layer never sees v3 types (ADR-0029).
/// </summary>
public interface ICharacterDomainResourceTransferBackend
{
    ResourceTransferAttempt ExecuteResourceTransfer(ICharacterDomainBackend target);
}

public sealed record CharacterDomainBackendSpec(ShapeCatalog Shapes, CharacterDomainSetup Setup);

public interface ICharacterDomainBackendFactory
{
    ICharacterDomainBackend Create(CharacterDomainBackendSpec spec);
}

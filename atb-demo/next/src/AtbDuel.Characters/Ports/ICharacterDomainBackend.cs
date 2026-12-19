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

public sealed record OrderExecutionView(
    OrderMacroOutcome Outcome,
    string? ErrorCode,
    int DeliveredJars,
    int TotalJars,
    int EventCount,
    int ActualCost);

public sealed record ResourceLiquidStockView(LiquidKind Liquid, int Count, int AvailableCount);

public sealed record ResourceView(
    int BackendVersion,
    int JarCount,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<ResourceLiquidStockView> LiquidStocks);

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

public sealed record CharacterDomainBackendSpec(ShapeCatalog Shapes, CharacterDomainSetup Setup);

public interface ICharacterDomainBackendFactory
{
    ICharacterDomainBackend Create(CharacterDomainBackendSpec spec);
}

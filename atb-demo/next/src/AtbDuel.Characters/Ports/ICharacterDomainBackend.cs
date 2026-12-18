namespace AtbDuel.Characters;

/// <summary>Opaque backend handle for an installed workbench module; never a v3 type.</summary>
public readonly record struct BackendModuleHandle(Guid Value)
{
    public static BackendModuleHandle New() => new(Guid.NewGuid());
}

public sealed record BackendModuleInstallResult(bool Accepted, BackendModuleHandle? Handle, string? ErrorCode);

public sealed record OrderPreviewView(
    bool Feasible,
    string? ErrorCode,
    int PlannerCost,
    int TotalJars,
    int BackendVersion);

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

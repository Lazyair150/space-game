namespace JarSystem.V3.Contracts;

/// <summary>V3 当前固定世界拓扑中的语义区域；不是任意动态 Zone 身份。</summary>
public enum V3Zone
{
    Resource,
    Main,
    Secondary,
    Order,
}

public enum V3Liquid
{
    Empty,
    Yin,
    Yang,
}

public enum V3OrderType
{
    A,
    B,
}

public enum V3ExecutionState
{
    Created,
    Locked,
    Ready,
    WaitingBench,
    Operating,
    Gate,
    Delivered,
    Aborted,
    Failed,
}

public enum V3ErrorCode
{
    None,
    InvalidArgument,
    NotFound,
    NotInstalled,
    NotFeasible,
    RuleRejected,
    Capacity,
    WorldSealed,
    ReentrantMutation,
    WrongThread,
    Disposed,
    WorldFaulted,
    InternalError,
}

public readonly record struct V3WorldId(Guid Value)
{
    public static V3WorldId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString("N");
}

public readonly record struct V3WorkbenchId(Guid Value)
{
    public static V3WorkbenchId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString("N");
}

public readonly record struct V3JarId(Guid Value)
{
    public static V3JarId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString("N");
}

public readonly record struct V3ExecutionHandle(Guid Value)
{
    public static V3ExecutionHandle New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString("N");
}

public readonly record struct V3JarType(string Shape, V3Liquid Liquid);

/// <summary>Workbench 的创建定义。Identity 为空时由 Runtime 生成稳定 GUID。</summary>
public sealed record V3WorkbenchDefinition(
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<V3Liquid> AcceptedLiquids,
    V3Liquid StoredLiquidType,
    int StoredLiquidCount,
    Guid? Identity = null);

/// <summary>
/// 装配阶段的初始 Jar。<see cref="Identity"/> 为空时由 Core 生成稳定身份；
/// 宿主在需要跨会话恢复或可复现重放时显式传入同一身份（与 <see cref="V3WorkbenchDefinition.Identity"/> 同构）。
/// </summary>
public sealed record V3InitialJar(V3Zone Zone, V3JarType Type, Guid? Identity = null);

/// <summary>创建 Session 时使用的初始世界装配；未指定的 Main/Secondary 保持空槽。</summary>
public sealed record V3WorldOptions(
    V3WorkbenchDefinition? MainWorkbench = null,
    V3WorkbenchDefinition? SecondaryWorkbench = null,
    IReadOnlyList<V3InitialJar>? InitialJars = null,
    V3Liquid InitialResourceLiquidType = V3Liquid.Empty,
    int InitialResourceLiquidCount = 0);

/// <summary>资源地址必须且只能指定 Zone 或 Workbench 身份之一。</summary>
public readonly record struct V3ResourceAddress(V3Zone? Zone, V3WorkbenchId? Workbench)
{
    public static V3ResourceAddress InZone(V3Zone zone) => new(zone, null);
    public static V3ResourceAddress InWorkbench(V3WorkbenchId workbench) => new(null, workbench);
    public bool IsValid => Zone.HasValue ^ Workbench.HasValue;
}

public sealed record V3OrderRequest(
    V3OrderType Type,
    IReadOnlyDictionary<V3JarType, int> Counts);

public enum V3OrderActionKind
{
    Gate,
    WorkbenchOperation,
    PhaseAdvance,
}

public sealed record V3OrderJarRequirement(
    V3Zone Zone,
    V3JarType Type,
    int Count,
    bool Operated = false);

public sealed record V3OrderLiquidRequirement(
    V3Zone Zone,
    V3Liquid Type,
    int Count);

public sealed record V3OrderActionPreview(
    V3OrderActionKind Kind,
    V3Zone? FromZone,
    V3Zone? ToZone,
    V3Zone? WorkbenchZone,
    string? Operation,
    V3JarType? SourceJar,
    V3JarType? TargetJar,
    V3Liquid LiquidType,
    int LiquidCount,
    int LiquidCost,
    int PlannerCost,
    int FromPhase,
    int ToPhase,
    IReadOnlyList<V3OrderJarRequirement> JarPayload,
    string Description);

public sealed record V3OrderPreview(
    bool Feasible,
    V3ErrorCode ErrorCode,
    string? Message,
    string? DetailCode,
    int WorldVersion,
    long SessionRevision,
    int TotalJars,
    int PlannerCost,
    IReadOnlyList<V3Zone> Route,
    IReadOnlyList<V3OrderActionPreview> Actions,
    IReadOnlyList<V3OrderJarRequirement> JarRequirements,
    IReadOnlyList<V3OrderLiquidRequirement> LiquidRequirements,
    int LiquidConsumed,
    int LiquidRecovered,
    int LiquidTransferred);

/// <summary>稳定的 API 命令结果；DetailCode 可携带槽位拒绝码等扩展分类。</summary>
public readonly record struct V3CommandResult(
    bool Accepted,
    V3ErrorCode ErrorCode,
    string? Message = null,
    string? DetailCode = null,
    Guid? EntityId = null)
{
    public static V3CommandResult Success(Guid? entityId = null) =>
        new(true, V3ErrorCode.None, null, null, entityId);

    public static V3CommandResult Reject(
        V3ErrorCode errorCode,
        string message,
        string? detailCode = null) =>
        new(false, errorCode, message, detailCode);
}

public sealed record V3JarSnapshot(
    V3JarId Id,
    V3JarType Type,
    bool IsLocked,
    V3ExecutionHandle? LockedBy);

public sealed record V3ZoneSnapshot(
    V3Zone Zone,
    int Version,
    int JarCapacity,
    int LiquidCapacity,
    V3Liquid StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    V3WorkbenchId? WorkbenchId,
    int SlotGeneration,
    IReadOnlyList<V3JarSnapshot> Jars);

public sealed record V3WorkbenchSnapshot(
    V3WorkbenchId Id,
    V3Zone? InstalledAt,
    int Generation,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<V3Liquid> AcceptedLiquids,
    V3Liquid StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    int QueueCount);

/// <summary>
/// 一次执行的公开投影。<see cref="ActualCost"/> 是已发生事件的代价合计（执行事实），
/// 与 <see cref="V3OrderPreview.PlannerCost"/>（预测）是两套口径；宿主展示时必须分别标注「预计 / 实际」，
/// 不得用预测值冒充已发生的消耗（ADR-0008 V8）。
/// </summary>
public sealed record V3ExecutionSnapshot(
    V3ExecutionHandle Handle,
    V3ExecutionState State,
    int StepCount,
    int EventCount,
    int DeliveredJars,
    int TotalJars,
    int StageIndex,
    string StageName,
    bool StageOk,
    int ActualCost = 0);

public sealed record V3SchedulerTick(
    int Events,
    int Waiting,
    int Pumped,
    bool Blocked,
    IReadOnlyList<string> BlockReasons);

public sealed record V3SchedulerRun(
    int Ticks,
    int Events,
    bool Blocked);

public sealed record V3WorldSnapshot(
    V3WorldId Id,
    int Version,
    long SessionRevision,
    bool IsSealed,
    bool IsFaulted,
    int SchedulerTick,
    IReadOnlyList<V3ZoneSnapshot> Zones,
    IReadOnlyList<V3WorkbenchSnapshot> Workbenches,
    IReadOnlyList<V3ExecutionSnapshot> Executions);

public sealed class V3StateChangedEventArgs(
    V3WorldId worldId,
    int worldVersion,
    long sessionRevision,
    int schedulerTick,
    string reason) : EventArgs
{
    public V3WorldId WorldId { get; } = worldId;
    public int WorldVersion { get; } = worldVersion;
    public long SessionRevision { get; } = sessionRevision;
    public int SchedulerTick { get; } = schedulerTick;
    public string Reason { get; } = reason;
}

/// <summary>公开宿主契约版本；Preview 阶段不承诺跨预发布版本兼容。</summary>
public static class V3ApiVersion
{
    public const int Major = 1;
    public const int Minor = 0;
    public const int Patch = 0;
    public const string Version = "1.0.0-preview.6";
}

namespace AtbDuel.ResourceWorld.Contracts;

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
    Faulted,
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

/// <summary>本次 World 的形状目录项；Id 是稳定领域身份，Name/Symbol/Color 是展示语义。</summary>
public sealed record V3ShapeDefinition(int Id, string Name, string Symbol, string Color = "#7dd3fc");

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

/// <summary>
/// 创建 Session 时使用的初始世界装配；未指定的 Main/Secondary 保持空槽。
/// <see cref="WorldId"/> 为空时由 Runtime 生成新身份；宿主需要跨重放/重建的稳定世界身份时显式传入。
/// </summary>
public sealed record V3WorldOptions(
    V3WorkbenchDefinition? MainWorkbench = null,
    V3WorkbenchDefinition? SecondaryWorkbench = null,
    IReadOnlyList<V3InitialJar>? InitialJars = null,
    V3Liquid InitialResourceLiquidType = V3Liquid.Empty,
    int InitialResourceLiquidCount = 0,
    int ResourceJarCapacity = int.MaxValue,
    int ResourceLiquidCapacity = int.MaxValue,
    IReadOnlyList<V3Liquid>? ResourceAcceptedLiquids = null,
    IReadOnlyList<V3ShapeDefinition>? ShapeCatalog = null,
    Guid? WorldId = null);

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
    Guid? EntityId = null,
    long? MovementRegistrationId = null,
    int? MovementChannelPosition = null)
{
    public static V3CommandResult Success(Guid? entityId = null) =>
        new(true, V3ErrorCode.None, null, null, entityId);

    /// <summary>跨区命令已登记进世界移动通道；实际移动在后续 tick 发生。</summary>
    public static V3CommandResult Registered(long registrationId, int position) =>
        new(true, V3ErrorCode.None, null, null, null, registrationId, position);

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
    V3ExecutionHandle? LockedBy,
    int? LockedExecutionId = null);

/// <summary>
/// 一种液性在一个区域里的库存分账。区域可同时持有阴/阳液，
/// 因此"当前液性"这类单值字段只是提示，真实数量必须按 <see cref="Type"/> 读取（ADR-0010 D4）。
/// </summary>
public sealed record V3LiquidStock(
    V3Liquid Type,
    int Count,
    int ReservedCount,
    int AvailableCount);

/// <summary>一次执行在某区域留下的液体预留明细。</summary>
public sealed record V3Reservation(int ExecutionId, int Count);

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
    IReadOnlyList<V3JarSnapshot> Jars,
    IReadOnlyList<V3LiquidStock>? LiquidStocks = null,
    IReadOnlyList<V3Reservation>? Reservations = null,
    IReadOnlyList<V3Liquid>? AcceptedLiquids = null);

public sealed record V3WorkbenchQueueEntry(
    int ExecutionId,
    string Operation,
    string JarShape,
    V3Liquid JarLiquid,
    int? JarExecutionId);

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
    int QueueCount,
    int JarCount = 0,
    IReadOnlyList<V3WorkbenchQueueEntry>? Queue = null,
    int PendingResultCount = 0);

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
    int ActualCost = 0,
    int? ExecutionId = null);

/// <summary>交付产物：一条 Delivered 事实指名"哪一只"进入了指定形态（ADR-0010 D3）。</summary>
public sealed record V3DeliveredJar(V3JarId Id, string Shape, V3Liquid Liquid);

/// <summary>
/// 一条执行过程事件。<see cref="Sequence"/> 在同一执行内单调递增；
/// 描述是给人看的，数值是给断言与投影用的（ADR-0010 D3）。
/// </summary>
/// <summary>执行事件中一只 Jar 的跨区域移动事实。</summary>
public sealed record V3ExecutionJarMove(
    V3JarId Id,
    string Shape,
    V3Liquid Liquid,
    string FromZone,
    string ToZone,
    int SourceIndex,
    int TargetIndex);

/// <summary>执行事件中一只 Jar 的加工前后类型变化事实。</summary>
public sealed record V3ExecutionJarChange(
    V3JarId Id,
    string ShapeBefore,
    V3Liquid LiquidBefore,
    string ShapeAfter,
    V3Liquid LiquidAfter,
    string Zone,
    int SlotIndex);

/// <summary>执行事件中明确参与或被锁定的 Jar 身份及当时类型。</summary>
public sealed record V3ExecutionJar(
    V3JarId Id,
    string Shape,
    V3Liquid Liquid);

/// <summary>一次执行闸门事件中实际转移的散装液及本次请求尚未移动的数量。</summary>
public sealed record V3ExecutionLiquidMove(V3Liquid Type, int Moved, int Remaining);

/// <summary>一次执行闸门事件中 Jar 载荷的请求量、成功移动量与剩余请求量。</summary>
public sealed record V3ExecutionJarTransfer(int Requested, int Moved, int Remaining);
public sealed record V3ExecutionLiquidReservationChange(
    V3Zone Zone, V3Liquid Type, int Reserved, int Consumed, int Released, int Remaining);
public sealed record V3ExecutionJarLockChange(
    V3JarId Id, string Zone, int? PreviousExecutionId, int? ExecutionId);
public sealed record V3ExecutionQueueEntryCancellation(
    int ExecutionId, V3JarId JarId, string Operation);
public sealed record V3ExecutionQueueEntryEnqueue(
    int ExecutionId, V3JarId JarId, string Operation, int Position);
public sealed record V3ExecutionPendingResultDiscard(
    int ExecutionId, V3JarId JarId, string Operation, bool Executed, string? FailureReason, long? ProducedCommitId = null);
public sealed record V3ExecutionQueueResultProduction(
    int ExecutionId,
    V3JarId JarId,
    string Operation,
    bool Executed,
    string? FailureReason,
    string? BeforeType,
    string? AfterType,
    int ReservedLiquidConsumed,
    long? CommitId = null);
public sealed record V3ExecutionQueueResultConsumption(
    int ExecutionId, V3JarId JarId, string Operation, long? CommitId = null);
public sealed record V3ExecutionQueueCancellationChange(
    string Zone,
    int CancelledEntries,
    int DiscardedResults,
    IReadOnlyList<V3ExecutionQueueEntryCancellation>? CancelledItems = null,
    IReadOnlyList<V3ExecutionPendingResultDiscard>? DiscardedResultItems = null);

public sealed record V3ExecutionStepCheck(
    string Phase,
    string Code,
    bool Passed,
    string Expected,
    string Actual,
    string? FailureReason = null);

public sealed record V3ExecutionEvent(
    V3ExecutionHandle Handle,
    int? ExecutionId,
    int Sequence,
    string Kind,
    string Description,
    int Cost,
    int JarCount,
    int LiquidCount,
    int StageIndex,
    string? FromZone = null,
    string? ToZone = null,
    IReadOnlyList<V3DeliveredJar>? DeliveredJars = null,
    IReadOnlyList<V3ExecutionJar>? Jars = null,
    IReadOnlyList<V3ExecutionJarMove>? JarMoves = null,
    IReadOnlyList<V3ExecutionJarChange>? JarChanges = null,
    V3ExecutionLiquidMove? LiquidMove = null,
    V3ExecutionJarTransfer? JarTransfer = null,
    IReadOnlyList<V3ExecutionLiquidReservationChange>? LiquidReservationChanges = null,
    int ActionIndex = 0,
    int ActionCount = 0,
    string? ActionDescription = null,
    string? StepStatus = null,
    bool CanRetry = false,
    IReadOnlyList<V3ExecutionStepCheck>? StepChecks = null,
    IReadOnlyList<V3ExecutionJarLockChange>? JarLockChanges = null,
    IReadOnlyList<V3ExecutionQueueCancellationChange>? QueueCancellationChanges = null,
    V3ExecutionQueueResultConsumption? QueueResultConsumed = null,
    V3ExecutionQueueResultProduction? QueueResultProduced = null,
    V3ExecutionQueueEntryEnqueue? QueueEntryEnqueued = null,
    long? CommitId = null,
    V3WorldId? WorldId = null);

/// <summary>
/// 一次成功提交的公开只读记录。它是向前追加的事实，不提供回滚或恢复；
/// <see cref="Zones"/> 是提交完成瞬间的区域资源快照，不是调用时的当前状态（ADR-0010 D2）。
/// </summary>
public sealed record V3CommitRecord(
    V3WorldId WorldId,
    long CommitId,
    string Transition,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<string> Facts,
    IReadOnlyList<V3ZoneSnapshot>? Zones,
    bool SnapshotCaptureFailed = false,
    IReadOnlyList<V3WorkbenchSnapshot>? Workbenches = null,
    IReadOnlyList<V3MovementRegistration>? MovementRegistrations = null);

/// <summary>提交观察流中的一次移动登记；位次是进入边界通道时的稳定队列下标。</summary>
public sealed record V3MovementRegistration(
    long RegistrationId,
    string Boundary,
    string Origin,
    int? ExecutionId,
    int Position,
    int JarCount,
    V3Liquid LiquidType,
    int LiquidCount);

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
    IReadOnlyList<V3ExecutionSnapshot> Executions,
    IReadOnlyList<V3ShapeDefinition>? ShapeCatalog = null);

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

/// <summary>
/// 公开宿主契约版本；Preview 阶段不承诺跨预发布版本兼容。
/// <see cref="Major"/>/<see cref="Minor"/>/<see cref="Patch"/> 对应 <see cref="Version"/> 的前三段；
/// 预发布序号只体现在 <see cref="Version"/> 的 <c>-preview.N</c> 后缀里。
/// </summary>
public static class V3ApiVersion
{
    public const int Major = 1;
    public const int Minor = 0;
    public const int Patch = 0;
    public const string Version = "1.0.0-preview.25";
}

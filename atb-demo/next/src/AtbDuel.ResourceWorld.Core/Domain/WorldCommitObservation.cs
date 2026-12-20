namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>工作台队列的已发布版本；队列与世界资源版本独立编号。</summary>
internal sealed record QueueVersionInfo(string Name, long Version, WorkbenchId? WorkbenchId = null);

/// <summary>
/// 一次成功 Primitive Transition 提交后的只读观察。它不是事务阶段：
/// 提交已经完成，观察不能回滚、不能改变命令结果，也不能作为历史事件流使用。
/// <see cref="WorldVersion"/> 是快照捕获时已发布的 World 版本，不是全局事件序号，
/// 也不保证能据此推导不同执行之间的业务因果顺序。
/// </summary>
internal sealed record CommitInfo(
    TransitionKind Kind,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<ZoneCommitInfo> ChangedZones,
    bool SnapshotCaptureFailed = false,
    CommitIdentity? Identity = null,
    IReadOnlyList<ICommitFact>? Facts = null,
    CommitObservationDiagnostics? Diagnostics = null,
    CommitContext? Context = null,
    IReadOnlyList<QueueVersionInfo>? ChangedQueues = null,
    IReadOnlyList<ChannelVersionInfo>? ChangedChannels = null);

/// <summary>
/// 有界的观察诊断：计数不受上限影响，最近错误只保留有限条。
/// 它是独立对象，不进入提交上下文，也不能被观察者改写提交结果。
/// </summary>
internal sealed record CommitObservationDiagnostics(
    int ObserverErrorCount,
    int SnapshotErrorCount,
    int SkippedObserverCount,
    IReadOnlyList<string> RecentErrors);

/// <summary>本次提交涉及的区及其提交后的版本。顺序固定为资源、主、从、订单。</summary>
internal sealed record ZoneCommitInfo(
    int ZoneIndex,
    string ZoneName,
    int ZoneVersion,
    WorkbenchId? WorkbenchId = null,
    int SlotGeneration = 0,
    IReadOnlyList<LiquidStockSnapshot>? LiquidStocks = null,
    IReadOnlyList<LiquidReservationDetailSnapshot>? LiquidReservationDetails = null);

internal sealed record LiquidStockSnapshot(LiquidMark Type, int Count, int ReservedCount, int AvailableCount);

internal sealed record LiquidReservationDetailSnapshot(int ExecutionId, LiquidMark Type, int Count);

/// <summary>
/// 提交后的资源世界快照。包含四区的 Jar、液体、预留、工作台槽位与队列，
/// 不包含执行生命周期状态；<see cref="JarResourceSnapshot.ExecutionId"/> 只表示占用。
/// 该类型不提供按事件序号检索历史快照的能力。
/// </summary>
internal sealed record WorldResourceSnapshot(
    int WorldVersion,
    IReadOnlyList<ZoneResourceSnapshot> Zones);

internal sealed record ZoneResourceSnapshot(
    int ZoneIndex,
    string Name,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<LiquidMark> AcceptedLiquids,
    LiquidMark StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    IReadOnlyList<LiquidReservationSnapshot> LiquidReservations,
    IReadOnlyList<JarResourceSnapshot> Jars,
    WorkbenchResourceSnapshot? Workbench,
    int ZoneVersion,
    IReadOnlyList<LiquidStockSnapshot>? LiquidStocks = null,
    IReadOnlyList<LiquidReservationDetailSnapshot>? LiquidReservationDetails = null);

/// <summary>
/// 一只 Jar 的资源状态。<see cref="JarId"/> 是这只 Jar 的稳定身份，
/// 使提交事实可以指名"哪一只"入账、被锁定或被消耗；<see cref="ExecutionId"/> 只表示占用关系。
/// 同一形状/液性的两只 Jar 因此可区分。
/// </summary>
internal sealed record JarResourceSnapshot(
    JarId JarId,
    int ZoneIndex,
    int Position,
    ShapeId Shape,
    LiquidMark Liquid,
    int? ExecutionId);

internal sealed record LiquidReservationSnapshot(
    int ExecutionId,
    int Count);

/// <summary>
/// 工作台资源快照。<see cref="QueueVersion"/> 是快照捕获时点的队列版本，
/// 不是提交时点版本；判断某次提交改了哪个队列应看 <see cref="CommitInfo.ChangedQueues"/>。
/// </summary>
internal sealed record WorkbenchResourceSnapshot(
    WorkbenchId WorkbenchId,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<ShapeId> MainShapes,
    IReadOnlyList<ShapeId> ExtraShapes,
    IReadOnlyList<LiquidMark> AcceptedLiquids,
    LiquidMark StoredLiquidType,
    int StoredLiquidCount,
    IReadOnlyList<WorkbenchQueueEntrySnapshot> Queue,
    int PendingResultCount,
    long QueueVersion = 0);

internal sealed record WorkbenchQueueEntrySnapshot(
    int ExecutionId,
    string Operation,
    ShapeId JarShape,
    LiquidMark JarLiquid,
    int? JarExecutionId);

/// <summary>
/// 内部原型观察者。只有显式需要快照时才要求 Core 复制资源世界；
/// 观察者异常由 World 隔离并记录，不影响已完成的提交。
/// </summary>
internal interface IWorldCommitObserver
{
    bool WantsSnapshot { get; }

    void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot);
}

namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 一次成功 Primitive Transition 提交后的只读观察。它不是事务阶段：
/// 提交已经完成，观察不能回滚、不能改变命令结果，也不能作为历史事件流使用。
/// <see cref="WorldVersion"/> 是快照捕获时已发布的 World 版本，不是全局事件序号，
/// 也不保证能据此推导不同执行之间的业务因果顺序。
/// </summary>
internal sealed record WorldCommitInfo(
    TransitionKind Kind,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<ZoneCommitInfo> ChangedZones,
    bool SnapshotCaptureFailed = false);

/// <summary>本次提交涉及的区及其提交后的版本。顺序固定为资源、主、从、订单。</summary>
internal sealed record ZoneCommitInfo(
    int ZoneIndex,
    string ZoneName,
    int ZoneVersion);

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
    int ZoneVersion);

/// <summary>
/// 一只 Jar 的资源状态。当前 Jar 没有稳定业务身份，因此本记录不提供 JarId，
/// 只提供所在区、槽位与占用编号；同一形状/液性的 Jar 在快照中不可区分。
/// </summary>
internal sealed record JarResourceSnapshot(
    int ZoneIndex,
    int Position,
    ShapeId Shape,
    LiquidMark Liquid,
    int? ExecutionId);

internal sealed record LiquidReservationSnapshot(
    int ExecutionId,
    int Count);

internal sealed record WorkbenchResourceSnapshot(
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<ShapeId> MainShapes,
    IReadOnlyList<ShapeId> ExtraShapes,
    IReadOnlyList<LiquidMark> AcceptedLiquids,
    LiquidMark StoredLiquidType,
    int StoredLiquidCount,
    IReadOnlyList<WorkbenchQueueEntrySnapshot> Queue,
    int PendingResultCount);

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

    void OnCommitted(WorldCommitInfo commit, WorldResourceSnapshot? snapshot);
}

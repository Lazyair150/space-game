using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>执行事务的状态。</summary>
internal enum ExecutionState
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

/// <summary>执行事务产生的可观察事件。</summary>
internal enum ExecutionEventKind
{
    Locked,
    GateOpened,
    OperationApplied,
    Delivered,
    Aborted,
    Failed,
    OperationWaiting,
    ActionSkipped,
    Faulted,
}

/// <summary>一次计划动作的结构化检查结果；描述字段只供展示，Code 才是稳定机器标识。</summary>
internal sealed record ExecutionStepCheck(
    string Phase,
    string Code,
    bool Passed,
    string Expected,
    string Actual,
    string? FailureReason = null);

/// <summary>一只 jar 在一次放闸中的位置变化；源/目的是放闸前后的列表下标。</summary>
internal sealed record JarMove(Jar Jar, JarType Type, int SourceIndex, int TargetIndex);

/// <summary>一只 jar 在工作台被改写；槽位不变。</summary>
internal sealed record JarChange(Jar Jar, string Zone, int SlotIndex, JarType Before, JarType After);

/// <summary>散装液在一次放闸中的变化。</summary>
internal sealed record LiquidMove(LiquidMark Type, int Moved, int Remaining);

/// <summary>一次路径事件中 Jar 载荷的请求、成功移动与剩余数量。</summary>
internal sealed record JarTransferSummary(int Requested, int Moved, int Remaining);
internal sealed record LiquidReservationChange(Zone Zone, LiquidMark Type, int Reserved, int Consumed, int Released, int Remaining);
/// <summary>一只 Jar 的执行锁状态变化；ExecutionId 为空表示当前未被执行锁定。</summary>
internal sealed record JarLockChange(Jar Jar, string Zone, int? PreviousExecutionId, int? ExecutionId);
/// <summary>一次终态清理中取消的工作台队列项与丢弃的待消费结果。</summary>
internal sealed record QueueEntryCancellation(int ExecutionId, JarId JarId, WorkbenchOperation Operation);
internal sealed record QueueEntryEnqueue(int ExecutionId, JarId JarId, WorkbenchOperation Operation, int Position);
internal sealed record PendingWorkbenchResultDiscard(
    int ExecutionId, JarId JarId, WorkbenchOperation Operation, bool Executed, string? FailureReason, long? ProducedCommitId = null);
internal sealed record QueueResultProduction(
    int ExecutionId, JarId JarId, WorkbenchOperation Operation,
    bool Executed, string? FailureReason, JarType? Before, JarType? After, int ReservedLiquidConsumed, long? CommitId = null);
internal sealed record QueueResultConsumption(int ExecutionId, JarId JarId, WorkbenchOperation Operation, long? CommitId = null);
internal sealed record QueueCancellationChange(
    string Zone,
    int CancelledEntries,
    int DiscardedResults,
    IReadOnlyList<QueueEntryCancellation>? CancelledItems = null,
    IReadOnlyList<PendingWorkbenchResultDiscard>? DiscardedResultItems = null);

/// <summary>一条执行事件；描述是给人看的，数值是给断言用的。</summary>
internal sealed record ExecutionEvent(
    ExecutionEventKind Kind,
    string Description,
    int JarCount,
    int LiquidCount,
    string? FromZone = null,
    string? ToZone = null,
    IReadOnlyList<Jar>? Jars = null,
    IReadOnlyList<JarMove>? JarMoves = null,
    IReadOnlyList<JarChange>? JarChanges = null,
    LiquidMove? Liquid = null,
    int Cost = 1,
    int Sequence = 0,
    int SchemaVersion = 0,
    int? ExecutionId = null,
    int StageIndex = 0,
    JarTransferSummary? JarTransfer = null,
    IReadOnlyList<LiquidReservationChange>? LiquidReservationChanges = null,
    int ActionIndex = 0,
    int ActionCount = 0,
    string? ActionDescription = null,
    string? StepStatus = null,
    bool CanRetry = false,
    IReadOnlyList<ExecutionStepCheck>? StepChecks = null,
    IReadOnlyList<JarLockChange>? JarLockChanges = null,
    IReadOnlyList<QueueCancellationChange>? QueueCancellationChanges = null,
    QueueResultConsumption? QueueResultConsumed = null,
    QueueResultProduction? QueueResultProduced = null,
    QueueEntryEnqueue? QueueEntryEnqueued = null,
    long? CommitId = null);

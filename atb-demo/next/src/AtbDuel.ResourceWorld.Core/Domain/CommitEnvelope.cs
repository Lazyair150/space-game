namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>提交内部阶段的诊断标签，只用于故障记录，不参与提交身份。</summary>
internal enum CommitPhase
{
    None,
    Preflight,
    ResourceMutation,
    Identity,
    Validate,
    Apply,
    Publish,
    Notify,
}

/// <summary>
/// 一次提交携带的业务事实。事实是不可变值；同一事实类型只能由单一应用者产生，
/// 事实之间不互相推导（例如 ExecutionDelivered 不会自动产生 AttemptSucceeded）。
/// </summary>
internal interface ICommitFact
{
    /// <summary>稳定的事实种类名，用于观察与断言。</summary>
    string Kind { get; }
}

/// <summary>执行资源已被锁定（Lock 提交产生）。</summary>
internal sealed record ExecutionBoundFact(int ExecutionId, int JarCount) : ICommitFact
{
    public string Kind => "ExecutionBound";
}

/// <summary>交付批次已进入订单区（Deliver 提交产生）。</summary>
internal sealed record ExecutionDeliveredFact(int ExecutionId, int JarCount) : ICommitFact
{
    public string Kind => "ExecutionDelivered";
}

/// <summary>
/// 一次尝试以成功收尾（Deliver 提交产生）。Phase 1 还没有订单生命周期域，
/// 该事实由交付路径显式登记；订单域接入后改由订单参与者产生。
/// </summary>
internal sealed record AttemptSucceededFact(int ExecutionId) : ICommitFact
{
    public string Kind => "AttemptSucceeded";
}

/// <summary>工作台操作已入队（QueueEnqueue 提交产生）。</summary>
internal sealed record QueueEnqueuedFact(
    int ExecutionId, int Position, JarId JarId, WorkbenchOperation Operation) : ICommitFact
{
    public string Kind => "QueueEnqueued";
}

/// <summary>
/// 工作台一次 Fill / Drain / Reshape 已实际应用；只描述成功发生的操作，不表示计划或请求。
/// </summary>
internal sealed record WorkbenchOperationAppliedFact(
    int ExecutionId,
    WorkbenchId WorkbenchId,
    JarId JarId,
    WorkbenchOperation Operation,
    JarType Before,
    JarType After,
    int ReservedLiquidConsumed) : ICommitFact
{
    public string Kind => "WorkbenchOperationApplied";
}

/// <summary>资源转移宏事件在一个世界中实际提交了其脚本（ADR-0029）。</summary>
internal sealed record ResourceTransferAppliedFact(
    int MovedJars,
    int ChangedJars,
    int LiquidDelta) : ICommitFact
{
    public string Kind => "ResourceTransferApplied";
}

/// <summary>工作台队列已经产生可供 Execution 读取的结果；成功与拒绝均记录。</summary>
internal sealed record QueueResultProducedFact(
    int ExecutionId,
    JarId JarId,
    WorkbenchOperation Operation,
    bool Executed,
    string? FailureReason,
    JarType? Before,
    JarType? After,
    int ReservedLiquidConsumed) : ICommitFact
{
    public string Kind => "QueueResultProduced";
}

/// <summary>执行已取走工作台队首结果（QueueResultConsume 提交产生）。</summary>
internal sealed record QueueResultConsumedFact(int ExecutionId, JarId JarId, WorkbenchOperation Operation) : ICommitFact
{
    public string Kind => "QueueResultConsumed";
}

/// <summary>执行取消时清掉了队列项/结果（ExecutionAbort 提交产生）。</summary>
internal sealed record QueueCancellation(
    string Queue,
    int Count,
    int PendingResultsRemoved = 0,
    IReadOnlyList<WorkbenchQueueEntryIdentity>? CancelledEntries = null,
    IReadOnlyList<WorkbenchPendingResultIdentity>? DiscardedResults = null);

internal sealed record QueueCancelledFact(int ExecutionId, IReadOnlyList<QueueCancellation> Queues) : ICommitFact
{
    public string Kind => "QueueCancelled";

    public int CancelledJarCount => Queues.Sum(queue => queue.Count);
    public int DiscardedPendingResultCount => Queues.Sum(queue => queue.PendingResultsRemoved);
}

/// <summary>订单需求已被交付批次满足（Deliver 提交产生）。Phase 1 同上。</summary>
internal sealed record OrderFulfilledFact(int ExecutionId) : ICommitFact
{
    public string Kind => "OrderFulfilled";
}

/// <summary>工作台已装配进槽位（AttachWorkbench 提交产生）。</summary>
internal sealed record WorkbenchAttachedFact(
    WorkbenchId WorkbenchId,
    string SlotName,
    int Generation,
    int JarCapacity,
    int LiquidCapacity) : ICommitFact
{
    public string Kind => "WorkbenchAttached";
}

/// <summary>工作台已从槽位卸载（DetachWorkbench 提交产生）。</summary>
internal sealed record WorkbenchDetachedFact(
    WorkbenchId WorkbenchId,
    string SlotName,
    int Generation) : ICommitFact
{
    public string Kind => "WorkbenchDetached";
}

// ---- 缺口 A 补齐：此前不登记业务意图的 9 种转移所承诺的事实 ----
// 这些事实与既有事实同构：不可变值、种类名稳定、只描述"已经发生了什么"，
// 不携带 Zone / Jar 的可变引用，因此观察者与参与者无法借此改写世界。

/// <summary>世界已完成装配并封存（Seal 提交产生）。</summary>
internal sealed record WorldSealedFact : ICommitFact
{
    public string Kind => "WorldSealed";
}

/// <summary>一只 Jar 已进入某个区（JarAdd / BootstrapJarAdd 提交产生）。</summary>
internal sealed record JarAddedFact(string ZoneName, JarId JarId, bool Bootstrap) : ICommitFact
{
    public string Kind => "JarAdded";
}

/// <summary>一只 Jar 已离开某个区（JarRemove 提交产生）。</summary>
internal sealed record JarRemovedFact(string ZoneName, JarId JarId) : ICommitFact
{
    public string Kind => "JarRemoved";
}

/// <summary>散装液已进入某个区（LiquidAdd / BootstrapLiquidAdd 提交产生）。</summary>
internal sealed record LiquidAddedFact(string ZoneName, LiquidMark Type, int Count, bool Bootstrap) : ICommitFact
{
    public string Kind => "LiquidAdded";
}

/// <summary>散装液已离开某个区（LiquidRemove 提交产生）。</summary>
internal sealed record LiquidRemovedFact(string ZoneName, LiquidMark Type, int Count) : ICommitFact
{
    public string Kind => "LiquidRemoved";
}

/// <summary>一只 Jar 已完成一次跨区转移（JarTransfer 提交产生）。</summary>
internal sealed record JarTransferredFact(string SourceZone, string TargetZone, JarId JarId) : ICommitFact
{
    public string Kind => "JarTransferred";
}

/// <summary>散装液已完成一次跨区转移（LiquidTransfer 提交产生）。</summary>
internal sealed record LiquidTransferredFact(
    string SourceZone,
    string TargetZone,
    LiquidMark Type,
    int Count) : ICommitFact
{
    public string Kind => "LiquidTransferred";
}

// ---- 区域间移动通道（ADR-0016 H2）----

/// <summary>移动通道的已发布版本；通道与世界资源版本独立编号。</summary>
internal sealed record ChannelVersionInfo(string Name, long Version);

/// <summary>一次区域间移动登记已进入边界通道（MovementRegistered 提交产生）。</summary>
internal sealed record MovementRegisteredFact(
    long RegistrationId,
    MovementBoundary Boundary,
    MovementOrigin Origin,
    int? ExecutionId,
    int Position,
    int JarCount,
    LiquidMark LiquidType,
    int LiquidCount) : ICommitFact
{
    public string Kind => "MovementRegistered";
}

/// <summary>
/// 一次登记已被世界处理（任何处理提交都会产生）。
/// 登记项**总是被消耗**：即使一个个体都移不动，事件仍然发生并如实记录 Requested / Moved。
/// </summary>
internal sealed record MovementProcessedFact(
    long RegistrationId,
    MovementBoundary Boundary,
    MovementOrigin Origin,
    int? ExecutionId,
    int RequestedJarCount,
    int MovedJarCount,
    int LiquidRequested,
    int LiquidMoved,
    bool Partial,
    string? StopReason) : ICommitFact
{
    public string Kind => "MovementProcessed";
}

/// <summary>一次已处理的移动登记结果已被取回（MovementResultConsume 提交产生）。</summary>
internal sealed record MovementResultConsumedFact(
    long RegistrationId,
    MovementBoundary Boundary,
    int? ExecutionId) : ICommitFact
{
    public string Kind => "MovementResultConsumed";
}

/// <summary>
/// 一次订单放闸登记被世界处理后的结果事实（ADR-0016 H3）。
/// <para>
/// 放闸不再是一次内联转移：执行登记 → 世界按登记顺序处理 → 执行取回结果。
/// 因此本事实由**通道处理提交**产生，与 <see cref="MovementProcessedFact"/> 同批落下。
/// Partial 不再只由目标 Jar 容量触发：任何个体前置条件不成立都会让该个体不移动，
/// 液体整批前置条件不成立则整批不移动，事件仍然发生并如实记录。
/// </para>
/// </summary>
internal sealed record GateOpenedFact(
    int ExecutionId,
    int GateIndex,
    int AcceptedJarCount,
    int RequestedJarCount,
    bool Partial,
    string StopReason) : ICommitFact
{
    public string Kind => "GateOpened";
}

/// <summary>故障点：转移种类、提交阶段与稳定站点名；用于把故障关联到具体阶段。</summary>
internal readonly record struct FaultSite(
    TransitionKind Kind,
    CommitPhase Phase,
    string Site);

/// <summary>
/// 提交身份切片：观察者/参与者只读可见的提交上下文。
/// Phase 1 只包含身份与阶段；当前意图、展开结果、前序事实在引入参与者后补充。
/// </summary>
internal sealed record CommitContext(
    WorldIncarnationId IncarnationId,
    CommitId? CommitId,
    TransitionKind Kind,
    int? ExecutionId,
    CommitPhase Phase,
    IReadOnlyList<ZoneCommitInfo>? ChangedZones = null,
    IReadOnlyList<QueueVersionInfo>? ChangedQueues = null,
    IReadOnlyList<ChannelVersionInfo>? ChangedChannels = null);

/// <summary>
/// 一次成功提交的信封。事实只在 Apply 阶段登记，提交后为只读；
/// 它不保存旧值、不提供回滚，也不包含 World 内部实现字段。
/// </summary>
internal sealed class CommitEnvelope
{
    private readonly List<ICommitFact> _facts;
    private readonly IReadOnlyList<ICommitFact> _factView;

    private CommitEnvelope(
        CommitIdentity identity,
        TransitionKind kind,
        int? executionId,
        IReadOnlyList<ZoneCommitInfo> changedZones,
        IReadOnlyList<QueueVersionInfo> changedQueues,
        IReadOnlyList<ChannelVersionInfo> changedChannels)
    {
        Identity = identity;
        Kind = kind;
        ExecutionId = executionId;
        ChangedZones = changedZones;
        ChangedQueues = changedQueues;
        ChangedChannels = changedChannels;
        _facts = [];
        _factView = _facts.AsReadOnly();
    }

    public CommitIdentity Identity { get; }

    public TransitionKind Kind { get; }

    public int? ExecutionId { get; }

    public IReadOnlyList<ICommitFact> Facts => _factView;

    public IReadOnlyList<ZoneCommitInfo> ChangedZones { get; }

    /// <summary>本次提交中变化的工作台队列及其已发布版本。</summary>
    public IReadOnlyList<QueueVersionInfo> ChangedQueues { get; }

    /// <summary>本次提交中变化的区域间移动通道及其已发布版本。</summary>
    public IReadOnlyList<ChannelVersionInfo> ChangedChannels { get; }

    public static CommitEnvelope Create(
        CommitIdentity identity,
        TransitionKind kind,
        int? executionId,
        IReadOnlyList<ICommitFact> facts,
        IReadOnlyList<ZoneCommitInfo> changedZones,
        IReadOnlyList<QueueVersionInfo> changedQueues,
        IReadOnlyList<ChannelVersionInfo>? changedChannels = null)
    {
        var envelope = new CommitEnvelope(
            identity,
            kind,
            executionId,
            changedZones,
            changedQueues,
            changedChannels ?? Array.Empty<ChannelVersionInfo>());
        envelope.AppendFacts(facts);
        return envelope;
    }

    private void AppendFacts(IReadOnlyList<ICommitFact> facts)
    {
        foreach (var fact in facts)
        {
            _facts.Add(fact);
        }
    }
}

/// <summary>
/// 一次故障提交的记录。它回答：哪个 World 实例、哪个提交编号、在哪一阶段以什么异常失败，
/// 以及故障发生时意图/Primitive/事实/参与者的进度；不承诺重放，也不等同于恢复方案。
/// </summary>
internal sealed record CommitFaultRecord(
    WorldIncarnationId IncarnationId,
    CommitId? CommitId,
    TransitionKind Kind,
    int? ExecutionId,
    CommitPhase Phase,
    FaultSite FaultSite,
    string Message,
    IReadOnlyList<string> ChangedZones,
    IReadOnlyList<string>? FactKinds = null,
    IReadOnlyList<string>? AppliedParticipants = null,
    int IntentCount = 0,
    int PlannedPrimitives = 0,
    int AppliedPrimitives = 0,
    int FactDraftCount = 0)
{
    /// <summary>故障世界需要单独恢复流程；不承诺自动回滚。</summary>
    public bool RequiresRecovery => true;
}

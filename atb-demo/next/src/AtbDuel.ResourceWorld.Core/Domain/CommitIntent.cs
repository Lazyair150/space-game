namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 一次提交请求的业务意图。每种会产出领域事实的转移都必须登记意图，
/// 使 <c>World.RunTransition</c> 的事实契约校验覆盖到它。
/// </summary>
internal enum BusinessIntentKind
{
    ExecutionLock,
    GateTransfer,
    Deliver,
    ExecutionAbort,
    QueueEnqueue,
    QueueExecute,
    QueueResultConsume,
    WorkbenchOperation,
    AttachWorkbench,
    DetachWorkbench,

    // ---- 缺口 A 补齐：此前不登记业务意图、因而不受事实契约校验覆盖的 9 种转移 ----
    // 补齐后，每一种会产出领域事实的转移都必须声明它承诺的事实种类；
    // 承诺与实际事实不符时 World 进入 CommitFaulted，而不是静默发布成功提交。
    Seal,
    BootstrapJarAdd,
    BootstrapLiquidAdd,
    JarAdd,
    JarRemove,
    LiquidAdd,
    LiquidRemove,
    JarTransfer,
    LiquidTransfer,

    // ---- 区域间移动通道（ADR-0016 H2）----
    MovementRegistered,
    MovementProcessed,
    MovementResultConsume,

    /// <summary>资源转移宏事件的单世界脚本（ADR-0029）。</summary>
    ResourceTransfer,
}

/// <summary>
/// 展开后的原语操作种类。Apply 只消费已冻结的 <see cref="PrimitiveOp"/>，
/// 不重新选择 Jar、不重新计算 Prefix、不重新决定预留数量。
/// </summary>
internal enum PrimitiveOpKind
{
    AssignExecutionId,
    ExecutionStamp,
    LiquidReserve,
    JarTransfer,
    ReservedLiquidTransfer,

    /// <summary>宿主来源的散装液跨区转移；不涉及任何执行专属预留。</summary>
    LiquidTransfer,
    JarDeliver,

    /// <summary>工作台对一只 Jar 的一次 Fill / Drain / Reshape（缺口 B 补齐）。</summary>
    WorkbenchOperation,
}

/// <summary>放闸前缀的停止原因。第一版只允许目标 Jar 容量触发截断。</summary>
internal enum StopReason
{
    None,
    TargetJarCapacityReached,

    /// <summary>至少一个个体因目标区容量之外的前置条件不成立而未移动（ADR-0016 A3）。</summary>
    IndividualPreconditionFailed,

    /// <summary>散装液整批因前置条件不成立而未移动；液体保持整批语义，不逐份拆分。</summary>
    LiquidPreconditionFailed,
}

/// <summary>展开器声明读取过的约束种类，用于诊断与 Apply 前断言。</summary>
internal enum DependencyKind
{
    ZoneVersion,
    ZoneJarCount,
    ZoneLiquidCount,
    JarLocation,
    JarOwner,
}

/// <summary>一条展开器读取过的约束；Key 是区内稳定名称，Expected 是读取时的期望值。</summary>
internal readonly record struct ReadDependency(
    DependencyKind Kind,
    string Key,
    long Expected);

/// <summary>域提供的业务意图；不携带执行对象，只携带领域载荷与预期事实。</summary>
internal sealed record BusinessIntent(
    BusinessIntentKind Kind,
    string Description,
    IReadOnlyList<string> ExpectedFactKinds);

/// <summary>展开阶段产生的业务事实候选；候选不是事实，不能当作已成立事实使用。</summary>
internal sealed record FactCandidate(string Kind, object? Payload);

/// <summary>
/// Validate 阶段产生的最终事实草稿；只有 Apply 成功后才会成为 Envelope 中的事实。
/// <paramref name="Kind"/> 必须等于 <c>Fact.Kind</c>——它是事实种类，不是类型名。
/// 用 <c>nameof(SomeFact)</c> 会得到带 "Fact" 后缀的类型名，与 <see cref="ICommitFact.Kind"/> 对不上，
/// 使按 Kind 分组的诊断口径不可比。
/// </summary>
internal sealed record FactDraft(string Kind, ICommitFact Fact)
{
    public FactDraft(ICommitFact fact) : this(fact.Kind, fact)
    {
    }
}

/// <summary>Apply 阶段执行的最小操作；参数全部已确定。</summary>
internal abstract record PrimitiveOp(PrimitiveOpKind Kind);

internal sealed record JarTransferOp(Zone Source, Zone Target, Jar Jar, int? ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.JarTransfer);

internal sealed record ReservedLiquidTransferOp(Zone Source, Zone Target, LiquidMark Type, int ExecutionId, int Count)
    : PrimitiveOp(PrimitiveOpKind.ReservedLiquidTransfer);

/// <summary>宿主来源的散装液整批跨区转移；只动公共可用量，不消费任何执行的预留。</summary>
internal sealed record LiquidTransferOp(Zone Source, Zone Target, LiquidMark Type, int Count)
    : PrimitiveOp(PrimitiveOpKind.LiquidTransfer);

internal sealed record ExecutionStampOp(Jar Jar, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.ExecutionStamp);

internal sealed record LiquidReserveOp(Zone Zone, LiquidMark Type, int Count, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.LiquidReserve);

internal sealed record AssignExecutionIdOp(int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.AssignExecutionId);

internal sealed record JarDeliverOp(Zone Zone, IReadOnlyList<Jar> Jars, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.JarDeliver);

/// <summary>
/// 工作台对一只 Jar 的一次原子操作。Apply 只消费已冻结的队列项身份与预留消费量，
/// 不重新复核操作是否可用——复核属于 <see cref="Zone.CheckWorkbenchOperation"/>。
/// </summary>
internal sealed record WorkbenchOperationOp(Zone Zone, WorkbenchQueueEntry Entry, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.WorkbenchOperation);

/// <summary>一次业务意图展开后的冻结结果。</summary>
internal sealed record ExpansionResult
{
    public ExpansionResult(
        IReadOnlyList<PrimitiveOp> Ops,
        IReadOnlyList<FactCandidate> Candidates,
        bool Partial,
        StopReason StopReason,
        IReadOnlyList<ReadDependency> ReadDependencies)
    {
        ArgumentNullException.ThrowIfNull(Ops);
        ArgumentNullException.ThrowIfNull(Candidates);
        ArgumentNullException.ThrowIfNull(ReadDependencies);

        this.Ops = Array.AsReadOnly(Ops.ToArray());
        this.Candidates = Array.AsReadOnly(Candidates.ToArray());
        this.Partial = Partial;
        this.StopReason = StopReason;
        this.ReadDependencies = Array.AsReadOnly(ReadDependencies.ToArray());
    }

    public IReadOnlyList<PrimitiveOp> Ops { get; }

    public IReadOnlyList<FactCandidate> Candidates { get; }

    public bool Partial { get; }

    public StopReason StopReason { get; }

    public IReadOnlyList<ReadDependency> ReadDependencies { get; }

    public static ExpansionResult Empty { get; } = new(
        Array.Empty<PrimitiveOp>(),
        Array.Empty<FactCandidate>(),
        false,
        StopReason.None,
        Array.Empty<ReadDependency>());
}

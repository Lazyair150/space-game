namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 一次提交请求的业务意图。Phase 1 只允许三个执行入口产生意图：
/// 锁定、放闸、交付。意图在冻结前登记，冻结后不可追加。
/// </summary>
internal enum BusinessIntentKind
{
    ExecutionLock,
    GateTransfer,
    Deliver,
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
    JarDeliver,
}

/// <summary>放闸前缀的停止原因。第一版只允许目标 Jar 容量触发截断。</summary>
internal enum StopReason
{
    None,
    TargetJarCapacityReached,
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

/// <summary>Validate 阶段产生的最终事实草稿；只有 Apply 成功后才会成为 Envelope 中的事实。</summary>
internal sealed record FactDraft(string Kind, ICommitFact Fact);

/// <summary>Apply 阶段执行的最小操作；参数全部已确定。</summary>
internal abstract record PrimitiveOp(PrimitiveOpKind Kind);

internal sealed record JarTransferOp(Zone Source, Zone Target, Jar Jar, int? ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.JarTransfer);

internal sealed record ReservedLiquidTransferOp(Zone Source, Zone Target, LiquidMark Type, int ExecutionId, int Count)
    : PrimitiveOp(PrimitiveOpKind.ReservedLiquidTransfer);

internal sealed record ExecutionStampOp(Jar Jar, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.ExecutionStamp);

internal sealed record LiquidReserveOp(Zone Zone, LiquidMark Type, int Count, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.LiquidReserve);

internal sealed record AssignExecutionIdOp(int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.AssignExecutionId);

internal sealed record JarDeliverOp(Zone Zone, IReadOnlyList<Jar> Jars, int ExecutionId)
    : PrimitiveOp(PrimitiveOpKind.JarDeliver);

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

/// <summary>展开结果：要么冻结的展开，要么零写入的预检拒绝。</summary>
internal sealed record ExpansionOutcome(ExpansionResult? Result, WorldCommandResult? Rejection)
{
    public static ExpansionOutcome Accepted(ExpansionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new ExpansionOutcome(result, null);
    }

    public static ExpansionOutcome Rejected(WorldCommandResult rejection)
    {
        if (rejection.Accepted) throw new ArgumentException("展开拒绝必须是拒绝结果。", nameof(rejection));
        return new ExpansionOutcome(null, rejection);
    }
}

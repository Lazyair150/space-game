using System.Collections.ObjectModel;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 世界的一条**有向**区边界。每条边界有一条 FIFO 移动通道（ADR-0016 A2）。
/// <para>
/// 前四条是订单路线使用的边界；其余八条是宿主命令今天已经能做的跨区移动。
/// 世界必须声明它能做的**所有**事情（D4：宿主跨区命令全部走通道，不留后门），
/// 因此通道集合覆盖全部 12 条有向边界，而不是只覆盖订单路线。
/// 不同边界互不争用；同一条边界上严格按登记顺序处理。
/// </para>
/// </summary>
internal enum MovementBoundary
{
    // ---- 订单路线边界 ----
    ResourceToMain = 0,
    MainToSecondary = 1,
    MainToOrder = 2,
    SecondaryToOrder = 3,

    // ---- 宿主命令可用的其余有向边界 ----
    ResourceToSecondary = 4,
    ResourceToOrder = 5,
    MainToResource = 6,
    SecondaryToResource = 7,
    SecondaryToMain = 8,
    OrderToResource = 9,
    OrderToMain = 10,
    OrderToSecondary = 11,
}

/// <summary>登记项的来源：订单放闸，还是宿主跨区命令。</summary>
internal enum MovementOrigin
{
    /// <summary>订单执行的一次放闸登记。</summary>
    ExecutionGate,

    /// <summary>宿主的一次跨区转移命令。</summary>
    HostCommand,
}

/// <summary>
/// 一次区域间移动登记。宏观上它是一个事件；微观上它是载荷内逐个体、
/// 按稳定顺序的移动序列，每个个体移动独立判定前置条件（ADR-0016 A3）。
/// </summary>
/// <param name="RegistrationId">世界内单调递增的稳定登记号；通道内位次由它决定。</param>
/// <param name="Boundary">占用的区边界能力位。</param>
/// <param name="Origin">谁登记的。</param>
/// <param name="ExecutionId">订单放闸的执行编号；宿主命令为 null。</param>
/// <param name="GateIndex">放闸在计划路线中的序号；宿主命令为 null。</param>
/// <param name="LogicalActionId">稳定逻辑动作 id，用于提交身份与重放诊断。</param>
/// <param name="Jars">Jar 载荷；处理时按稳定顺序逐只判定，不按登记顺序。</param>
/// <param name="LiquidType">散装液载荷的液性。</param>
/// <param name="LiquidCount">散装液载荷份数；整批语义，不逐份拆分决策。</param>
/// <param name="BoundaryJarCapacity">该边界声明的 Jar 容量上界。</param>
/// <param name="BoundaryLiquidCapacity">该边界声明的散装液容量上界。</param>
/// <param name="BoundaryAcceptedLiquids">该边界声明的目标区可接受液性集。</param>
internal sealed record MovementRegistration(
    long RegistrationId,
    MovementBoundary Boundary,
    MovementOrigin Origin,
    int? ExecutionId,
    int? GateIndex,
    string LogicalActionId,
    IReadOnlyList<Jar> Jars,
    LiquidMark LiquidType,
    int LiquidCount,
    int BoundaryJarCapacity,
    int BoundaryLiquidCapacity,
    IReadOnlySet<LiquidMark> BoundaryAcceptedLiquids);

/// <summary>
/// 个体移动结果的稳定机器判据。调用方只能匹配这些常量，不得匹配 <see cref="MovementIndividualOutcome.Reason"/> 的文字。
/// </summary>
internal static class MovementOutcomeCodes
{
    /// <summary>该个体已移动。</summary>
    public const string Moved = "Moved";

    /// <summary>源区是未装配工作台的空槽位，不能移出。</summary>
    public const string SourceSlotClosed = "SourceSlotClosed";

    /// <summary>目标区是未装配工作台的空槽位，不能接收。</summary>
    public const string TargetSlotClosed = "TargetSlotClosed";

    /// <summary>源区不含该 jar（可能已被其它登记移走，或从未在源区）。</summary>
    public const string SourceMissing = "SourceMissing";

    /// <summary>该 jar 被另一执行占用，登记方不是属主。</summary>
    public const string NotOwned = "NotOwned";

    /// <summary>登记时声明的边界 jar 容量已用尽。</summary>
    public const string DeclaredJarCapacityReached = "DeclaredJarCapacityReached";

    /// <summary>目标区当前放不下该 jar（容量或重复）。</summary>
    public const string TargetCannotAcceptJar = "TargetCannotAcceptJar";

    /// <summary>散装液载荷的液性为空。</summary>
    public const string LiquidTypeInvalid = "LiquidTypeInvalid";

    /// <summary>登记时声明的边界可接受液性集不含该液性。</summary>
    public const string DeclaredLiquidNotAccepted = "DeclaredLiquidNotAccepted";

    /// <summary>登记时声明的边界散装液容量放不下整批。</summary>
    public const string DeclaredLiquidCapacityReached = "DeclaredLiquidCapacityReached";

    /// <summary>源区该液性的存量不足整批。</summary>
    public const string SourceLiquidShort = "SourceLiquidShort";

    /// <summary>源区该液性的可用量（自有预留 + 公共可用）不足整批。</summary>
    public const string SourceLiquidUnavailable = "SourceLiquidUnavailable";

    /// <summary>目标区当前不接受该液性或放不下整批。</summary>
    public const string TargetCannotAcceptLiquid = "TargetCannotAcceptLiquid";

    /// <summary>散装液整批已移动。</summary>
    public const string LiquidMoved = "LiquidMoved";
}

/// <summary>
/// 一次移动登记命令的结果：命令结果、登记项本身、通道内位次与提交编号。
/// 登记被拒绝时不产生登记项，位次为 -1，提交编号为 null。
/// </summary>
internal sealed record MovementRegistrationOutcome(
    WorldCommandResult Result,
    MovementRegistration? Registration,
    int Position,
    long? CommitId)
{
    public bool Accepted => Result.Accepted;
}

/// <summary>一只 Jar 在一次登记处理中的位置变化；下标是移动前后的区内槽位序。</summary>
internal sealed record MovementJarMove(Jar Jar, JarType Type, int SourceIndex, int TargetIndex);

/// <summary>
/// 登记项内一个个体移动的前置条件判定结果。
/// 前置条件不满足 → 该个体不移动、记录原因；登记项仍然被消耗（ADR-0016 D5 / Q1）。
/// </summary>
/// <param name="Code">稳定机器判据；调用方不得匹配 <paramref name="Reason"/> 的文字。</param>
/// <param name="Moved">该个体是否真的移动了。</param>
/// <param name="Reason">给人看的原因。</param>
/// <param name="JarId">该个体对应的 Jar 身份；液体项为 null。</param>
internal sealed record MovementIndividualOutcome(
    string Code,
    bool Moved,
    string? Reason,
    JarId? JarId = null);

/// <summary>
/// 一次登记处理前后的散装液库存与执行专属预留证据。
/// <para>
/// 守恒只能在**处理那一次提交内**判定：登记与处理之间、処理与取回之间，世界还可能发生
/// 别的转移（其它执行、宿主命令），用登记时的快照在取回时复核会误报。
/// 因此证据由处理提交自己记录，执行据此给出后置条件检查。
/// </para>
/// </summary>
internal sealed record MovementLiquidEvidence(
    LiquidMark Type,
    int SourceBefore,
    int SourceAfter,
    int TargetBefore,
    int TargetAfter,
    int SourceReservedBefore,
    int SourceReservedAfter,
    int TargetReservedBefore,
    int TargetReservedAfter);

/// <summary>一次登记被世界处理后的结果；执行据此推进游标，宿主据此观察实际移动。</summary>
internal sealed record MovementResult(
    long RegistrationId,
    MovementBoundary Boundary,
    MovementOrigin Origin,
    int? ExecutionId,
    int? GateIndex,
    int RequestedJarCount,
    int MovedJarCount,
    int LiquidRequested,
    int LiquidMoved,
    int SourceReservedConsumed,
    bool Partial,
    string? StopReason,
    IReadOnlyList<MovementJarMove> Moves,
    IReadOnlyList<MovementIndividualOutcome> Outcomes,
    long? CommitId,
    bool CommitFaulted = false,
    string? FaultReason = null,
    MovementLiquidEvidence? LiquidEvidence = null)
{
    /// <summary>一个个体都没移动；登记项仍然被消耗。</summary>
    public bool NothingMoved => MovedJarCount == 0 && LiquidMoved == 0;
}

/// <summary>
/// 一条区边界的 FIFO 移动通道。它与"每工作台一条 FIFO"同构：
/// 登记进入队尾，世界按登记顺序处理队首，处理结果缓存在通道里等待取回。
/// <para>
/// 通道**不阻塞**：登记项被处理后即消耗，无论移动了多少个体；
/// 未移动的个体不自动重新申请（ADR-0016 Q1 / Q3）。
/// </para>
/// </summary>
internal sealed class MovementChannel
{
    private readonly List<MovementRegistration> _pending = [];
    private readonly ReadOnlyCollection<MovementRegistration> _pendingView;
    private readonly Dictionary<long, MovementResult> _results = [];
    private long _version;

    public MovementChannel(MovementBoundary boundary)
    {
        Boundary = boundary;
        _pendingView = _pending.AsReadOnly();
    }

    public MovementBoundary Boundary { get; }

    /// <summary>通道自身的版本：登记、消耗、结果入缓存、取消都会递增。</summary>
    internal long Version => _version;

    /// <summary>通道变化通知（由所属 World 接线，用于把通道变化纳入提交观察）。</summary>
    internal Action? Changed { get; set; }

    /// <summary>尚未处理的登记项数量。</summary>
    public int Count => _pending.Count;

    /// <summary>尚未处理的登记项（按登记顺序）。</summary>
    public IReadOnlyList<MovementRegistration> Pending => _pendingView;

    /// <summary>队首登记项；没有待处理项时为 null。</summary>
    public MovementRegistration? Head => _pending.Count == 0 ? null : _pending[0];

    /// <summary>已处理但尚未被取回的结果数量。</summary>
    public int ResultCount => _results.Count;

    internal int Enqueue(MovementRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (registration.Boundary != Boundary)
        {
            throw new InvalidOperationException(
                $"登记项属于边界 {registration.Boundary}，不能进入边界 {Boundary} 的通道。");
        }

        _pending.Add(registration);
        Bump();
        return _pending.Count - 1;
    }

    /// <summary>取走队首登记项；调用方必须已经完成对它的处理。</summary>
    internal MovementRegistration Dequeue()
    {
        if (_pending.Count == 0)
        {
            throw new InvalidOperationException($"边界 {Boundary} 的通道没有待处理登记项。");
        }

        var head = _pending[0];
        _pending.RemoveAt(0);
        Bump();
        return head;
    }

    internal void StoreResult(MovementResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _results[result.RegistrationId] = result;
        Bump();
    }

    internal bool TryPeekResult(long registrationId, out MovementResult? result) =>
        _results.TryGetValue(registrationId, out result);

    internal bool TryTakeResult(long registrationId, out MovementResult? result)
    {
        if (_results.Remove(registrationId, out result))
        {
            Bump();
            return true;
        }

        result = null;
        return false;
    }

    internal bool HasPendingForExecution(int executionId) =>
        _pending.Any(registration => registration.ExecutionId == executionId);

    internal int PendingCountForExecution(int executionId) =>
        _pending.Count(registration => registration.ExecutionId == executionId);

    internal int PendingResultCountForExecution(int executionId) =>
        _results.Values.Count(result => result.ExecutionId == executionId);

    /// <summary>
    /// 取消某个执行在通道里的全部登记项与未取回结果；返回实际移除的条数。
    /// 中止/失败必须走这里，否则会留下永远不会被处理的孤儿登记项。
    /// </summary>
    internal int CancelForExecution(int executionId)
    {
        var removed = _pending.RemoveAll(registration => registration.ExecutionId == executionId);
        foreach (var key in _results
                     .Where(pair => pair.Value.ExecutionId == executionId)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            if (_results.Remove(key))
            {
                removed++;
            }
        }

        if (removed > 0)
        {
            Bump();
        }

        return removed;
    }

    private void Bump()
    {
        _version++;
        Changed?.Invoke();
    }
}

using System.Collections.ObjectModel;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 一次世界级逻辑动作的内部上下文。它不是事务管理器：不保存旧值、不回滚，
/// 只记录本次动作修改了哪些区，并保证提交后每个区恰好发布一次变化。
/// </summary>
internal enum TransitionKind
{
    Seal,
    BootstrapJarAdd,
    BootstrapLiquidAdd,
    JarAdd,
    JarRemove,
    LiquidAdd,
    LiquidRemove,
    JarTransfer,
    LiquidTransfer,
    WorkbenchOperation,
    ExecutionLock,
    ExecutionAbort,
    ExecutionDeliver,
    GateOpened,
    QueueExecute,
    QueueEnqueue,
    QueueResultConsume,
    AttachWorkbench,
    DetachWorkbench,

    /// <summary>一次区域间移动登记进入边界通道（ADR-0016 H2）。</summary>
    MovementRegistered,

    /// <summary>世界处理一条边界通道的队首登记项（ADR-0016 H2）。</summary>
    MovementProcessed,

    /// <summary>一次已处理的移动登记结果被取回（ADR-0016 H2）。</summary>
    MovementResultConsume,

    /// <summary>资源转移宏事件作用在一个世界上的那部分（ADR-0029）。</summary>
    ResourceTransfer,
}

/// <summary>
/// 提交上下文：Zone/Workbench 在作用域内只写状态并登记 changed，
/// 由 World 在提交后按固定区序统一发布。拒绝的作用域不允许留下变更。
/// </summary>
internal sealed class WorldTransitionScope
{
    private readonly HashSet<Zone> _changedSet = new(ReferenceEqualityComparer.Instance);
    private readonly List<Zone> _changed = [];
    private readonly ReadOnlyCollection<Zone> _changedView;
    private readonly List<ICommitFact> _facts = [];
    private readonly ReadOnlyCollection<ICommitFact> _factsView;
    private readonly List<WorkbenchOperationQueue> _queueChanges = [];
    private readonly ReadOnlyCollection<WorkbenchOperationQueue> _queueChangesView;
    private readonly List<MovementChannel> _channelChanges = [];
    private readonly ReadOnlyCollection<MovementChannel> _channelChangesView;

    private int? _executionId;
    private bool _executionIdAssigned;

    public WorldTransitionScope(TransitionKind kind, int? executionId, long candidateCommitId, IntentLedger ledger)
    {
        if (candidateCommitId <= 0) throw new ArgumentOutOfRangeException(nameof(candidateCommitId));
        Kind = kind;
        CandidateCommitId = candidateCommitId;
        _executionId = executionId;
        Ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _changedView = _changed.AsReadOnly();
        _factsView = _facts.AsReadOnly();
        _queueChangesView = _queueChanges.AsReadOnly();
        _channelChangesView = _channelChanges.AsReadOnly();
    }

    public TransitionKind Kind { get; }

    /// <summary>本次转移预留的提交身份；普通无副作用拒绝不会消耗它，故障/成功提交使用同一候选编号。</summary>
    public long CandidateCommitId { get; }

    /// <summary>本次转移的意图账本；业务意图、展开结果与事实草稿都登记在这里。</summary>
    public IntentLedger Ledger { get; }

    public int? ExecutionId => _executionId;

    /// <summary>本次转移是否新分配了执行编号；构造时传入的既有编号不算。</summary>
    public bool HasAssignedExecutionId => _executionIdAssigned;

    public bool IsCommitted { get; private set; }

    public IReadOnlyCollection<Zone> ChangedZones => _changedView;

    /// <summary>本次转移中发生变化的工作台队列（去重，保持首次登记顺序）。</summary>
    public IReadOnlyList<WorkbenchOperationQueue> QueueChanges => _queueChangesView;

    /// <summary>本次转移中发生变化的区域间移动通道（去重，保持首次登记顺序）。</summary>
    public IReadOnlyList<MovementChannel> ChannelChanges => _channelChangesView;

    /// <summary>本次转移是否修改过任何世界状态（区、队列或移动通道）。</summary>
    public bool HasAnyChange =>
        _changed.Count > 0 || _queueChanges.Count > 0 || _channelChanges.Count > 0;

    /// <summary>登记一条移动通道变更；提交后不能再登记。</summary>
    public void MarkChannelChanged(MovementChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (IsCommitted)
        {
            throw new InvalidOperationException("转移提交后不能再登记通道变更。");
        }

        if (!_channelChanges.Contains(channel))
        {
            _channelChanges.Add(channel);
        }
    }

    /// <summary>本次提交登记的业务事实；只在提交提交前登记，提交后只读。</summary>
    public IReadOnlyList<ICommitFact> Facts => _factsView;

    /// <summary>登记一条业务事实；提交后不能再登记。</summary>
    public void MarkQueueChanged(WorkbenchOperationQueue queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        if (IsCommitted)
        {
            throw new InvalidOperationException("转移提交后不能再登记队列变更。");
        }

        if (!_queueChanges.Contains(queue))
        {
            _queueChanges.Add(queue);
        }
    }

    public void AddFact(ICommitFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        if (IsCommitted) throw new InvalidOperationException("转移提交后不能再登记业务事实。");
        _facts.Add(fact);
    }

    /// <summary>在提交前登记本次转移分配到的执行编号；编号只能登记一次。</summary>
    public void AssignExecutionId(int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (IsCommitted) throw new InvalidOperationException("转移提交后不能再登记执行编号。");
        if (_executionId is not null) throw new InvalidOperationException("本次转移已经登记过执行编号。");
        _executionId = executionId;
        _executionIdAssigned = true;
    }

    public void MarkChanged(Zone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (IsCommitted)
        {
            throw new InvalidOperationException("转移提交后不能再登记变更。");
        }

        if (_changedSet.Add(zone))
        {
            _changed.Add(zone);
        }
    }

    public void Commit() => IsCommitted = true;
}

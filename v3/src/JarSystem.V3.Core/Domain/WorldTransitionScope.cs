namespace JarSystem.V3.Core.Domain;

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
    ReservedLiquidTransfer,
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
}

/// <summary>
/// 提交上下文：Zone/Workbench 在作用域内只写状态并登记 changed，
/// 由 World 在提交后按固定区序统一发布。拒绝的作用域不允许留下变更。
/// </summary>
internal sealed class WorldTransitionScope
{
    private readonly HashSet<Zone> _changed = new(ReferenceEqualityComparer.Instance);
    private readonly List<ICommitFact> _facts = [];
    private readonly List<WorkbenchOperationQueue> _queueChanges = [];

    private int? _executionId;
    private bool _executionIdAssigned;

    public WorldTransitionScope(TransitionKind kind, int? executionId, IntentLedger ledger)
    {
        Kind = kind;
        _executionId = executionId;
        Ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
    }

    public TransitionKind Kind { get; }

    /// <summary>本次转移的意图账本；业务意图、展开结果与事实草稿都登记在这里。</summary>
    public IntentLedger Ledger { get; }

    public int? ExecutionId => _executionId;

    /// <summary>本次转移是否新分配了执行编号；构造时传入的既有编号不算。</summary>
    public bool HasAssignedExecutionId => _executionIdAssigned;

    public bool IsCommitted { get; private set; }

    public IReadOnlyCollection<Zone> ChangedZones => _changed;

    /// <summary>本次转移中发生变化的工作台队列（去重，保持首次登记顺序）。</summary>
    public IReadOnlyList<WorkbenchOperationQueue> QueueChanges => _queueChanges;

    /// <summary>本次提交登记的业务事实；只在提交提交前登记，提交后只读。</summary>
    public IReadOnlyList<ICommitFact> Facts => _facts;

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

        _changed.Add(zone);
    }

    public void Commit() => IsCommitted = true;
}

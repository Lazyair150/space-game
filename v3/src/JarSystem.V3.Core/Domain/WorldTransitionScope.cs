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
}

/// <summary>
/// 提交上下文：Zone/Workbench 在作用域内只写状态并登记 changed，
/// 由 World 在提交后按固定区序统一发布。拒绝的作用域不允许留下变更。
/// </summary>
internal sealed class WorldTransitionScope
{
    private readonly HashSet<Zone> _changed = new(ReferenceEqualityComparer.Instance);

    private int? _executionId;
    private bool _executionIdAssigned;

    public WorldTransitionScope(TransitionKind kind, int? executionId)
    {
        Kind = kind;
        _executionId = executionId;
    }

    public TransitionKind Kind { get; }

    public int? ExecutionId => _executionId;

    /// <summary>本次转移是否新分配了执行编号；构造时传入的既有编号不算。</summary>
    public bool HasAssignedExecutionId => _executionIdAssigned;

    public bool IsCommitted { get; private set; }

    public IReadOnlyCollection<Zone> ChangedZones => _changed;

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

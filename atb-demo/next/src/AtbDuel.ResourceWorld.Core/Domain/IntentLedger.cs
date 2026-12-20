using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 意图账本的生命周期。只有 Describing→Frozen→Checked→Applying→Applied 是合法推进；
/// Rejected 与 Faulted 是终态。非法跃迁一律抛异常，不允许被当作普通拒绝吞掉。
/// </summary>
internal enum LedgerPhase
{
    Describing,
    Frozen,
    Checked,
    Applying,
    Applied,
    Rejected,
    Faulted,
}

/// <summary>
/// 一次转移内的意图账本：记录业务意图、冻结的展开结果、事实草稿与读取依赖。
/// 它不是事务管理器：不保存旧值、不回滚、不撤销已登记的阴影变更。
/// </summary>
internal sealed class IntentLedger
{
    private readonly List<BusinessIntent> _intents = [];
    private readonly List<ExpansionResult> _expansions = [];
    private readonly List<FactDraft> _factDrafts = [];
    private readonly HashSet<ReadDependency> _readDependencies = [];
    private readonly ReadOnlyCollection<BusinessIntent> _intentsView;
    private readonly ReadOnlyCollection<ExpansionResult> _expansionsView;
    private readonly ReadOnlyCollection<FactDraft> _factDraftsView;

    public IntentLedger(
        WorldIncarnationId incarnationId,
        TransitionKind kind,
        string logicalActionId)
    {
        if (string.IsNullOrWhiteSpace(logicalActionId))
        {
            throw new ArgumentException("逻辑动作 id 不能为空。", nameof(logicalActionId));
        }

        IncarnationId = incarnationId;
        Kind = kind;
        LogicalActionId = logicalActionId;
        _intentsView = _intents.AsReadOnly();
        _expansionsView = _expansions.AsReadOnly();
        _factDraftsView = _factDrafts.AsReadOnly();
    }

    public WorldIncarnationId IncarnationId { get; }

    public TransitionKind Kind { get; }

    public string LogicalActionId { get; }

    public LedgerPhase Phase { get; private set; } = LedgerPhase.Describing;

    public IReadOnlyList<BusinessIntent> Intents => _intentsView;

    public IReadOnlyList<ExpansionResult> Expansions => _expansionsView;

    public IReadOnlyList<FactDraft> FactDrafts => _factDraftsView;

    public IReadOnlySet<ReadDependency> ReadDependencies => _readDependencies.ToFrozenSet();

    /// <summary>Lock 在展开阶段经 Peek 得到的候选执行编号；不推进计数器。</summary>
    public int? PlannedExecutionId { get; private set; }

    public WorldCommandResult? Rejection { get; private set; }

    public long? FaultRecordId { get; private set; }

    /// <summary>计划执行的 Primitive 总数（所有展开结果之和）。</summary>
    public int PlannedPrimitives => _expansions.Sum(expansion => expansion.Ops.Count);

    /// <summary>已成功执行的 Primitive 数；故障记录据此给出 Apply 进度。</summary>
    public int AppliedPrimitives { get; private set; }

    /// <summary>登记业务意图；冻结之后追加属于契约违反。</summary>
    public void Register(BusinessIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        RequirePhase(LedgerPhase.Describing, "账本已冻结，不能再登记业务意图。");
        ArgumentNullException.ThrowIfNull(intent.ExpectedFactKinds);
        var expectedFactKinds = intent.ExpectedFactKinds.ToArray();
        if (expectedFactKinds.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("业务意图的预期事实种类不能包含空值。", nameof(intent));
        }

        // BusinessIntent is a record, but its nested IReadOnlyList may still be a
        // mutable List/array supplied by the caller. Freeze the declaration at
        // registration so the commit contract cannot change after it is recorded.
        _intents.Add(intent with
        {
            ExpectedFactKinds = Array.AsReadOnly(expectedFactKinds),
        });
    }

    public void Freeze() => Advance(LedgerPhase.Describing, LedgerPhase.Frozen);

    /// <summary>登记 Peek 得到的候选执行编号；只读检查，不推进 World 计数器。</summary>
    public void SetPlannedExecutionId(int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        RequirePhase(LedgerPhase.Frozen, "执行编号只能在 Checked 之前登记。");
        if (PlannedExecutionId is not null)
        {
            throw new InvalidOperationException("本次转移已经登记过候选执行编号。");
        }

        PlannedExecutionId = executionId;
    }

    /// <summary>登记展开结果；展开只能发生在冻结之后、Checked 之前。</summary>
    public void AddExpansion(ExpansionResult expansion)
    {
        ArgumentNullException.ThrowIfNull(expansion);
        RequirePhase(LedgerPhase.Frozen, "展开结果只能在 Checked 之前登记。");
        _expansions.Add(expansion);
        foreach (var dependency in expansion.ReadDependencies)
        {
            _readDependencies.Add(dependency);
        }
    }

    public void MarkChecked() => Advance(LedgerPhase.Frozen, LedgerPhase.Checked);

    public void MarkApplying() => Advance(LedgerPhase.Checked, LedgerPhase.Applying);

    /// <summary>登记一个已成功执行的 Primitive；进度只能在 Apply 阶段推进。</summary>
    public void MarkPrimitiveApplied()
    {
        RequirePhase(LedgerPhase.Applying, "Primitive 进度只能在 Apply 阶段推进。");
        AppliedPrimitives++;
    }

    /// <summary>登记事实草稿；只有 Apply 阶段才允许。</summary>
    public void AddFactDraft(FactDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        RequirePhase(LedgerPhase.Applying, "事实草稿只能在 Apply 阶段登记。");
        _factDrafts.Add(draft);
    }

    public void MarkApplied() => Advance(LedgerPhase.Applying, LedgerPhase.Applied);

    /// <summary>以 PreflightRejected 结束本次转移：零写入、无 CommitId、不可继续 Apply。</summary>
    public void Reject(WorldCommandResult rejection)
    {
        if (Phase is LedgerPhase.Applying or LedgerPhase.Applied or LedgerPhase.Rejected or LedgerPhase.Faulted)
        {
            throw new InvalidOperationException($"账本处于 {Phase} 阶段，不能再作为预检拒绝结束。");
        }

        if (rejection.Accepted) throw new ArgumentException("预检拒绝必须是拒绝结果。", nameof(rejection));
        Rejection = rejection;
        Phase = LedgerPhase.Rejected;
    }

    /// <summary>进入故障终态；已终态的账本不能再被改写。</summary>
    public bool TryFault(long faultRecordId)
    {
        if (faultRecordId <= 0) throw new ArgumentOutOfRangeException(nameof(faultRecordId));
        if (Phase is LedgerPhase.Applied or LedgerPhase.Rejected or LedgerPhase.Faulted)
        {
            return false;
        }

        FaultRecordId = faultRecordId;
        Phase = LedgerPhase.Faulted;
        return true;
    }

    private void Advance(LedgerPhase from, LedgerPhase to)
    {
        if (Phase != from)
        {
            throw new InvalidOperationException($"账本状态不能从 {Phase} 迁移到 {to}。");
        }

        Phase = to;
    }

    private void RequirePhase(LedgerPhase expected, string message)
    {
        if (Phase != expected)
        {
            throw new InvalidOperationException(message);
        }
    }
}

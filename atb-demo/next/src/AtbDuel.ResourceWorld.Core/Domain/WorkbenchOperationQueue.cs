using System.Collections.ObjectModel;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>工作台原子操作队列的一项；属于一个执行实例，目标是该实例锁定的一只 jar。</summary>
internal sealed record WorkbenchQueueEntry(int ExecutionId, WorkbenchOperation Operation, Jar Jar)
{
    public override string ToString() => $"e#{ExecutionId} {Operation} {Jar.Type}";
}

/// <summary>队首执行结果：没有队首、执行成功、或复核失败（失败不改变队列）。</summary>
internal sealed record WorkbenchHeadResult(
    bool HasHead,
    bool Executed,
    WorkbenchQueueEntry? Entry,
    string? FailureReason,
    JarType? Before,
    JarType? After,
    int ReservedLiquidConsumed = 0,
    long? ProducedCommitId = null)
{
    public static WorkbenchHeadResult Empty() => new(false, false, null, null, null, null);

    public static WorkbenchHeadResult Rejected(WorkbenchQueueEntry entry, string reason) =>
        new(true, false, entry, reason, null, null);

    public static WorkbenchHeadResult Applied(
        WorkbenchQueueEntry entry,
        JarType before,
        JarType after,
        int reservedLiquidConsumed = 0) =>
        new(true, true, entry, null, before, after, reservedLiquidConsumed);
}

/// <summary>
/// 队首 Check 的只读结果：是否接受，以及 Apply 阶段应消费的执行自有预留数。
/// 它不携带任何世界变更，也不驻留在队列里。
/// </summary>
internal readonly record struct WorkbenchOperationCheck(
    bool Accepted,
    string? Reason,
    int ReservedLiquidConsumed)
{
    public static WorkbenchOperationCheck Rejected(string reason) =>
        new(false, reason, 0);

    public static WorkbenchOperationCheck Ok(int reservedLiquidConsumed) =>
        new(true, null, reservedLiquidConsumed);
}

/// <summary>队列项的不可变身份；不把可变 Jar 对象引用存入提交事实。</summary>
internal sealed record WorkbenchQueueEntryIdentity(
    int ExecutionId, JarId JarId, WorkbenchOperation Operation);

/// <summary>待消费结果的不可变身份与结果状态。</summary>
internal sealed record WorkbenchPendingResultIdentity(
    int ExecutionId, JarId JarId, WorkbenchOperation Operation, bool Executed, string? FailureReason, long? ProducedCommitId = null);

/// <summary>一次终态取消实际移除的队列项与待消费结果快照。</summary>
internal sealed record WorkbenchQueueCancellation(
    IReadOnlyList<WorkbenchQueueEntry> CancelledEntries,
    IReadOnlyList<WorkbenchHeadResult> DiscardedResults,
    IReadOnlyList<WorkbenchQueueEntryIdentity> CancelledEntryIdentities,
    IReadOnlyList<WorkbenchPendingResultIdentity> DiscardedResultIdentities);

/// <summary>
/// 一个工作台的原子操作队列。严格 FIFO；入队不占用工作台；只有队首被
/// <see cref="TryExecuteHead"/> 复核并执行；失败只报告，由所属执行实例进入
/// 失败路线并调用 <see cref="CancelExecution"/> 取消它的全部未执行项。
/// </summary>
internal sealed class WorkbenchOperationQueue
{
    private readonly Workbench _workbench;
    private readonly List<WorkbenchQueueEntry> _entries = [];
    private readonly ReadOnlyCollection<WorkbenchQueueEntry> _entriesView;
    private readonly Dictionary<(int ExecutionId, Jar Jar), WorkbenchHeadResult> _results = new();
    private long _version;

    /// <summary>队列自身的版本：每次队列状态变化（入队、产出结果、取走结果、取消）递增，独立于 World.Version。</summary>
    internal long Version => _version;

    /// <summary>队列变化通知（由所属 World 接线，用于把队列变化纳入提交观察）。</summary>
    internal Action? Changed { get; set; }

    private void Bump()
    {
        _version++;
        Changed?.Invoke();
    }

    public WorkbenchOperationQueue(Workbench workbench)
    {
        ArgumentNullException.ThrowIfNull(workbench);
        _workbench = workbench;
        _entriesView = _entries.AsReadOnly();
    }

    public IReadOnlyList<WorkbenchQueueEntry> Entries => _entriesView;

    public int Count => _entries.Count;

    public WorkbenchQueueEntry? Head => _entries.Count == 0 ? null : _entries[0];

    internal bool HasPendingResultForExecution(int executionId) =>
        _results.Keys.Any(key => key.ExecutionId == executionId);

    internal int PendingResultCountForExecution(int executionId) =>
        _results.Keys.Count(key => key.ExecutionId == executionId);

    internal bool HasPendingResults => _results.Count > 0;

    public int PendingResultCount => _results.Count;

    /// <summary>追加到队尾；入队本身不占用工作台、不改变 jar/液体。</summary>
    internal int Enqueue(int executionId, WorkbenchOperation operation, Jar jar)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        ArgumentNullException.ThrowIfNull(jar);

        _entries.Add(new WorkbenchQueueEntry(executionId, operation, jar));
        Bump();
        return _entries.Count - 1;
    }

    /// <summary>复核并执行队首；失败时队首保留，由执行实例决定取消范围。</summary>
    internal WorkbenchHeadResult TryExecuteHead(WorldTransitionScope? scope = null)
    {
        if (_entries.Count == 0)
        {
            return WorkbenchHeadResult.Empty();
        }

        var entry = _entries[0];
        WorkbenchHeadResult applied;

        if (_workbench.OwnerZone is { } ownerZone)
        {
            // 正式世界中的工作台必须经所属 Zone 提交：Check 只读复核，
            // Apply 消费冻结结果，Jar、总量与执行自己的 Reserved 在同一转移中完成。
            var check = ownerZone.CheckWorkbenchOperation(entry);
            if (!check.Accepted)
            {
                var rejected = WorkbenchHeadResult.Rejected(entry, check.Reason ?? "工作台操作不可执行。");
                rejected = rejected with { ProducedCommitId = scope?.CandidateCommitId };
                _results[(entry.ExecutionId, entry.Jar)] = rejected;
                scope?.AddFact(new QueueResultProducedFact(
                    entry.ExecutionId, entry.Jar.Id, entry.Operation, false,
                    rejected.FailureReason, null, null, 0));
                Bump();
                return rejected;
            }

            applied = ownerZone.ApplyCheckedWorkbenchOperation(entry, check.ReservedLiquidConsumed, scope);
        }
        else
        {
            // 独立 Workbench 单元测试/构造场景没有 World 预留账本。
            if (entry.Jar.ExecutionId != entry.ExecutionId)
            {
                var rejected = WorkbenchHeadResult.Rejected(
                    entry,
                    $"jar {entry.Jar.Type} 不属执行 #{entry.ExecutionId}（可能已释放）。");
                rejected = rejected with { ProducedCommitId = scope?.CandidateCommitId };
                _results[(entry.ExecutionId, entry.Jar)] = rejected;
                scope?.AddFact(new QueueResultProducedFact(
                    entry.ExecutionId, entry.Jar.Id, entry.Operation, false,
                    rejected.FailureReason, null, null, 0));
                Bump();
                return rejected;
            }

            if (!_workbench.Contains(entry.Jar))
            {
                var rejected = WorkbenchHeadResult.Rejected(entry, $"jar {entry.Jar.Type} 不在工作台。");
                rejected = rejected with { ProducedCommitId = scope?.CandidateCommitId };
                _results[(entry.ExecutionId, entry.Jar)] = rejected;
                scope?.AddFact(new QueueResultProducedFact(
                    entry.ExecutionId, entry.Jar.Id, entry.Operation, false,
                    rejected.FailureReason, null, null, 0));
                Bump();
                return rejected;
            }

            if (!_workbench.EnabledOps(entry.Jar).Contains(entry.Operation))
            {
                var rejected = WorkbenchHeadResult.Rejected(
                    entry,
                    $"操作 {entry.Operation} 对 {entry.Jar.Type} 不可用。");
                rejected = rejected with { ProducedCommitId = scope?.CandidateCommitId };
                _results[(entry.ExecutionId, entry.Jar)] = rejected;
                scope?.AddFact(new QueueResultProducedFact(
                    entry.ExecutionId, entry.Jar.Id, entry.Operation, false,
                    rejected.FailureReason, null, null, 0));
                Bump();
                return rejected;
            }

            var before = entry.Jar.Type;
            if (!_workbench.TryApply(entry.Jar, entry.Operation, out var error))
            {
                var rejected = WorkbenchHeadResult.Rejected(entry, error ?? "工作台操作失败。");
                rejected = rejected with { ProducedCommitId = scope?.CandidateCommitId };
                _results[(entry.ExecutionId, entry.Jar)] = rejected;
                scope?.AddFact(new QueueResultProducedFact(
                    entry.ExecutionId, entry.Jar.Id, entry.Operation, false,
                    rejected.FailureReason, before, entry.Jar.Type, 0));
                Bump();
                return rejected;
            }

            applied = WorkbenchHeadResult.Applied(entry, before, entry.Jar.Type);
        }

        applied = applied with { ProducedCommitId = scope?.CandidateCommitId };
        _entries.RemoveAt(0);
        _results[(entry.ExecutionId, entry.Jar)] = applied;
        scope?.AddFact(new QueueResultProducedFact(
            entry.ExecutionId, entry.Jar.Id, entry.Operation, true,
            null, applied.Before, applied.After, applied.ReservedLiquidConsumed));
        Bump();
        return applied;
    }

    /// <summary>
    /// 取走某个执行实例队首操作的结果；执行实例在自己的 Step 里读取，
    /// 成功则提交事件，失败则进入失败路线。取走即删除。
    /// </summary>
    internal bool TryPeekResult(int executionId, Jar jar, out WorkbenchHeadResult? result)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return _results.TryGetValue((executionId, jar), out result);
    }

    /// <summary>
    /// 取走某个执行实例队首操作的结果；执行实例在自己的 Step 里读取，
    /// 成功则提交事件，失败则进入失败路线。取走即删除。
    /// </summary>
    /// <remarks>
    /// 取走**未被执行**的结果时，同时移除对应的队列项：结果已被消费，
    /// 该条目不会再有任何人认领，而 <see cref="TryExecuteHead"/> 只操作队首，
    /// 残留条目会永久阻塞整个队列。队首保留的语义到此为止——执行取走结果
    /// 就是它对"取消范围"的决定。
    /// </remarks>
    internal bool TryTakeResult(int executionId, Jar jar, out WorkbenchHeadResult? result)
    {
        ArgumentNullException.ThrowIfNull(jar);

        if (_results.TryGetValue((executionId, jar), out result))
        {
            _results.Remove((executionId, jar));
            if (result is { Executed: false })
            {
                _entries.RemoveAll(entry =>
                    entry.ExecutionId == executionId && ReferenceEquals(entry.Jar, jar));
            }

            Bump();
            return true;
        }

        result = null;
        return false;
    }

    /// <summary>
    /// 取消该执行的全部未执行项并丢弃其待消费结果；返回实际移除的逐项快照。
    /// 其他执行的队列项保持相对顺序。
    /// </summary>
    internal WorkbenchQueueCancellation CancelExecutionDetailed(int executionId)
    {
        var cancelledEntries = _entries.Where(entry => entry.ExecutionId == executionId).ToArray();
        _entries.RemoveAll(entry => entry.ExecutionId == executionId);

        var resultKeys = _results.Keys.Where(key => key.ExecutionId == executionId).ToArray();
        var discardedResults = new List<WorkbenchHeadResult>(resultKeys.Length);
        foreach (var key in resultKeys)
        {
            if (_results.Remove(key, out var result))
            {
                discardedResults.Add(result);
            }
        }

        if (cancelledEntries.Length > 0 || discardedResults.Count > 0)
        {
            Bump();
        }

        var cancelledIdentities = cancelledEntries.Select(entry =>
            new WorkbenchQueueEntryIdentity(entry.ExecutionId, entry.Jar.Id, entry.Operation)).ToArray();
        var discardedIdentities = discardedResults
            .Where(result => result.Entry is not null)
            .Select(result => new WorkbenchPendingResultIdentity(
                result.Entry!.ExecutionId,
                result.Entry.Jar.Id,
                result.Entry.Operation,
                result.Executed,
                result.FailureReason,
                result.ProducedCommitId))
            .ToArray();

        return new WorkbenchQueueCancellation(
            Array.AsReadOnly(cancelledEntries),
            Array.AsReadOnly(discardedResults.ToArray()),
            Array.AsReadOnly(cancelledIdentities),
            Array.AsReadOnly(discardedIdentities));
    }

    /// <summary>兼容仅需要队列项列表的内部调用；完整观察应使用 CancelExecutionDetailed。</summary>
    internal IReadOnlyList<WorkbenchQueueEntry> CancelExecution(int executionId) =>
        CancelExecutionDetailed(executionId).CancelledEntries;


}

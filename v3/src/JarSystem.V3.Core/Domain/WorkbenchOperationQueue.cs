using System.Collections.ObjectModel;

namespace JarSystem.V3.Core.Domain;

/// <summary>工作台原子操作队列的一项；属于一个执行实例，目标是该实例锁定的一只 jar。</summary>
public sealed record WorkbenchQueueEntry(int ExecutionId, WorkbenchOperation Operation, Jar Jar)
{
    public override string ToString() => $"e#{ExecutionId} {Operation} {Jar.Type}";
}

/// <summary>队首执行结果：没有队首、执行成功、或复核失败（失败不改变队列）。</summary>
public sealed record WorkbenchHeadResult(
    bool HasHead,
    bool Executed,
    WorkbenchQueueEntry? Entry,
    string? FailureReason,
    JarType? Before,
    JarType? After,
    int ReservedLiquidConsumed = 0)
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
/// 一个工作台的原子操作队列。严格 FIFO；入队不占用工作台；只有队首被
/// <see cref="TryExecuteHead"/> 复核并执行；失败只报告，由所属执行实例进入
/// 失败路线并调用 <see cref="CancelExecution"/> 取消它的全部未执行项。
/// </summary>
public sealed class WorkbenchOperationQueue
{
    private readonly Workbench _workbench;
    private readonly List<WorkbenchQueueEntry> _entries = [];
    private readonly ReadOnlyCollection<WorkbenchQueueEntry> _entriesView;
    private readonly Dictionary<(int ExecutionId, Jar Jar), WorkbenchHeadResult> _results = new();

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

    internal bool HasPendingResults => _results.Count > 0;

    internal int PendingResultCount => _results.Count;

    /// <summary>追加到队尾；入队本身不占用工作台、不改变 jar/液体。</summary>
    internal int Enqueue(int executionId, WorkbenchOperation operation, Jar jar)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        ArgumentNullException.ThrowIfNull(jar);

        _entries.Add(new WorkbenchQueueEntry(executionId, operation, jar));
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

        if (entry.Jar.ExecutionId != entry.ExecutionId)
        {
            var rejected = WorkbenchHeadResult.Rejected(
                entry,
                $"jar {entry.Jar.Type} 不属执行 #{entry.ExecutionId}（可能已释放）。");
            _results[(entry.ExecutionId, entry.Jar)] = rejected;
            return rejected;
        }

        if (!_workbench.Contains(entry.Jar))
        {
            var rejected = WorkbenchHeadResult.Rejected(entry, $"jar {entry.Jar.Type} 不在工作台。");
            _results[(entry.ExecutionId, entry.Jar)] = rejected;
            return rejected;
        }

        if (!_workbench.EnabledOps(entry.Jar).Contains(entry.Operation))
        {
            var rejected = WorkbenchHeadResult.Rejected(
                entry,
                $"操作 {entry.Operation} 对 {entry.Jar.Type} 不可用。");
            _results[(entry.ExecutionId, entry.Jar)] = rejected;
            return rejected;
        }

        WorkbenchHeadResult applied;
        if (_workbench.OwnerZone is { } ownerZone)
        {
            // 正式世界中的工作台必须经所属 Zone 提交：Jar、Total 与执行自己的
            // Reserved 在同一个 Primitive Transition 中完成。
            applied = ownerZone.TryApplyWorkbenchOperation(entry, scope);
            if (!applied.Executed)
            {
                _results[(entry.ExecutionId, entry.Jar)] = applied;
                return applied;
            }
        }
        else
        {
            // 独立 Workbench 单元测试/构造场景没有 World 预留账本。
            var before = entry.Jar.Type;
            if (!_workbench.TryApply(entry.Jar, entry.Operation, out var error))
            {
                var rejected = WorkbenchHeadResult.Rejected(entry, error ?? "工作台操作失败。");
                _results[(entry.ExecutionId, entry.Jar)] = rejected;
                return rejected;
            }

            applied = WorkbenchHeadResult.Applied(entry, before, entry.Jar.Type);
        }

        _entries.RemoveAt(0);
        _results[(entry.ExecutionId, entry.Jar)] = applied;
        return applied;
    }

    /// <summary>
    /// 取走某个执行实例队首操作的结果；执行实例在自己的 Step 里读取，
    /// 成功则提交事件，失败则进入失败路线。取走即删除。
    /// </summary>
    internal bool TryTakeResult(int executionId, Jar jar, out WorkbenchHeadResult? result)
    {
        ArgumentNullException.ThrowIfNull(jar);

        if (_results.TryGetValue((executionId, jar), out result))
        {
            _results.Remove((executionId, jar));
            return true;
        }

        result = null;
        return false;
    }

    /// <summary>取消该执行的全部未执行项；保持其余项的相对顺序，位置自然压缩。</summary>
    internal IReadOnlyList<WorkbenchQueueEntry> CancelExecution(int executionId)
    {
        var canceled = _entries.Where(entry => entry.ExecutionId == executionId).ToList();
        _entries.RemoveAll(entry => entry.ExecutionId == executionId);

        foreach (var key in _results.Keys.Where(key => key.ExecutionId == executionId).ToList())
        {
            _results.Remove(key);
        }

        return canceled;
    }

    internal IReadOnlyList<WorkbenchQueueEntry> CancelAll()
    {
        var all = _entries.ToList();
        _entries.Clear();
        _results.Clear();
        return all;
    }
}

using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

internal sealed record ExecutionTerminalCleanupResult(
    IReadOnlyList<QueueCancellationChange> QueueChanges);

/// <summary>
/// 执行终态清理：取消本执行在所有已装配工作台队列中的未完成项/待消费结果，
/// 并通过同一个 World Transition 释放本执行的 Jar 锁和液体预留。
/// 不回滚此前已提交的物理变化，也不决定终态种类。
/// </summary>
internal static class ExecutionTerminalCleanup
{
    public static ExecutionTerminalCleanupResult Apply(
        World world,
        ExecutionResourceBindings resources,
        int? executionId,
        WorldTransitionScope scope)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(scope);

        var changes = new List<QueueCancellationChange>();
        if (executionId is { } id)
        {
            foreach (var workbench in world.InstalledWorkbenches)
            {
                var cancellation = workbench.OperationQueue.CancelExecutionDetailed(id);
                if (cancellation.CancelledEntries.Count == 0 &&
                    cancellation.DiscardedResults.Count == 0)
                {
                    continue;
                }

                var zoneName = world.TryGetWorkbenchZone(workbench.Id, out var zone) && zone is not null
                    ? zone.Name
                    : "Unknown";
                changes.Add(new QueueCancellationChange(
                    zoneName,
                    cancellation.CancelledEntries.Count,
                    cancellation.DiscardedResults.Count,
                    Array.AsReadOnly(cancellation.CancelledEntryIdentities
                        .Select(item => new QueueEntryCancellation(
                            item.ExecutionId, item.JarId, item.Operation))
                        .ToArray()),
                    Array.AsReadOnly(cancellation.DiscardedResultIdentities
                        .Select(item => new PendingWorkbenchResultDiscard(
                            item.ExecutionId,
                            item.JarId,
                            item.Operation,
                            item.Executed,
                            item.FailureReason,
                            item.ProducedCommitId))
                        .ToArray())));
            }
        }

        resources.ReleaseLocked(executionId, scope);
        return new ExecutionTerminalCleanupResult(Array.AsReadOnly(changes.ToArray()));
    }
}

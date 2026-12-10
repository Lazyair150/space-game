using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

internal sealed record ExecutionTerminalCleanupResult(
    IReadOnlyList<QueueCancellation> QueueCancellations,
    IReadOnlyList<QueueCancellationChange> QueueChanges);

/// <summary>
/// 单次 Execution 的终态资源清理能力。
/// 在调用方提供的同一 World Transition 中取消该执行残留队列项/结果并释放锁与液体预留；
/// 不决定终态、不清除 Execution 的 Pending Operation，也不发布事件。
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

        var cancellations = new List<QueueCancellation>();
        var changes = new List<QueueCancellationChange>();

        if (executionId is { } id)
        {
            foreach (var zone in new[] { world.Main, world.Secondary })
            {
                var queue = zone.Workbench?.OperationQueue;
                if (queue is null)
                {
                    continue;
                }

                var cancellation = queue.CancelExecutionDetailed(id);
                var cancelledEntries = cancellation.CancelledEntries;
                var discardedResults = cancellation.DiscardedResults;
                if (cancelledEntries.Count == 0 && discardedResults.Count == 0)
                {
                    continue;
                }

                cancellations.Add(new QueueCancellation(
                    zone.Name,
                    cancelledEntries.Count,
                    discardedResults.Count,
                    cancellation.CancelledEntryIdentities,
                    cancellation.DiscardedResultIdentities));
                changes.Add(new QueueCancellationChange(
                    zone.Name,
                    cancelledEntries.Count,
                    discardedResults.Count,
                    Array.AsReadOnly(cancellation.CancelledEntryIdentities.Select(entry =>
                        new QueueEntryCancellation(entry.ExecutionId, entry.JarId, entry.Operation)).ToArray()),
                    Array.AsReadOnly(cancellation.DiscardedResultIdentities.Select(result =>
                        new PendingWorkbenchResultDiscard(
                            result.ExecutionId,
                            result.JarId,
                            result.Operation,
                            result.Executed,
                            result.FailureReason,
                            result.ProducedCommitId)).ToArray())));
            }

            if (cancellations.Count > 0)
            {
                scope.AddFact(new QueueCancelledFact(id, cancellations));
            }
        }

        resources.ReleaseLocked(executionId, scope);
        return new ExecutionTerminalCleanupResult(
            Array.AsReadOnly(cancellations.ToArray()),
            Array.AsReadOnly(changes.ToArray()));
    }
}

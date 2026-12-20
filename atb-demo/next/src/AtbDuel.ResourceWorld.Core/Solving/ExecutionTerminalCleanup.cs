using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving;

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
        var factQueues = new List<QueueCancellation>();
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

                // 提交事实与事件投影是两种不同产物：事实随本次 Transition 提交，
                // 供事实契约/参与者/观察者使用；投影只写入执行事件流。二者都来自
                // 同一次真实取消，缺一会让 QueueCancelled 的提交语义与过程观察脱节。
                factQueues.Add(new QueueCancellation(
                    zoneName,
                    cancellation.CancelledEntries.Count,
                    cancellation.DiscardedResults.Count,
                    cancellation.CancelledEntryIdentities,
                    cancellation.DiscardedResultIdentities));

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

            // 区域间移动通道里的排队登记项与未取回结果同属本执行的未完成工作；
            // 不取消会留下永远不会被处理的孤儿登记项（ADR-0016 契约 7）。
            world.CancelMovementRegistrations(id, scope);

            // 只有真的取消过队列项才产出事实：交付路径也走本函数，
            // 无条件产出会改变交付提交的事实构成（交付只承诺三类事实）。
            if (factQueues.Count > 0)
            {
                scope.AddFact(new QueueCancelledFact(id, Array.AsReadOnly(factQueues.ToArray())));
            }
        }

        resources.ReleaseLocked(executionId, scope);
        return new ExecutionTerminalCleanupResult(Array.AsReadOnly(changes.ToArray()));
    }
}

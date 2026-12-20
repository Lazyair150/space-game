using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal sealed record WorkbenchQueueEnqueueOutcome(
    WorldCommandResult Result,
    QueueEnqueuedFact? Fact,
    long? CommitId);

internal sealed record WorkbenchQueueConsumeOutcome(
    WorldCommandResult Result,
    WorkbenchHeadResult? WorkbenchResult,
    bool ResultTaken,
    long? CommitId);

/// <summary>
/// Owns the World transition mechanics for enqueueing and consuming a workbench queue result.
/// It has no pending-operation state; Execution remains the sole lifecycle owner.
/// </summary>
internal static class ExecutionWorkbenchQueueTransitions
{
    public static WorkbenchOperation BuildOperation(WorkbenchAction operation) => operation.Kind switch
    {
        WorkbenchOperationKind.Fill => WorkbenchOperation.Fill(),
        WorkbenchOperationKind.Drain => WorkbenchOperation.Drain(),
        WorkbenchOperationKind.Reshape => WorkbenchOperation.Reshape(operation.Target.Type.Shape),
        _ => throw new InvalidOperationException($"未知的工作台操作 {operation.Kind}。"),
    };

    public static WorkbenchQueueEnqueueOutcome Enqueue(
        World world,
        WorkbenchOperationQueue queue,
        int executionId,
        WorkbenchOperation operation,
        Jar source)
    {
        var result = world.RunTransition(
            TransitionKind.QueueEnqueue,
            executionId,
            scope =>
            {
                scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.QueueEnqueue).ToIntent());
                var position = queue.Enqueue(executionId, operation, source);
                scope.AddFact(new QueueEnqueuedFact(executionId, position, source.Id, operation));
                return WorldCommandResult.Success();
            },
            logicalActionId: $"execution:{executionId}:enqueue");

        if (!result.Accepted)
            return new WorkbenchQueueEnqueueOutcome(result, null, null);

        var commit = world.LastCommit;
        var fact = commit is { Kind: TransitionKind.QueueEnqueue }
            ? commit.Facts.OfType<QueueEnqueuedFact>().SingleOrDefault(item =>
                item.ExecutionId == executionId && item.JarId == source.Id && item.Operation == operation)
            : null;
        if (fact is null)
            throw new InvalidOperationException("工作台入队已提交，但未找到对应的 QueueEnqueuedFact。");

        return new WorkbenchQueueEnqueueOutcome(result, fact, commit!.Identity.CommitId.Value);
    }

    public static WorkbenchQueueConsumeOutcome Consume(
        World world,
        WorkbenchOperationQueue queue,
        int executionId,
        Jar source,
        WorkbenchOperation operation)
    {
        WorkbenchHeadResult? result = null;
        var resultTaken = false;
        long? consumeCommitId = null;
        var take = world.RunTransition(
            TransitionKind.QueueResultConsume,
            executionId,
            scope =>
            {
                consumeCommitId = scope.CandidateCommitId;
                if (!queue.TryTakeResult(executionId, source, out var taken))
                {
                    return WorldCommandResult.Reject(
                        WorldCommandRejection.InvalidState, "工作台结果尚未就绪。");
                }

                scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.QueueResultConsume).ToIntent());
                result = taken;
                resultTaken = true;
                scope.AddFact(new QueueResultConsumedFact(executionId, source.Id, operation));
                return WorldCommandResult.Success();
            },
            logicalActionId: $"execution:{executionId}:take-result");

        return new WorkbenchQueueConsumeOutcome(take, result, resultTaken, consumeCommitId);
    }
}

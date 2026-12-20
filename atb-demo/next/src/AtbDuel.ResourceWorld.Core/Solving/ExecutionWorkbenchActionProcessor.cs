using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal enum WorkbenchActionOutcome
{
    Enqueued,
    Waiting,
    Skipped,
    Applied,
    CommitFaulted,
}

internal sealed record WorkbenchActionProcessingResult(
    WorkbenchActionOutcome Outcome,
    string? Reason,
    IReadOnlyList<ExecutionStepCheck> StepChecks,
    Jar? Source = null,
    WorkbenchOperation? Operation = null,
    QueueEnqueuedFact? EnqueuedFact = null,
    WorkbenchHeadResult? WorkbenchResult = null,
    long? CommitId = null,
    IReadOnlyList<JarChange>? JarChanges = null,
    IReadOnlyList<LiquidReservationChange>? LiquidReservationChanges = null,
    QueueResultProduction? QueueResultProduced = null,
    QueueResultConsumption? QueueResultConsumed = null,
    bool PostconditionsSatisfied = false);

/// <summary>
/// 工作台动作能力：负责把执行动作转换成队列协议、消费工作台结果并核对操作后置条件。
/// 它不拥有 Pending Operation（该状态属于 Execution），也不拥有 FIFO/结果缓冲（属于 Queue）。
/// </summary>
internal static class ExecutionWorkbenchActionProcessor
{
    public static WorkbenchActionProcessingResult Enqueue(
        World world,
        WorkbenchAction operation,
        Zone zone,
        WorkbenchOperationQueue queue,
        int executionId,
        ExecutionResourceBindings resources,
        IReadOnlyList<ExecutionStepCheck> stageChecks)
    {
        var checks = new List<ExecutionStepCheck>(stageChecks);
        if (!resources.HasMapping(operation.Source))
        {
            var reason = $"操作源 {operation.Source} 没有对应的真实 Jar；本动作未发生。";
            checks.Add(new ExecutionStepCheck("Observation", "SourceJarMapped", false,
                operation.Source.ToString(), "未映射真实 Jar", reason));
            return new WorkbenchActionProcessingResult(WorkbenchActionOutcome.Skipped, reason, checks);
        }

        var source = resources.FindWorkbenchOperationSource(operation.Source, operation.Target, zone);
        if (source is null)
        {
            var reason = $"工作台区 {zone.Name} 当前没有可操作的 {operation.Source}；本动作未发生。";
            checks.Add(new ExecutionStepCheck("Observation", "SourceJarInWorkbenchZone", false,
                operation.Source.ToString(), "未找到未操作且位于工作台区的 Jar", reason));
            return new WorkbenchActionProcessingResult(WorkbenchActionOutcome.Skipped, reason, checks);
        }

        checks.Add(new ExecutionStepCheck("Precondition", "SourceJarInWorkbenchZone", true,
            operation.Source.ToString(), source.Type.ToString()));

        var workbenchOperation = ExecutionWorkbenchQueueTransitions.BuildOperation(operation);
        var enqueue = ExecutionWorkbenchQueueTransitions.Enqueue(
            world, queue, executionId, workbenchOperation, source);
        if (!enqueue.Result.Accepted)
        {
            var reason = enqueue.Result.Message ?? "工作台操作入队失败。";
            checks.Add(new ExecutionStepCheck("Precondition", "WorkbenchQueueAccepted", false,
                "队列接受当前动作", reason, reason));
            var outcome = enqueue.Result.Rejection == WorldCommandRejection.CommitFaulted || world.IsCommitFaulted
                ? WorkbenchActionOutcome.CommitFaulted
                : WorkbenchActionOutcome.Skipped;
            return new WorkbenchActionProcessingResult(outcome, reason, checks);
        }

        checks.Add(new ExecutionStepCheck("Precondition", "WorkbenchQueueAccepted", true,
            "队列接受当前动作", "已入队"));
        checks.Add(new ExecutionStepCheck("Readiness", "WorkbenchResultReady", false,
            "工作台结果就绪", "等待工作台处理", null));
        var fact = enqueue.Fact ?? throw new InvalidOperationException(
            "工作台入队已提交，但未找到对应的 QueueEnqueuedFact。");

        return new WorkbenchActionProcessingResult(
            WorkbenchActionOutcome.Enqueued,
            null,
            checks,
            source,
            workbenchOperation,
            fact,
            CommitId: enqueue.CommitId);
    }

    public static WorkbenchActionProcessingResult Consume(
        World world,
        WorkbenchAction pendingOperation,
        Jar pendingSource,
        WorkbenchOperation pendingWorkbenchOperation,
        int executionId,
        ExecutionResourceBindings resources,
        IReadOnlyList<ExecutionStepCheck> stageChecks)
    {
        var pendingZone = ZoneByIndex(world, pendingOperation.Zone);
        var pendingQueue = pendingZone.Workbench?.OperationQueue;
        if (pendingQueue is null)
        {
            var reason = $"区 {pendingZone.Name} 的工作台已不存在；待处理动作未完成。";
            var checks = new[]
            {
                new ExecutionStepCheck("Observation", "PendingWorkbenchAvailable", false,
                    "待执行工作台仍存在", "工作台缺失", reason)
            };
            return new WorkbenchActionProcessingResult(WorkbenchActionOutcome.Skipped, reason, checks);
        }

        var consume = ExecutionWorkbenchQueueTransitions.Consume(
            world, pendingQueue, executionId, pendingSource, pendingWorkbenchOperation);
        var result = consume.WorkbenchResult;
        if (!consume.Result.Accepted)
        {
            if (consume.Result.Rejection == WorldCommandRejection.CommitFaulted || world.IsCommitFaulted)
            {
                // QueueExecute Apply may already have produced a result before the World
                // faulted. Read it without consuming so the Faulted event retains the
                // physical Jar/liquid outcome although QueueResultConsume cannot run.
                if (result is null &&
                    pendingQueue.TryPeekResult(executionId, pendingSource, out var pendingResult))
                {
                    result = pendingResult;
                }

                return new WorkbenchActionProcessingResult(
                    WorkbenchActionOutcome.CommitFaulted,
                    consume.Result.Message ?? "工作台结果消费提交故障。",
                    stageChecks,
                    WorkbenchResult: result,
                    CommitId: consume.CommitId,
                    JarChanges: ExecutionWorkbenchEventProjector.BuildWorkbenchJarChanges(pendingZone, result),
                    LiquidReservationChanges: ExecutionWorkbenchEventProjector.BuildWorkbenchReservationChanges(pendingZone, result),
                    QueueResultProduced: ExecutionWorkbenchEventProjector.ToQueueResultProduction(result),
                    QueueResultConsumed: consume.ResultTaken
                        ? ExecutionWorkbenchEventProjector.ToQueueResultConsumption(result, consume.CommitId)
                        : null);
            }

            return new WorkbenchActionProcessingResult(
                WorkbenchActionOutcome.Waiting, null, stageChecks);
        }

        if (result is null || !result.Executed)
        {
            var reason = result?.FailureReason ?? "工作台队首没有产生可执行结果。";
            var checks = new[]
            {
                new ExecutionStepCheck("Observation", "WorkbenchOperationExecuted", false,
                    "工作台成功执行队首", result is null ? "没有结果" : "未执行", reason)
            };
            return new WorkbenchActionProcessingResult(
                WorkbenchActionOutcome.Skipped,
                reason,
                checks,
                WorkbenchResult: result,
                CommitId: consume.CommitId,
                QueueResultConsumed: consume.ResultTaken
                    ? ExecutionWorkbenchEventProjector.ToQueueResultConsumption(result, consume.CommitId)
                    : null,
                QueueResultProduced: ExecutionWorkbenchEventProjector.ToQueueResultProduction(result));
        }

        var completedEntry = result.Entry;
        var checksForOperation = new List<ExecutionStepCheck>(stageChecks)
        {
            new("Readiness", "WorkbenchOperationExecuted", result.Executed,
                "工作台成功执行", result.Executed ? "执行成功" : result.FailureReason ?? "执行失败",
                result.Executed ? null : result.FailureReason),
            new("Readiness", "WorkbenchResultConsumed", consume.Result.Accepted,
                "队列结果已被当前执行取回", consume.Result.Accepted ? "已取回" : consume.Result.Message ?? "未取回"),
            new("Postcondition", "ResultExecutionIdentity", completedEntry?.ExecutionId == executionId,
                executionId.ToString(), completedEntry?.ExecutionId.ToString() ?? "无队列项执行 ID"),
            new("Postcondition", "ResultJarIdentity", completedEntry is not null && ReferenceEquals(completedEntry.Jar, pendingSource),
                "与计划锁定 Jar 为同一对象",
                completedEntry is not null && ReferenceEquals(completedEntry.Jar, pendingSource) ? "身份匹配" : "身份不匹配"),
            new("Postcondition", "ResultOperationIdentity", completedEntry?.Operation == pendingWorkbenchOperation,
                pendingWorkbenchOperation.ToString(), completedEntry?.Operation.ToString() ?? "无实际操作"),
            new("Postcondition", "OperationBeforeType", result.Before == pendingOperation.Source.Type,
                pendingOperation.Source.Type.ToString(), result.Before?.ToString() ?? "未记录"),
            new("Postcondition", "OperationAfterType", result.After == pendingOperation.Target.Type,
                pendingOperation.Target.Type.ToString(), result.After?.ToString() ?? "未记录"),
            new("Postcondition", "JarCurrentType", pendingSource.Type == pendingOperation.Target.Type,
                pendingOperation.Target.Type.ToString(), pendingSource.Type.ToString()),
        };
        var postconditionsSatisfied = checksForOperation
            .Where(check => check.Phase == "Postcondition")
            .All(check => check.Passed);

        resources.RecordWorkbenchOperation(pendingSource, pendingOperation.Target, postconditionsSatisfied);
        var operationLiquidType = pendingZone.Workbench!.StoredLiquidType;
        var reservationChanges = result.ReservedLiquidConsumed > 0
            ? new[]
            {
                new LiquidReservationChange(pendingZone, operationLiquidType, 0,
                    result.ReservedLiquidConsumed, 0,
                    pendingZone.ReservedLiquidCountFor(executionId, operationLiquidType))
            }
            : null;
        var jarChanges = new[]
        {
            new JarChange(
                pendingSource,
                pendingZone.Name,
                pendingZone.Jars.ToList().IndexOf(pendingSource),
                result.Before!.Value,
                result.After!.Value)
        };

        return new WorkbenchActionProcessingResult(
            WorkbenchActionOutcome.Applied,
            null,
            checksForOperation,
            pendingSource,
            pendingWorkbenchOperation,
            WorkbenchResult: result,
            CommitId: consume.CommitId,
            JarChanges: jarChanges,
            LiquidReservationChanges: reservationChanges,
            QueueResultProduced: ExecutionWorkbenchEventProjector.ToQueueResultProduction(result),
            QueueResultConsumed: ExecutionWorkbenchEventProjector.ToQueueResultConsumption(result, consume.CommitId),
            PostconditionsSatisfied: postconditionsSatisfied);
    }

    private static Zone ZoneByIndex(World world, int index) => index switch
    {
        ModelState.Resource => world.Resource,
        ModelState.Main => world.Main,
        ModelState.Secondary => world.Secondary,
        ModelState.Order => world.Order,
        _ => throw new InvalidOperationException($"未知的区索引 {index}。"),
    };
}

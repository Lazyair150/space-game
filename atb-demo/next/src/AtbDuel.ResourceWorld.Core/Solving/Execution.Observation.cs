using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal sealed partial class Execution
{
    /// <summary>只读地检查当前阶段；结果仅用于预测轨迹与实际轨迹对照，不裁决执行。</summary>
    public StageCheckResult EvaluateCurrentStage()
    {
        if (_stageIndex >= _stages.Count)
        {
            return new StageCheckResult(_stageIndex, "完成", true, Array.Empty<string>());
        }

        return EvaluateStage(_stageIndex);
    }

    private StageCheckResult EvaluateStage(int index)
    {
        if (index >= _stages.Count)
        {
            return new StageCheckResult(index, "完成", true, Array.Empty<string>());
        }

        return ExecutionStageEvaluator.Evaluate(_stages[index], ZoneByIndex, _executionId, _resources);
    }

    private bool FailAfterFault(
        string reason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        IReadOnlyList<JarChange>? jarChanges = null,
        IReadOnlyList<LiquidReservationChange>? liquidReservationChanges = null,
        QueueResultProduction? queueResultProduced = null,
        QueueResultConsumption? queueResultConsumed = null)
    {
        // The World is already faulted, so another RunTransition cannot safely
        // release resources or change state. Record the execution's terminal
        // diagnosis locally instead of routing it through Finish().
        RecordCommitFault(reason, stepChecks, jarChanges, liquidReservationChanges,
            queueResultProduced, queueResultConsumed);
        return false;
    }

    private void RecordCommitFault(
        string reason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        IReadOnlyList<JarChange>? jarChanges = null,
        IReadOnlyList<LiquidReservationChange>? liquidReservationChanges = null,
        QueueResultProduction? queueResultProduced = null,
        QueueResultConsumption? queueResultConsumed = null)
    {
        _state = ExecutionState.Faulted;
        Emit(ExecutionTerminalEventProjector.BuildFaulted(
            reason,
            new ExecutionTerminalEventProjector.TerminalChanges(
                _terminalReservationChanges, _terminalJarLockChanges, _terminalQueueCancellationChanges),
            jarChanges, liquidReservationChanges, queueResultProduced, queueResultConsumed,
            stepChecks, LatestFaultCommitId(_executionId)));
    }

    private void RecordSkipped(
        string reason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        QueueResultConsumption? queueResultConsumed = null,
        QueueResultProduction? queueResultProduced = null)
    {
        _state = ExecutionState.Ready;
        Emit(ExecutionTerminalEventProjector.BuildSkipped(
            reason, stepChecks, queueResultConsumed, queueResultProduced));
    }

    private bool SkipAction(
        string reason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        QueueResultConsumption? queueResultConsumed = null,
        QueueResultProduction? queueResultProduced = null)
    {
        RecordSkipped(reason, stepChecks, queueResultConsumed, queueResultProduced);
        return true;
    }

    private bool Fail(string reason, IReadOnlyList<ExecutionStepCheck>? stepChecks = null)
    {
        Finish(ExecutionState.Failed, ExecutionEventKind.Failed, reason,
            stepStatus: "Failed", canRetry: false, stepChecks: stepChecks);
        return false;
    }

    private bool IsTerminal => _state is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed or ExecutionState.Faulted;

    private void EnsureRunning()
    {
        if (IsTerminal)
        {
            throw new InvalidOperationException("执行事务已经结束。");
        }
    }

    private long RequireCommittedId(
        TransitionKind kind,
        int executionId,
        Func<ICommitFact, bool>? factMatches = null)
    {
        var commit = _world.LastCommit;
        if (commit is null || commit.Kind != kind || commit.ExecutionId != executionId ||
            (factMatches is not null && !commit.Facts.Any(factMatches)))
        {
            throw new InvalidOperationException(
                $"执行 #{executionId} 的 {kind} 观察事件缺少对应的已提交事实身份。");
        }

        return commit.Identity.CommitId.Value;
    }

    private long? LatestFaultCommitId(int? executionId)
    {
        if (executionId is null) return null;
        var fault = _world.CommitFaults.LastOrDefault(item => item.ExecutionId == executionId);
        return fault?.CommitId?.Value;
    }
    private void Emit(ExecutionEvent executionEvent)
    {
        var enriched = _eventStream.Publish(executionEvent, _executionId, _stageIndex, _nextAction, _plan.Actions);
        _actualCost += enriched.Cost;
    }

    private void EnsureNotObserving()
    {
        if (_eventStream.IsNotifying)
        {
            throw new InvalidOperationException("观察回调中不能重入执行写操作。");
        }
    }

    private Zone ZoneByIndex(int index) => index switch
    {
        ModelState.Resource => _world.Resource,
        ModelState.Main => _world.Main,
        ModelState.Secondary => _world.Secondary,
        ModelState.Order => _world.Order,
        _ => throw new InvalidOperationException($"未知的区索引 {index}。"),
    };
    /// <summary>
    /// 把模型边界解析成真实区。带 WorkbenchId 的边界必须仍装配在模型期望的位置；
    /// 工作台被卸载或替换后，计划不再可执行，也不能把旧计划落到新工作台上。
    /// </summary>

}

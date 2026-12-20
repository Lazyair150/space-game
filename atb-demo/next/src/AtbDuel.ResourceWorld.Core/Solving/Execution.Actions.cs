using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal sealed partial class Execution
{
    private bool StepGate(GateAction gate)
    {
        _state = ExecutionState.Gate;
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        var registration = ExecutionGateActionProcessor.Register(
            _world,
            _model,
            gate,
            executionId,
            _resources,
            _stageChecks);

        if (registration.Outcome == GateActionOutcome.Skipped)
        {
            return SkipAction(
                registration.Reason ?? $"闸门 {gate.From}→{gate.To} 未发生转移。",
                registration.StepChecks);
        }

        if (registration.Outcome == GateActionOutcome.CommitFaulted)
        {
            return FailAfterFault(
                registration.Reason ?? $"闸门 {gate.From}→{gate.To} 登记提交故障。",
                registration.StepChecks);
        }

        _pendingGate = new PendingGate(
            gate,
            registration.Boundary,
            registration.RegistrationId,
            registration.Source!,
            registration.Target!,
            registration.RequestedJarCount,
            registration.StepChecks);

        // 登记只是申请区边界移动能力位：实际移动由世界按登记顺序处理，本步不推进游标。
        return false;
    }

    /// <summary>
    /// 取回已登记放闸的处理结果，核对后置条件并发布放闸事件。
    /// 结果尚未产生时返回 false，执行保持 Gate 状态等待下一轮。
    /// </summary>
    private bool ConsumePendingGate()
    {
        var pending = _pendingGate ?? throw new InvalidOperationException("没有待完成的放闸登记。");
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        var consumption = ExecutionGateActionProcessor.Consume(_world, pending, executionId);

        if (consumption.Outcome == GateActionOutcome.Waiting)
        {
            return false;
        }

        _pendingGate = null;

        if (consumption.Result is { } result)
        {
            EmitGate(
                pending.Gate,
                pending.Source,
                pending.Target,
                result,
                consumption.StepChecks,
                consumption.StepStatus);
        }

        if (consumption.Outcome == GateActionOutcome.CommitFaulted)
        {
            return FailAfterFault(
                consumption.Reason ?? $"闸门 {pending.Gate.From}→{pending.Gate.To} 提交故障。",
                consumption.StepChecks);
        }

        if (IsTerminal)
        {
            return false;
        }

        _state = ExecutionState.Ready;
        return true;
    }

    private void EmitGate(
        GateAction gate,
        Zone source,
        Zone target,
        MovementResult result,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        string? stepStatus = "Succeeded")
    {
        var moves = result.Moves
            .Select(move => new JarMove(move.Jar, move.Type, move.SourceIndex, move.TargetIndex))
            .ToList();
        Emit(ExecutionGateEventProjector.Build(
            gate, source, target, _executionId,
            result.SourceReservedConsumed, result.RequestedJarCount, result.MovedJarCount,
            moves, result.LiquidMoved, result.Partial, result.StopReason,
            stepChecks, stepStatus, result.CommitId));
    }

    /// <summary>
    /// 手动对一只已锁定的 jar 做一次工作台操作；主要用于测试“一 jar 一次”。
    /// 正常执行走 Run() 里的计划动作，不经过这里。
    /// </summary>
    public bool Apply(Jar source, WorkbenchOperation operation, JarType target)
    {
        EnsureNotObserving();
        EnsureRunning();

        if (_resources.IsOperated(source))
        {
            RecordSkipped("该 jar 在本执行中已被操作。");
            return false;
        }

        var zone = _world.ZoneOf(source);
        if (zone?.Workbench is null)
        {
            RecordSkipped("源 jar 不在工作台区。");
            return false;
        }

        var stateBefore = _state;
        _state = ExecutionState.Operating;
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        var entry = new WorkbenchQueueEntry(executionId, operation, source);
        WorkbenchHeadResult? result = null;
        var transition = _world.RunTransition(
            TransitionKind.WorkbenchOperation,
            executionId,
            scope =>
            {
                // 工作台操作此前不经 PrimitiveOp（缺口 B）。现在它与锁定/交付同构：
                // 登记意图 → 冻结 → 展开 → Check → Apply，Apply 只消费 Check 的冻结结果。
                var ledger = scope.Ledger;
                ledger.Register(WorldCapabilityCatalog.For(TransitionKind.WorkbenchOperation).ToIntent());
                ledger.Freeze();
                ledger.AddExpansion(new ExpansionResult(
                    [new WorkbenchOperationOp(zone, entry, executionId)],
                    [new FactCandidate("WorkbenchOperationApplied", null)],
                    Partial: false,
                    StopReason.None,
                    [new ReadDependency(DependencyKind.JarOwner, source.Id.ToString(), executionId)]));
                ledger.MarkChecked();

                var check = zone.CheckWorkbenchOperation(entry);
                if (!check.Accepted)
                {
                    var rejection = WorldCommandResult.Reject(
                        WorldCommandRejection.InvalidState,
                        check.Reason ?? "工作台操作失败。");
                    ledger.Reject(rejection);
                    return rejection;
                }

                ledger.MarkApplying();
                result = zone.ApplyCheckedWorkbenchOperation(entry, check.ReservedLiquidConsumed, scope);
                ledger.MarkPrimitiveApplied();
                ledger.AddFactDraft(new FactDraft(scope.Facts[^1]));
                ledger.MarkApplied();
                return WorldCommandResult.Success();
            });

        if (!transition.Accepted)
        {
            _state = stateBefore;
            if (transition.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted)
            {
                return FailAfterFault(
                    transition.Message ?? "手动工作台操作提交故障。",
                    jarChanges: ExecutionWorkbenchEventProjector.BuildWorkbenchJarChanges(zone, result),
                    liquidReservationChanges: ExecutionWorkbenchEventProjector.BuildWorkbenchReservationChanges(zone, result));
            }

            if (transition.Rejection == WorldCommandRejection.ReentrantMutation)
            {
                return false;
            }

            RecordSkipped(transition.Message ?? result?.FailureReason ?? "工作台操作未发生。");
            return false;
        }

        if (result is null)
        {
            _state = stateBefore;
            RecordSkipped("工作台操作没有返回结果。");
            return false;
        }

        var before = result.Before!.Value;
        _resources.MarkOperated(source);
        Emit(new ExecutionEvent(
            ExecutionEventKind.OperationApplied,
            $"{operation}：{before} → {source.Type}",
            1,
            0,
            zone.Name,
            zone.Name,
            CommitId: RequireCommittedId(TransitionKind.WorkbenchOperation, executionId,
                fact => fact is WorkbenchOperationAppliedFact applied && applied.ExecutionId == executionId && applied.JarId == source.Id && applied.Operation == operation)));
        if (IsTerminal)
        {
            return false;
        }

        _state = ExecutionState.Ready;
        return true;
    }

    public ExecutionState Abort(string reason) =>
        Finish(ExecutionState.Aborted, ExecutionEventKind.Aborted, reason);

    /// <summary>
    /// 统一终态收口：取消与规则失败都做同样的资源清理，但保留不同的终态与事件。
    /// 已提交步骤不回滚。
    /// </summary>
    private ExecutionState Finish(
        ExecutionState terminal,
        ExecutionEventKind kind,
        string reason,
        string? stepStatus = null,
        bool canRetry = false,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null)
    {
        EnsureNotObserving();

        if (IsTerminal)
        {
            return _state;
        }

        var result = _world.RunTransition(
            TransitionKind.ExecutionAbort,
            _executionId,
            scope =>
            {
                scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.ExecutionAbort).ToIntent());
                _pendingOperation = null;
                _pendingSource = null;
                _pendingWorkbenchOperation = null;
                _pendingGate = null;
                var cleanup = ExecutionTerminalCleanup.Apply(_world, _resources, _executionId, scope);
                _terminalQueueCancellationChanges = cleanup.QueueChanges;
                // 中止转移自己保证事实：即使没有队列项被取消，也落下空列表的 QueueCancelled。
                // 否则"取消过"与"没取消过"在提交账本上不可区分，本转移登记的事实契约无法核对。
                if (_executionId is { } abortId &&
                    !scope.Facts.Any(fact => fact is QueueCancelledFact))
                {
                    scope.AddFact(new QueueCancelledFact(abortId, Array.Empty<QueueCancellation>()));
                }

                _state = terminal;
                return WorldCommandResult.Success();
            });

        if (!result.Accepted)
        {
            if (result.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted)
            {
                RecordCommitFault(result.Message ?? "终止执行提交故障。");
                return _state;
            }

            throw new InvalidOperationException(result.Message ?? "终止执行失败。");
        }

        if (_executionId is { } finishedId)
        {
            _world.UnregisterExecutionDependency(finishedId);
        }

        Emit(new ExecutionEvent(kind, reason, 0, 0, Cost: 0,
            LiquidReservationChanges: _terminalReservationChanges.Count == 0 ? null : _terminalReservationChanges.ToArray(),
            JarLockChanges: _terminalJarLockChanges.Count == 0 ? null : _terminalJarLockChanges.ToArray(),
            QueueCancellationChanges: _terminalQueueCancellationChanges.Count == 0 ? null : _terminalQueueCancellationChanges.ToArray(),
            StepStatus: stepStatus,
            CanRetry: canRetry,
            StepChecks: stepChecks,
            CommitId: RequireCommittedId(TransitionKind.ExecutionAbort, _executionId!.Value)));
        return _state;
    }
}

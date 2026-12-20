using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal sealed partial class Execution
{
    private void Lock()
    {
        // 所有可能失败的选择与预检都在写入世界之前完成：失败时不消耗执行编号，
        // 也不产生任何区版本变化或通知。
        // PrepareForStart 已完成全部只读预检；此处开始进入真实提交阶段。
        // 编号在预检之后、首次写入之前取候选值；只有转移成功提交才推进计数器。
        var executionId = _world.PeekNextExecutionId();
        WorldCommandResult result;
        try
        {
            result = _world.RunTransition(
                TransitionKind.ExecutionLock,
                executionId: null,
                scope =>
                {
                    var ledger = scope.Ledger;
                    ledger.Register(WorldCapabilityCatalog.For(TransitionKind.ExecutionLock).ToIntent());
                    ledger.Freeze();
                    ledger.SetPlannedExecutionId(executionId);
                    ledger.AddExpansion(_resources.BuildLockExpansion(executionId));
                    ledger.MarkChecked();
                    ledger.MarkApplying();

                    foreach (var op in ledger.Expansions[^1].Ops)
                    {
                        switch (op)
                        {
                            case AssignExecutionIdOp assign:
                                _executionId = assign.ExecutionId;
                                scope.AssignExecutionId(assign.ExecutionId);
                                break;
                            case ExecutionStampOp stamp:
                                // Apply 阶段复核 jar 归属：已被另一执行锁定的 jar
                                // 不能在本次锁定中改写归属。
                                if (stamp.Jar.ExecutionId is not null)
                                {
                                    throw new InvalidOperationException(
                                        $"jar {stamp.Jar.Id} 已被执行 #{stamp.Jar.ExecutionId} 锁定，" +
                                        "不能在本次锁定中改写归属。");
                                }

                                stamp.Jar.ExecutionId = stamp.ExecutionId;
                                // 立即登记 scope：RunTransition 的异常过滤器依赖"已登记变更"
                                // 判断是否进入故障态。不登记会让后续 op 失败时留下幽灵锁。
                                _resources.MarkJarZoneChanged(stamp.Jar, scope);
                                break;
                            case LiquidReserveOp reserve:
                                if (!reserve.Zone.TryReserveLiquid(
                                        reserve.Type, reserve.Count, reserve.ExecutionId, scope))
                                {
                                    throw new InvalidOperationException(
                                        $"执行需要预留 {reserve.Count} 份 {reserve.Type}" +
                                        $"（{reserve.Zone.Name}），可用量不足。");
                                }

                                break;
                            default:
                                throw new InvalidOperationException(
                                    $"锁定执行包含未知的 PrimitiveOp：{op.Kind}。");
                        }

                        ledger.MarkPrimitiveApplied();
                    }

                    _resources.MarkLockedZones(scope);
                    var bound = new ExecutionBoundFact(executionId, _locked.Count);
                    scope.AddFact(bound);
                    ledger.AddFactDraft(new FactDraft(bound));
                    ledger.MarkApplied();
                    return WorldCommandResult.Success();
                },
                logicalActionId: "execution:lock");
        }
        catch
        {
            _executionId = null;
            throw;
        }

        if (!result.Accepted)
        {
            // 提交故障时世界已经进入故障状态；这里不再用 scope=null 的清理路径写世界。
            _executionId = null;
            throw new InvalidOperationException(result.Message ?? "锁定执行资源失败。");
        }

        _world.RegisterExecutionDependency(
            _executionId!.Value,
            _world.RouteFor(_order.Type).Where(zone =>
                ReferenceEquals(zone, _world.Main) || ReferenceEquals(zone, _world.Secondary)));
        var lockedTypes = string.Join("、", _locked.Select(jar => jar.Type.ToString()));
        var reservationFacts = _plannedReservations.Select(item => new LiquidReservationChange(
            item.Zone, item.Type, item.Count, 0, 0,
            item.Zone.ReservedLiquidCountFor(_executionId!.Value, item.Type))).ToArray();
        _state = ExecutionState.Locked;
        Emit(new ExecutionEvent(
            ExecutionEventKind.Locked,
            $"锁定 {_locked.Count} 只 jar（执行 #{_executionId}）：{lockedTypes}",
            _locked.Count,
            0,
            Jars: _locked.ToList(),
            Cost: 0,
            LiquidReservationChanges: reservationFacts.Length == 0 ? null : reservationFacts,
            JarLockChanges: _locked.Select(jar =>
                new JarLockChange(jar, _world.ZoneOf(jar).Name, null, _executionId)).ToArray(),
            CommitId: RequireCommittedId(TransitionKind.ExecutionLock, _executionId!.Value,
                fact => fact is ExecutionBoundFact bound && bound.ExecutionId == _executionId.Value)));
        _resources.ClearPlannedReservations();
    }

    private bool StepOperation(WorkbenchAction operation)
    {
        var zone = ZoneByIndex(operation.Zone);
        var stepChecks = new List<ExecutionStepCheck>(_stageChecks);
        if (zone.Workbench is null)
        {
            var reason = $"区 {zone.Name} 没有工作台；该动作未发生，继续记录后续实际轨迹。";
            stepChecks.Add(new ExecutionStepCheck("Observation", "WorkbenchAvailable", false,
                "已安装工作台", "工作台缺失", reason));
            return SkipAction(reason, stepChecks);
        }
        stepChecks.Add(new ExecutionStepCheck("Precondition", "WorkbenchAvailable", true,
            "已安装工作台", "工作台可用"));

        var queue = zone.Workbench.OperationQueue;
        // 两条分支共用同一份检查集合：入队与消费事件的 StepChecks 口径必须一致，
        // 否则同一动作在两个阶段的可观测记录无法对照。
        return _pendingOperation is null
            ? EnqueueWorkbenchOperation(operation, zone, queue, stepChecks)
            : ConsumeWorkbenchOperationResult(stepChecks);
    }

    private bool EnqueueWorkbenchOperation(
        WorkbenchAction operation,
        Zone zone,
        WorkbenchOperationQueue queue,
        List<ExecutionStepCheck> stepChecks)
    {
        var executionId = _executionId ??
                          throw new InvalidOperationException("执行实例没有 id。");
        var result = ExecutionWorkbenchActionProcessor.Enqueue(
            _world, operation, zone, queue, executionId, _resources, stepChecks);

        if (result.Outcome == WorkbenchActionOutcome.Skipped)
        {
            return SkipAction(result.Reason ?? "工作台动作未发生。", result.StepChecks);
        }

        if (result.Outcome == WorkbenchActionOutcome.CommitFaulted)
        {
            return FailAfterFault(result.Reason ?? "工作台操作入队提交故障。", result.StepChecks);
        }

        var workbenchOperation = result.Operation ??
                                 throw new InvalidOperationException("工作台入队结果缺少操作身份。");
        var enqueueFact = result.EnqueuedFact ??
                          throw new InvalidOperationException("工作台入队结果缺少 QueueEnqueuedFact。");
        _pendingOperation = operation;
        _pendingSource = result.Source ??
                         throw new InvalidOperationException("工作台入队结果缺少真实 Jar 身份。");
        _pendingWorkbenchOperation = workbenchOperation;
        _state = ExecutionState.WaitingBench;

        Emit(new ExecutionEvent(
            ExecutionEventKind.OperationWaiting,
            $"等待 {zone.Name} 工作台执行：{workbenchOperation}",
            1,
            0,
            zone.Name,
            zone.Name,
            Cost: 0,
            StepStatus: "Waiting",
            CanRetry: true,
            StepChecks: result.StepChecks,
            QueueEntryEnqueued: new QueueEntryEnqueue(
                enqueueFact.ExecutionId, enqueueFact.JarId, enqueueFact.Operation, enqueueFact.Position),
            CommitId: result.CommitId));
        return false;
    }

    private bool ConsumeWorkbenchOperationResult(IReadOnlyList<ExecutionStepCheck> stepChecks)
    {
        var pendingOperation = _pendingOperation ??
                               throw new InvalidOperationException("待处理工作台操作不存在。");
        var pendingSource = _pendingSource ??
                            throw new InvalidOperationException("待处理工作台 Jar 身份不存在。");
        var pendingWorkbenchOperation = _pendingWorkbenchOperation ??
                                        throw new InvalidOperationException("待处理工作台操作身份不存在。");
        var executionId = _executionId ??
                          throw new InvalidOperationException("执行实例没有 id。");

        var result = ExecutionWorkbenchActionProcessor.Consume(
            _world,
            pendingOperation,
            pendingSource,
            pendingWorkbenchOperation,
            executionId,
            _resources,
            stepChecks);

        if (result.Outcome == WorkbenchActionOutcome.CommitFaulted)
        {
            return FailAfterFault(
                result.Reason ?? "工作台结果消费提交故障。",
                result.StepChecks,
                result.JarChanges,
                result.LiquidReservationChanges,
                result.QueueResultProduced,
                result.QueueResultConsumed);
        }

        if (result.Outcome == WorkbenchActionOutcome.Waiting)
        {
            _state = ExecutionState.WaitingBench;
            return false;
        }

        if (result.Outcome == WorkbenchActionOutcome.Skipped)
        {
            _pendingOperation = null;
            _pendingSource = null;
            _pendingWorkbenchOperation = null;
            return SkipAction(
                result.Reason ?? "工作台操作未执行。",
                result.StepChecks,
                result.QueueResultConsumed,
                result.QueueResultProduced);
        }

        var workbenchResult = result.WorkbenchResult ??
                              throw new InvalidOperationException("工作台成功结果缺少执行结果。");
        Emit(new ExecutionEvent(
            ExecutionEventKind.OperationApplied,
            $"{pendingWorkbenchOperation}：{workbenchResult.Before} → {workbenchResult.After}",
            1,
            0,
            ZoneByIndex(pendingOperation.Zone).Name,
            ZoneByIndex(pendingOperation.Zone).Name,
            JarChanges: result.JarChanges,
            LiquidReservationChanges: result.LiquidReservationChanges,
            QueueResultConsumed: result.QueueResultConsumed,
            QueueResultProduced: result.QueueResultProduced,
            CommitId: result.CommitId,
            StepStatus: result.PostconditionsSatisfied ? "Succeeded" : "ObservedMismatch",
            CanRetry: false,
            StepChecks: result.StepChecks));

        _pendingOperation = null;
        _pendingSource = null;
        _pendingWorkbenchOperation = null;
        if (IsTerminal)
        {
            return false;
        }

        _state = ExecutionState.Ready;
        return true;
    }

    private ExecutionState Deliver()
    {
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        var delivered = _locked
            .Where(jar => jar.ExecutionId == executionId && _world.Order.Jars.Contains(jar))
            .ToList();

        // ---- Preflight：数量与需求向量都必须在写入前复核，拒绝时零世界写入。
        var assessment = ExecutionDeliveryPolicy.Assess(delivered, _order);
        var deliveryChecks = new List<ExecutionStepCheck>
        {
            new("Precondition", "DeliveryJarCount", assessment.JarCountMatches,
                assessment.ExpectedJarCount.ToString(), assessment.ActualJarCount.ToString(),
                assessment.JarCountMatches ? null : "交付 Jar 数量与订单不符"),
        };
        if (!assessment.JarCountMatches)
        {
            Finish(ExecutionState.Failed, ExecutionEventKind.Failed,
                $"最终验收未通过：订单需要 {assessment.ExpectedJarCount} 只 Jar，订单区实际只有 {assessment.ActualJarCount} 只。",
                stepStatus: "Failed", stepChecks: deliveryChecks);
            return _state;
        }

        deliveryChecks.Add(new ExecutionStepCheck("Precondition", "DeliveryDemandMatches",
            assessment.DemandVectorMatches,
            "交付批次与订单需求向量一致",
            assessment.DemandVectorMatches ? "匹配" : "类型计数不匹配",
            assessment.DemandVectorMatches ? null : "交付批次的类型计数与订单需求不同"));
        if (!assessment.DemandVectorMatches)
        {
            Finish(ExecutionState.Failed, ExecutionEventKind.Failed,
                "最终验收未通过：订单区交付批次的 Jar 类型/液性数量向量与订单需求不同。",
                stepStatus: "Failed", stepChecks: deliveryChecks);
            return _state;
        }

        var deliveredCheck = _world.Order.CheckDeliverJars(delivered, executionId);
        deliveryChecks.Add(new ExecutionStepCheck("Precondition", "OrderZoneAcceptsDelivery", deliveredCheck.Accepted,
            "订单区接受全部交付 Jar", deliveredCheck.Accepted ? "允许交付" : deliveredCheck.Reason ?? "拒绝交付",
            deliveredCheck.Accepted ? null : deliveredCheck.Reason));
        if (!deliveredCheck.Accepted)
        {
            Finish(ExecutionState.Failed, ExecutionEventKind.Failed,
                deliveredCheck.Reason ?? "最终验收未通过：订单区不接受该交付批次。",
                stepStatus: "Failed", stepChecks: deliveryChecks);
            return _state;
        }

        var result = _world.RunTransition(
            TransitionKind.ExecutionDeliver,
            executionId,
            scope =>
            {
                var ledger = scope.Ledger;
                ledger.Register(WorldCapabilityCatalog.For(TransitionKind.ExecutionDeliver).ToIntent());
                ledger.Freeze();
                ledger.AddExpansion(new ExpansionResult(
                    [new JarDeliverOp(_world.Order, delivered, executionId)],
                    [
                        new FactCandidate(nameof(ExecutionDeliveredFact), null),
                        new FactCandidate(nameof(AttemptSucceededFact), null),
                        new FactCandidate(nameof(OrderFulfilledFact), null),
                    ],
                    Partial: false,
                    StopReason.None,
                    [new ReadDependency(DependencyKind.ZoneJarCount, _world.Order.Name, _world.Order.Jars.Count)]));
                ledger.MarkChecked();
                ledger.MarkApplying();

                foreach (var op in ledger.Expansions[^1].Ops)
                {
                    if (op is not JarDeliverOp deliverOp)
                    {
                        throw new InvalidOperationException(
                            $"交付包含未知的 PrimitiveOp：{op.Kind}。");
                    }

                    deliverOp.Zone.ApplyDeliverJars(deliverOp.Jars, deliverOp.ExecutionId, scope);
                    _resources.RecordDeliveredJarLockChanges(delivered, executionId, _world.Order);
                    ledger.MarkPrimitiveApplied();
                }

                _delivered = delivered.Count;
                _resources.RemoveDelivered(delivered);
                var cleanup = ExecutionTerminalCleanup.Apply(_world, _resources, executionId, scope);
                _terminalQueueCancellationChanges = cleanup.QueueChanges;

                // 三类事实独立登记：执行交付、尝试成功、订单满足，不得由其一自动推出其它。
                var deliveredFact = new ExecutionDeliveredFact(executionId, delivered.Count);
                var succeededFact = new AttemptSucceededFact(executionId);
                var fulfilledFact = new OrderFulfilledFact(executionId);
                scope.AddFact(deliveredFact);
                scope.AddFact(succeededFact);
                scope.AddFact(fulfilledFact);
                ledger.AddFactDraft(new FactDraft(deliveredFact));
                ledger.AddFactDraft(new FactDraft(succeededFact));
                ledger.AddFactDraft(new FactDraft(fulfilledFact));
                ledger.MarkApplied();

                _state = ExecutionState.Delivered;
                return WorldCommandResult.Success();
            },
            logicalActionId: $"execution:{executionId}:deliver");

        if (result.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted)
        {
            FailAfterFault(result.Message ?? "交付提交故障。", deliveryChecks);
            return _state;
        }

        if (!result.Accepted)
        {
            Fail(result.Message ?? "交付失败。");
            return _state;
        }

        _world.UnregisterExecutionDependency(executionId);
        var noExecutionLocksRemain = new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order }
            .SelectMany(zone => zone.Jars).All(jar => jar.ExecutionId != executionId);
        var noLiquidReservationsRemain = new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order }
            .All(zone => zone.LiquidReservationDetailsSnapshot().Keys.All(key => key.ExecutionId != executionId));
        deliveryChecks.Add(new ExecutionStepCheck("Postcondition", "DeliveredJarsRemovedFromOrderZone",
            delivered.All(jar => !_world.Order.Jars.Contains(jar)), "所有交付 Jar 已离开订单区",
            delivered.Count(jar => !_world.Order.Jars.Contains(jar)).ToString()));
        deliveryChecks.Add(new ExecutionStepCheck("Postcondition", "ExecutionLocksReleased", noExecutionLocksRemain,
            "无本执行锁定 Jar", noExecutionLocksRemain ? "无锁定残留" : "仍有锁定 Jar"));
        deliveryChecks.Add(new ExecutionStepCheck("Postcondition", "LiquidReservationsReleased", noLiquidReservationsRemain,
            "无本执行液体预留", noLiquidReservationsRemain ? "无预留残留" : "仍有液体预留"));
        var deliveryPostconditionsSatisfied = deliveryChecks.All(check => check.Passed);
        Emit(new ExecutionEvent(
            ExecutionEventKind.Delivered,
            $"交付 {_delivered} 只 jar；其余锁定 jar 留在原区并释放。",
            _delivered,
            0,
            Jars: delivered,
            Cost: 0,
            LiquidReservationChanges: _terminalReservationChanges.Count == 0 ? null : _terminalReservationChanges.ToArray(),
            JarLockChanges: _terminalJarLockChanges.Count == 0 ? null : _terminalJarLockChanges.ToArray(),
            QueueCancellationChanges: _terminalQueueCancellationChanges.Count == 0 ? null : _terminalQueueCancellationChanges.ToArray(),
            StepStatus: deliveryPostconditionsSatisfied ? "Succeeded" : "Failed",
            CanRetry: false,
            StepChecks: deliveryChecks,
            CommitId: RequireCommittedId(TransitionKind.ExecutionDeliver, executionId,
                fact => fact is ExecutionDeliveredFact deliveredFact && deliveredFact.ExecutionId == executionId)));
        if (!deliveryPostconditionsSatisfied)
        {
            // 交付事实（ExecutionDelivered / AttemptSucceeded / OrderFulfilled）已提交，
            // 订单在物理上已交付、账本上已满足。此时把终态改成 Failed 会让订单状态
            // （"失败：执行未完成"）与提交账本互相矛盾。
            // 交付已成立 → 终态是 Delivered；清理残留作为可观测的异常单独记录。
            Emit(new ExecutionEvent(
                ExecutionEventKind.Failed,
                "交付已完成并提交，但交付后的锁定/预留清理后置条件未通过。",
                0,
                0,
                Cost: 0,
                StepStatus: "DeliveryCleanupMismatch",
                CanRetry: false,
                StepChecks: deliveryChecks,
                CommitId: RequireCommittedId(TransitionKind.ExecutionDeliver, executionId,
                    fact => fact is ExecutionDeliveredFact deliveredFact && deliveredFact.ExecutionId == executionId)));
        }
        return _state;
    }
}

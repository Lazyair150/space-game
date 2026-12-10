using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Core.Solving;

/// <summary>
/// 订单实现**过程**：直接用模型计划里的动作驱动世界。
/// 它不是世界里的实体；世界只看到锁/预留/队列项，私有延续与事件日志在过程里。
/// 动作只有放闸与工作台操作；锁定、交付、中止都从这些动作派生，
/// 不再经过 recipe / gate plan 这一层派生抽象。见 09-求解器与执行器。
/// </summary>
public sealed class Execution
{
    private readonly World _world;
    private readonly OrderDemand _order;
    private readonly ModelWorld _model;
    private readonly ModelPlan _plan;
    private readonly ModelFeasibilityPath _rulePath;
    private readonly ExecutionResourceBindings _resources;
    private IReadOnlyList<Jar> _locked => _resources.Locked;
    private IReadOnlyList<(Zone Zone, LiquidMark Type, int Count)> _plannedReservations => _resources.PlannedReservations;
    private IReadOnlyList<LiquidReservationChange> _terminalReservationChanges => _resources.TerminalReservationChanges;
    private IReadOnlyList<JarLockChange> _terminalJarLockChanges => _resources.TerminalJarLockChanges;
    private IReadOnlyList<QueueCancellationChange> _terminalQueueCancellationChanges = Array.Empty<QueueCancellationChange>();
    // 预留数量只由 Zone 按 ExecutionId 记账；Execution 不复制数量，避免双账本漂移。
    private readonly IReadOnlyList<ModelStage> _stages;
    private int _stageIndex;
    private bool _stageOk = true;
    private readonly List<ExecutionStepCheck> _stageChecks = [];
    private readonly ExecutionEventStream _eventStream;
    private ExecutionState _state;
    private int? _executionId;
    private int _delivered;
    private int _stepCount;
    private int _actualCost;
    private int _nextAction;
    private WorkbenchAction? _pendingOperation;
    private Jar? _pendingSource;
    private WorkbenchOperation? _pendingWorkbenchOperation;

    private Execution(
        World world,
        OrderDemand order,
        ModelWorld model,
        ModelPlan plan,
        ModelFeasibilityPath rulePath,
        Action<ExecutionEvent>? onEvent)
    {
        _world = world;
        _order = order;
        _model = model;
        _plan = plan;
        _rulePath = rulePath;
        _resources = new ExecutionResourceBindings(world, model, plan, rulePath);
        _stages = ModelStages.Build(model, plan.Actions);
        _eventStream = new ExecutionEventStream(world, onEvent);
        _state = ExecutionState.Created;
    }

    public static Execution Create(World world, OrderDemand order, Action<ExecutionEvent>? onEvent = null)
    {
        var execution = PrepareForStart(world, order, onEvent);
        execution.Lock();
        return execution;
    }

    /// <summary>
    /// 使用监视器已经选中的规则路径启动执行。路径会按当前规则配置与资源状态复核，
    /// 不允许使用过期或当前已不满足的路径。
    /// </summary>
    public static Execution CreateFromPath(
        World world,
        OrderDemand order,
        ModelFeasibilityPath selectedPath,
        Action<ExecutionEvent>? onEvent = null)
    {
        ArgumentNullException.ThrowIfNull(selectedPath);
        var execution = PrepareForStart(world, order, onEvent, selectedPath);
        execution.Lock();
        return execution;
    }

    /// <summary>
    /// 构造尚未锁定资源的执行候选，并完成与启动相同的只读预检。
    /// 本方法只修改候选 Execution 的局部映射/预留计划，不写入 World。
    /// Runtime 可用它生成只读预览；正式启动必须在预检后调用 Lock。
    /// </summary>
    internal static Execution PrepareForStart(
        World world,
        OrderDemand order,
        Action<ExecutionEvent>? onEvent = null,
        ModelFeasibilityPath? selectedPath = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);

        if (world.Main.Workbench is null)
        {
            throw new InvalidOperationException("订单不可行：主工作台槽位为空，A/B 路线都不可行。");
        }

        if (order.Type == OrderType.B && world.Secondary.Workbench is null)
        {
            throw new InvalidOperationException("订单不可行：从工作台槽位为空，B 路线不可行。");
        }

        var currentRuleSpace = ModelPlanner.BuildRuleSpace(world, order);
        ModelFeasibilityPath? rulePath;
        if (selectedPath is not null)
        {
            // Monitor 已经在规则空间中选出具体路径。执行器只复核路径本身，
            // 不再重新枚举全部规则路径，也不要求该路径出现在枚举上限之前。
            if (selectedPath.Jars.Any(jar => jar.IsHelper && jar.SourceType.Shape.Id == 0) ||
                !currentRuleSpace.ContainsPath(selectedPath) ||
                !selectedPath.MatchesOrder(order) ||
                !selectedPath.Matches(world))
            {
                throw new InvalidOperationException(
                    "监视器选中的规则路径不属于当前工作台规则、包含未绑定的辅助 Jar 类型、与订单不一致，或当前资源已不再满足该路径。");
            }

            rulePath = selectedPath;
        }
        else
        {
            // 直接启动也使用因子化规则空间；旧 Solve 仅保留为诊断/对照接口。
            rulePath = ModelPlanner.FindBestMatchingPath(world, order, currentRuleSpace);
            if (rulePath is null)
            {
                throw new InvalidOperationException(
                    currentRuleSpace.Rejection ??
                    "订单当前不可执行：当前库存无法满足因子化规则空间中的任何组合。");
            }
        }

        var model = ModelWorld.From(world, order);
        var plan = rulePath.BuildPlan(model, world);
        var execution = new Execution(world, order, model, plan, rulePath, onEvent);
        execution._resources.PlanInitialJars();
        execution._resources.LinkOperationTargets();
        execution._resources.PlanLiquidReservations();

        return execution;
    }

    public ExecutionState State => _state;

    public ModelPlan Plan => _plan;

    /// <summary>本次执行所消费的规则路径；它是执行计划的规则来源。</summary>
    public ModelFeasibilityPath RulePath => _rulePath;

    /// <summary>只读预览使用的模型路线；模型不持有宿主可变对象。</summary>
    internal ModelWorld PreviewModel => _model;

    /// <summary>只读预检选中的初始 Jar；不会给 Jar 写入 ExecutionId。</summary>
    internal IReadOnlyList<(Zone Zone, JarType Type)> PreviewLockedJars =>
        Array.AsReadOnly(_locked.Select(jar => (Zone: _world.ZoneOf(jar), Type: jar.Type)).ToArray());

    /// <summary>只读预检计算出的启动时液体预留需求；尚未真正预留。</summary>
    internal IReadOnlyList<(Zone Zone, LiquidMark Type, int Count)> PreviewLiquidReservations =>
        Array.AsReadOnly(_plannedReservations.ToArray());

    public IReadOnlyList<ExecutionEvent> Events => _eventStream.Events;

    /// <summary>观察回调抛出的异常；记录异常但不允许观察者中断领域清理。</summary>
    public IReadOnlyList<Exception> ObserverErrors => _eventStream.ObserverErrors;

    /// <summary>成功推进的计划步数；失败/阻塞的 Step 不计数。</summary>
    public int StepCount => _stepCount;

    /// <summary>本执行已经记录的局部事件数；不是世界全局事件序号。</summary>
    public int EventCount => _eventStream.Count;

    /// <summary>
    /// 本执行到当前为止实际发生的事件代价合计（已发生事件的 <see cref="ExecutionEvent.Cost"/> 累加）。
    /// 这是执行事实，与计划给出的预测代价是两套口径：预测可能因世界变数与实际分叉，
    /// 宿主展示时必须分别标注「预计」与「实际」，不得互相冒充（ADR-0008 V8）。
    /// </summary>
    public int ActualCost => _actualCost;

    public IReadOnlyList<Jar> LockedJars => _resources.Locked;

    public int? ExecutionId => _executionId;

    internal Zone? PendingWorkbenchZone =>
        _pendingOperation is null ? null : ZoneByIndex(_pendingOperation.Zone);

    public int DeliveredJars => _delivered;

    public int TotalJars => _order.TotalJars;

    /// <summary>当前阶段下标；等于阶段数表示计划动作已走完、剩下交付。</summary>
    public int StageIndex => _stageIndex;

    /// <summary>当前阶段的名称；动作走完为“完成”。</summary>
    public string StageName => _stageIndex < _stages.Count ? _stages[_stageIndex].Name : "完成";

    /// <summary>最近一次阶段检查是否通过。</summary>
    public bool StageOk => _stageOk;

    public ExecutionState Run()
    {
        EnsureNotObserving();
        while (!IsTerminal)
        {
            if (Step())
            {
                continue;
            }

            if (_state == ExecutionState.WaitingBench && TryExecuteOwnHead())
            {
                continue;
            }

            break;
        }

        return _state;
    }

    /// <summary>
    /// 单执行便利：如果队首就是本实例的待执行操作，让工作台队列执行它。
    /// 多执行时由 <see cref="WorldScheduler"/> 推进工作台队列；本方法不替别人执行。
    /// </summary>
    private bool TryExecuteOwnHead()
    {
        if (_pendingOperation is null || _pendingSource is null)
        {
            return false;
        }

        var zone = ZoneByIndex(_pendingOperation.Zone);
        var queue = zone.Workbench?.OperationQueue;
        if (queue is null)
        {
            return false;
        }

        var head = queue.Head;
        if (head is null || head.ExecutionId != _executionId || !ReferenceEquals(head.Jar, _pendingSource))
        {
            return false;
        }

        WorkbenchHeadResult? appliedResult = null;
        var transition = _world.RunTransition(
            TransitionKind.QueueExecute,
            _executionId,
            scope =>
            {
                appliedResult = _world.ExecuteWorkbenchQueueHead(zone, scope);
                return WorldCommandResult.Success();
            });
        if (transition.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted)
        {
            FailAfterFault(
                transition.Message ?? "工作台队首执行提交故障。",
                jarChanges: ExecutionWorkbenchEventProjector.BuildWorkbenchJarChanges(zone, appliedResult),
                liquidReservationChanges: ExecutionWorkbenchEventProjector.BuildWorkbenchReservationChanges(zone, appliedResult),
                queueResultProduced: ExecutionWorkbenchEventProjector.ToQueueResultProduction(appliedResult));
        }

        return transition.Accepted;
    }

    /// <summary>
    /// 推进一次执行动作或处理一次待完成操作。一次调用可能登记工作台等待、
    /// 消费队列结果、执行一个可含多个基本转移的 Partial 路径事件，或完成交付；
    /// 因此 Step 不等同于 Primitive Transition，也不保证每次调用都产生观察事件。
    /// PhaseAdvance 不产生世界事件，直接跳过。
    /// </summary>
    public bool Step()
    {
        if (IsTerminal)
        {
            return false;
        }

        EnsureNotObserving();

        if (_pendingOperation is not null)
        {
            var completed = StepOperation(_pendingOperation);
            if (completed && !IsTerminal)
            {
                // 工作台操作只有在结果被取回并通过后置条件后，才推进动作游标。
                _nextAction++;
                _stageIndex++;
                _stepCount++;
            }

            return completed;
        }

        while (_nextAction < _plan.Actions.Count && _plan.Actions[_nextAction] is PhaseAdvanceAction)
        {
            _nextAction++;
        }

        if (_nextAction >= _plan.Actions.Count)
        {
            Deliver();
            return false;
        }

        // 阶段只作为预测与实际轨迹的对照读数，不再裁决执行是否继续。
        var stageObservation = EvaluateStage(_stageIndex);
        _stageOk = stageObservation.Satisfied;
        _stageChecks.Clear();
        var stageActual = stageObservation.Satisfied
            ? "阶段预测条件当前满足"
            : string.Join("；", stageObservation.Problems);
        _stageChecks.Add(new ExecutionStepCheck(
            "Observation", "CurrentStageSatisfied", stageObservation.Satisfied,
            stageObservation.Name, stageActual,
            stageObservation.Satisfied ? null : stageActual));

        // 读取当前动作但不预先推进游标。工作台动作可能进入 WaitingBench，
        // 只有收到成功结果并验证后置条件后才提交游标推进。
        var action = _plan.Actions[_nextAction];
        var advanced = action switch
        {
            GateAction gate => StepGate(gate),
            WorkbenchAction operation => StepOperation(operation),
            _ => Fail($"未知的模型动作：{action.GetType().Name}"),
        };

        if (advanced && !IsTerminal)
        {
            _nextAction++;
            _stageIndex++;
            _stepCount++;
        }

        return advanced;
    }

    private bool StepGate(GateAction gate)
    {
        _state = ExecutionState.Gate;
        if (!GateTransfer(gate))
        {
            return false;
        }

        if (IsTerminal)
        {
            return false;
        }

        _state = ExecutionState.Ready;
        return true;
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
        WorkbenchHeadResult? result = null;
        var transition = _world.RunTransition(
            TransitionKind.WorkbenchOperation,
            executionId,
            scope =>
            {
                var applied = _world.ApplyWorkbenchOperation(
                    zone,
                    new WorkbenchQueueEntry(executionId, operation, source),
                    scope);
                result = applied;
                return applied.Executed
                    ? WorldCommandResult.Success()
                    : WorldCommandResult.Reject(
                        WorldCommandRejection.InvalidState,
                        applied.FailureReason ?? "工作台操作失败。");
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
                _pendingOperation = null;
                _pendingSource = null;
                _pendingWorkbenchOperation = null;
                var cleanup = ExecutionTerminalCleanup.Apply(_world, _resources, _executionId, scope);
                _terminalQueueCancellationChanges = cleanup.QueueChanges;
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
                    ledger.Register(new BusinessIntent(
                        BusinessIntentKind.ExecutionLock, "ExecutionLock", ["ExecutionBound"]));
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
                                stamp.Jar.ExecutionId = stamp.ExecutionId;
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
                    ledger.AddFactDraft(new FactDraft(nameof(ExecutionBoundFact), bound));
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

    /// <summary>
    /// 将一个 GateAction 委托给放闸领域处理器；Execution 只处理过程状态和事件发布。
    /// </summary>
    private bool GateTransfer(GateAction gate)
    {
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        var result = ExecutionGateActionProcessor.Execute(
            _world,
            _model,
            gate,
            executionId,
            _resources,
            _stageChecks);

        if (result.Outcome == GateActionOutcome.Skipped)
        {
            return SkipAction(result.Reason ?? $"闸门 {gate.From}→{gate.To} 未发生转移。", result.StepChecks);
        }

        EmitGate(
            gate,
            result.Source!,
            result.Target!,
            result.SourceReservedConsumed,
            result.RequestedJarCount,
            result.AcceptedJarCount,
            result.Moves,
            result.LiquidMoved,
            result.Partial,
            result.StopReason,
            result.StepChecks,
            result.StepStatus,
            result.CommitId);

        if (result.Outcome == GateActionOutcome.CommitFaulted)
        {
            return FailAfterFault(result.Reason ?? $"闸门 {gate.From}→{gate.To} 提交故障。", result.StepChecks);
        }

        return true;
    }

    private void EmitGate(
        GateAction gate,
        Zone source,
        Zone target,
        int sourceReservedConsumed,
        int requestedJarCount,
        int acceptedJarCount,
        List<JarMove> moves,
        int liquidMoved,
        bool partial,
        string? stopReason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        string? stepStatus = "Succeeded",
        long? commitId = null)
    {
        Emit(ExecutionGateEventProjector.Build(
            gate, source, target, _executionId,
            sourceReservedConsumed, requestedJarCount, acceptedJarCount,
            moves, liquidMoved, partial, stopReason, stepChecks, stepStatus, commitId));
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
        return _pendingOperation is null
            ? EnqueueWorkbenchOperation(operation, zone, queue, stepChecks)
            : ConsumeWorkbenchOperationResult();
    }    private bool EnqueueWorkbenchOperation(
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
    }    private bool ConsumeWorkbenchOperationResult()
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
            _stageChecks);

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
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.Deliver,
                    "ExecutionDeliver",
                    [
                        "ExecutionDelivered",
                        "AttemptSucceeded",
                        "OrderFulfilled",
                    ]));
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
                ledger.AddFactDraft(new FactDraft(nameof(ExecutionDeliveredFact), deliveredFact));
                ledger.AddFactDraft(new FactDraft(nameof(AttemptSucceededFact), succeededFact));
                ledger.AddFactDraft(new FactDraft(nameof(OrderFulfilledFact), fulfilledFact));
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
            _state = ExecutionState.Failed;
            Emit(new ExecutionEvent(
                ExecutionEventKind.Failed,
                "交付事实已提交，但交付后的锁定/预留清理后置条件未通过。",
                0,
                0,
                Cost: 0,
                StepStatus: "Failed",
                CanRetry: false,
                StepChecks: deliveryChecks,
                CommitId: RequireCommittedId(TransitionKind.ExecutionDeliver, executionId,
                    fact => fact is ExecutionDeliveredFact deliveredFact && deliveredFact.ExecutionId == executionId)));
            return _state;
        }
        return _state;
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
        var reservationChanges = new List<LiquidReservationChange>();
        if (liquidReservationChanges is not null)
        {
            reservationChanges.AddRange(liquidReservationChanges);
        }

        if (_terminalReservationChanges.Count > 0)
        {
            reservationChanges.AddRange(_terminalReservationChanges);
        }

        Emit(new ExecutionEvent(
            ExecutionEventKind.Faulted,
            reason,
            0,
            0,
            JarChanges: jarChanges,
            Cost: 0,
            StepStatus: "Faulted",
            CanRetry: false,
            LiquidReservationChanges: reservationChanges.Count == 0 ? null : reservationChanges.ToArray(),
            JarLockChanges: _terminalJarLockChanges.Count == 0 ? null : _terminalJarLockChanges.ToArray(),
            QueueCancellationChanges: _terminalQueueCancellationChanges.Count == 0 ? null : _terminalQueueCancellationChanges.ToArray(),
            QueueResultConsumed: queueResultConsumed,
            QueueResultProduced: queueResultProduced,
            StepChecks: stepChecks,
            CommitId: LatestFaultCommitId(_executionId)));
    }

    private void RecordSkipped(
        string reason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        QueueResultConsumption? queueResultConsumed = null,
        QueueResultProduction? queueResultProduced = null)
    {
        _state = ExecutionState.Ready;
        Emit(new ExecutionEvent(
            ExecutionEventKind.ActionSkipped,
            reason,
            0,
            0,
            Cost: 0,
            StepStatus: "Skipped",
            CanRetry: false,
            StepChecks: stepChecks,
            QueueResultConsumed: queueResultConsumed,
            QueueResultProduced: queueResultProduced,
            CommitId: queueResultConsumed?.CommitId));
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

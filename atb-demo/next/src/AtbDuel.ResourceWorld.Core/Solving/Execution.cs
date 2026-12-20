using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 订单实现**过程**：直接用模型计划里的动作驱动世界。
/// 它不是世界里的实体；世界只看到锁/预留/队列项，私有延续与事件日志在过程里。
/// 动作只有放闸与工作台操作；锁定、交付、中止都从这些动作派生，
/// 不引入额外的派生抽象层。
/// </summary>
internal sealed partial class Execution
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
    private PendingGate? _pendingGate;

    internal Execution(
        World world,
        OrderDemand order,
        ModelWorld model,
        ModelPlan plan,
        ModelFeasibilityPath rulePath,
        ExecutionResourceBindings resources,
        Action<ExecutionEvent>? onEvent)
    {
        _world = world;
        _order = order;
        _model = model;
        _plan = plan;
        _rulePath = rulePath;
        _resources = resources;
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
    /// 委托 <see cref="OrderPlanPreview"/> 承载只读规划结果，本方法保留供既有只读测试使用。
    /// </summary>
    internal static Execution PrepareForStart(
        World world,
        OrderDemand order,
        Action<ExecutionEvent>? onEvent = null,
        ModelFeasibilityPath? selectedPath = null) =>
        OrderPlanPreview.Prepare(world, order, selectedPath).CreateExecution(onEvent);

    public ExecutionState State => _state;

    public ModelPlan Plan => _plan;

    /// <summary>本次执行所消费的规则路径；它是执行计划的规则来源。</summary>
    public ModelFeasibilityPath RulePath => _rulePath;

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

    /// <summary>本执行是否有一道已登记、结果尚未取回的放闸。</summary>
    internal bool HasPendingGate => _pendingGate is not null;

    /// <summary>待完成放闸占用的区边界；没有待完成放闸时为 null。</summary>
    internal MovementBoundary? PendingGateBoundary => _pendingGate?.Boundary;

    /// <summary>待完成放闸的登记号；没有待完成放闸时为 null。</summary>
    internal long? PendingGateRegistrationId => _pendingGate?.RegistrationId;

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

            if (_state == ExecutionState.Gate && TryProcessOwnMovement())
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
    /// 单执行便利：如果本执行登记的放闸正是该边界通道的队首，让世界处理它。
    /// 多执行时由 <see cref="WorldScheduler"/> 推进通道；本方法不替别人处理，也不插队——
    /// 队首不是自己的登记时返回 false，放闸继续排队。
    /// </summary>
    private bool TryProcessOwnMovement()
    {
        if (_pendingGate is null)
        {
            return false;
        }

        var channel = _world.MovementChannelFor(_pendingGate.Boundary);
        var head = channel.Head;
        if (head is null || head.RegistrationId != _pendingGate.RegistrationId)
        {
            return false;
        }

        return _world.ProcessMovementChannelHead(_pendingGate.Boundary) is not null;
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
                scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.QueueExecute).ToIntent());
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

        if (_pendingGate is not null)
        {
            // 放闸已登记：本次调用只尝试取回结果。登记与处理之间世界按登记顺序推进，
            // 结果尚未产生时保持 Gate 状态等待下一轮。
            var gateCompleted = ConsumePendingGate();
            if (gateCompleted && !IsTerminal)
            {
                _nextAction++;
                _stageIndex++;
                _stepCount++;
            }

            return gateCompleted;
        }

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

}

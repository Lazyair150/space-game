using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Core.Solving;

/// <summary>执行事务的状态。</summary>
public enum ExecutionState
{
    Created,
    Locked,
    Ready,
    WaitingBench,
    Operating,
    Gate,
    Delivered,
    Aborted,
    Failed,
    Faulted,
}

/// <summary>执行事务产生的可观察事件。</summary>
public enum ExecutionEventKind
{
    Locked,
    GateOpened,
    OperationApplied,
    Delivered,
    Aborted,
    Failed,
    OperationWaiting,
    ActionSkipped,
    Faulted,
}

/// <summary>一次计划动作的结构化检查结果；描述字段只供展示，Code 才是稳定机器标识。</summary>
public sealed record ExecutionStepCheck(
    string Phase,
    string Code,
    bool Passed,
    string Expected,
    string Actual,
    string? FailureReason = null);

/// <summary>一只 jar 在一次放闸中的位置变化；源/目的是放闸前后的列表下标。</summary>
public sealed record JarMove(Jar Jar, JarType Type, int SourceIndex, int TargetIndex);

/// <summary>一只 jar 在工作台被改写；槽位不变。</summary>
public sealed record JarChange(Jar Jar, string Zone, int SlotIndex, JarType Before, JarType After);

/// <summary>散装液在一次放闸中的变化。</summary>
public sealed record LiquidMove(LiquidMark Type, int Moved, int Remaining);

/// <summary>一次路径事件中 Jar 载荷的请求、成功移动与剩余数量。</summary>
public sealed record JarTransferSummary(int Requested, int Moved, int Remaining);
public sealed record LiquidReservationChange(Zone Zone, LiquidMark Type, int Reserved, int Consumed, int Released, int Remaining);
/// <summary>一只 Jar 的执行锁状态变化；ExecutionId 为空表示当前未被执行锁定。</summary>
public sealed record JarLockChange(Jar Jar, string Zone, int? PreviousExecutionId, int? ExecutionId);
/// <summary>一次终态清理中取消的工作台队列项与丢弃的待消费结果。</summary>
public sealed record QueueEntryCancellation(int ExecutionId, JarId JarId, WorkbenchOperation Operation);
public sealed record QueueEntryEnqueue(int ExecutionId, JarId JarId, WorkbenchOperation Operation, int Position);
public sealed record PendingWorkbenchResultDiscard(
    int ExecutionId, JarId JarId, WorkbenchOperation Operation, bool Executed, string? FailureReason, long? ProducedCommitId = null);
public sealed record QueueResultProduction(
    int ExecutionId, JarId JarId, WorkbenchOperation Operation,
    bool Executed, string? FailureReason, JarType? Before, JarType? After, int ReservedLiquidConsumed, long? CommitId = null);
public sealed record QueueResultConsumption(int ExecutionId, JarId JarId, WorkbenchOperation Operation, long? CommitId = null);
public sealed record QueueCancellationChange(
    string Zone,
    int CancelledEntries,
    int DiscardedResults,
    IReadOnlyList<QueueEntryCancellation>? CancelledItems = null,
    IReadOnlyList<PendingWorkbenchResultDiscard>? DiscardedResultItems = null);

/// <summary>一条执行事件；描述是给人看的，数值是给断言用的。</summary>
public sealed record ExecutionEvent(
    ExecutionEventKind Kind,
    string Description,
    int JarCount,
    int LiquidCount,
    string? FromZone = null,
    string? ToZone = null,
    IReadOnlyList<Jar>? Jars = null,
    IReadOnlyList<JarMove>? JarMoves = null,
    IReadOnlyList<JarChange>? JarChanges = null,
    LiquidMove? Liquid = null,
    int Cost = 1,
    int Sequence = 0,
    int SchemaVersion = 0,
    int? ExecutionId = null,
    int StageIndex = 0,
    JarTransferSummary? JarTransfer = null,
    IReadOnlyList<LiquidReservationChange>? LiquidReservationChanges = null,
    int ActionIndex = 0,
    int ActionCount = 0,
    string? ActionDescription = null,
    string? StepStatus = null,
    bool CanRetry = false,
    IReadOnlyList<ExecutionStepCheck>? StepChecks = null,
    IReadOnlyList<JarLockChange>? JarLockChanges = null,
    IReadOnlyList<QueueCancellationChange>? QueueCancellationChanges = null,
    QueueResultConsumption? QueueResultConsumed = null,
    QueueResultProduction? QueueResultProduced = null,
    QueueEntryEnqueue? QueueEntryEnqueued = null,
    long? CommitId = null);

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
    private readonly List<Jar> _locked;
    private readonly ReadOnlyCollection<Jar> _lockedView;
    private readonly Dictionary<ModelJar, List<Jar>> _map;
    private readonly Dictionary<ModelJarLineage, Jar> _lineageJars =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ModelJarLineage> _linkedLineages =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Jar> _operated;
    private readonly List<(Zone Zone, LiquidMark Type, int Count)> _plannedReservations = [];
    private readonly List<LiquidReservationChange> _terminalReservationChanges = [];
    private readonly List<JarLockChange> _terminalJarLockChanges = [];
    private readonly List<QueueCancellationChange> _terminalQueueCancellationChanges = [];
    // 预留数量只由 Zone 按 ExecutionId 记账；Execution 不复制数量，避免双账本漂移。
    private readonly IReadOnlyList<ModelStage> _stages;
    private int _stageIndex;
    private bool _stageOk = true;
    private readonly List<ExecutionEvent> _events;
    private readonly ReadOnlyCollection<ExecutionEvent> _eventsView;
    private readonly List<ExecutionStepCheck> _stageChecks = [];
    private readonly List<Exception> _observerErrors = [];
    private readonly ReadOnlyCollection<Exception> _observerErrorsView;
    private readonly Action<ExecutionEvent>? _onEvent;
    private ExecutionState _state;
    private int? _executionId;
    private int _delivered;
    private int _stepCount;
    private int _actualCost;
    private bool _notifying;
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
        _locked = new List<Jar>();
        _lockedView = _locked.AsReadOnly();
        _map = new Dictionary<ModelJar, List<Jar>>();
        _operated = new HashSet<Jar>(ReferenceEqualityComparer.Instance);
        _stages = ModelStages.Build(model, plan.Actions);
        _events = new List<ExecutionEvent>();
        _eventsView = _events.AsReadOnly();
        _observerErrorsView = _observerErrors.AsReadOnly();
        _onEvent = onEvent;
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
        execution.PlanLockInitialJars();
        execution.LinkOperationTargets();
        execution.PlanLiquidReservations();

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

    public IReadOnlyList<ExecutionEvent> Events => _eventsView;

    /// <summary>观察回调抛出的异常；记录异常但不允许观察者中断领域清理。</summary>
    public IReadOnlyList<Exception> ObserverErrors => _observerErrorsView;

    /// <summary>成功推进的计划步数；失败/阻塞的 Step 不计数。</summary>
    public int StepCount => _stepCount;

    /// <summary>本执行已经记录的局部事件数；不是世界全局事件序号。</summary>
    public int EventCount => _events.Count;

    /// <summary>
    /// 本执行到当前为止实际发生的事件代价合计（已发生事件的 <see cref="ExecutionEvent.Cost"/> 累加）。
    /// 这是执行事实，与计划给出的预测代价是两套口径：预测可能因世界变数与实际分叉，
    /// 宿主展示时必须分别标注「预计」与「实际」，不得互相冒充（ADR-0008 V8）。
    /// </summary>
    public int ActualCost => _actualCost;

    public IReadOnlyList<Jar> LockedJars => _lockedView;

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
                jarChanges: BuildWorkbenchJarChanges(zone, appliedResult),
                liquidReservationChanges: BuildWorkbenchReservationChanges(zone, appliedResult),
                queueResultProduced: ToQueueResultProduction(appliedResult));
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

        if (_operated.Contains(source))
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
                    jarChanges: BuildWorkbenchJarChanges(zone, result),
                    liquidReservationChanges: BuildWorkbenchReservationChanges(zone, result));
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
        _operated.Add(source);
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
                var cancelled = CancelQueuedOperations();
                if (cancelled.Count > 0)
                {
                    scope.AddFact(new QueueCancelledFact(_executionId!.Value, cancelled));
                }

                ReleaseLocked(scope);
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

    private List<QueueCancellation> CancelQueuedOperations()
    {
        if (_executionId is not { } id)
        {
            return [];
        }

        var cancelled = new List<QueueCancellation>();
        foreach (var zone in new[] { _world.Main, _world.Secondary })
        {
            var queue = zone.Workbench?.OperationQueue;
            if (queue is null)
            {
                continue;
            }

            var cancellation = queue.CancelExecutionDetailed(id);
            var cancelledEntries = cancellation.CancelledEntries;
            var discardedResults = cancellation.DiscardedResults;
            if (cancelledEntries.Count > 0 || discardedResults.Count > 0)
            {
                cancelled.Add(new QueueCancellation(
                    zone.Name,
                    cancelledEntries.Count,
                    discardedResults.Count,
                    cancellation.CancelledEntryIdentities,
                    cancellation.DiscardedResultIdentities));
                _terminalQueueCancellationChanges.Add(new QueueCancellationChange(
                    zone.Name,
                    cancelledEntries.Count,
                    discardedResults.Count,
                    Array.AsReadOnly(cancellation.CancelledEntryIdentities.Select(entry =>
                        new QueueEntryCancellation(entry.ExecutionId, entry.JarId, entry.Operation)).ToArray()),
                    Array.AsReadOnly(cancellation.DiscardedResultIdentities.Select(result =>
                        new PendingWorkbenchResultDiscard(
                            result.ExecutionId, result.JarId, result.Operation,
                            result.Executed, result.FailureReason, result.ProducedCommitId)).ToArray())));
            }
        }

        return cancelled;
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

        var stage = _stages[index];
        var problems = new List<string>();
        foreach (var requirement in stage.Requirements)
        {
            var zone = ZoneByIndex(requirement.Zone);
            if (requirement.JarType is not null)
            {
                var usable = zone.Jars.Count(jar =>
                    (jar.ExecutionId is null || jar.ExecutionId == _executionId) &&
                    jar.Type == requirement.JarType &&
                    _operated.Contains(jar) == requirement.Operated);
                if (usable < requirement.JarCount)
                {
                    problems.Add(
                        $"{zone.Name} 需要 {requirement.JarType}{(requirement.Operated ? "（已操作）" : "（未操作）")}" +
                        $"×{requirement.JarCount}，可用 {usable}");
                }
            }
            else
            {
                // 按液性分账：多液种资源区的 StoredLiquidType 返回 Empty，不能作为判断依据。
                var own = _executionId is { } id ? zone.ReservedLiquidCountFor(id, requirement.LiquidType) : 0;
                var stored = zone.LiquidCount(requirement.LiquidType);
                var available = zone.AvailableLiquidCountFor(requirement.LiquidType) + own;
                if (stored < requirement.LiquidCount || available < requirement.LiquidCount)
                {
                    problems.Add(
                        $"{zone.Name} 需要 {requirement.LiquidType}×{requirement.LiquidCount}" +
                        $"（该液性总量 {stored}，可用 {available}）");
                }
            }
        }

        return new StageCheckResult(index, stage.Name, problems.Count == 0, problems);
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
                        BusinessIntentKind.ExecutionLock, "ExecutionLock", [nameof(ExecutionBoundFact)]));
                    ledger.Freeze();
                    ledger.SetPlannedExecutionId(executionId);
                    ledger.AddExpansion(BuildLockExpansion(executionId));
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

                    MarkLockedZones(scope);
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
        _plannedReservations.Clear();
    }

    /// <summary>Lock 的 Check 结果：编号分配、jar 戳记与液体预留的冻结操作列表。</summary>
    private ExpansionResult BuildLockExpansion(int executionId)
    {
        var ops = new List<PrimitiveOp> { new AssignExecutionIdOp(executionId) };
        ops.AddRange(_locked.Select(jar => new ExecutionStampOp(jar, executionId)));
        ops.AddRange(_plannedReservations.Select(reservation =>
            new LiquidReserveOp(reservation.Zone, reservation.Type, reservation.Count, executionId)));

        return new ExpansionResult(
            ops,
            [new FactCandidate(nameof(ExecutionBoundFact), null)],
            Partial: false,
            StopReason.None,
            [
                new ReadDependency(DependencyKind.ZoneJarCount, "locked-jars", _locked.Count),
                new ReadDependency(DependencyKind.ZoneLiquidCount, "planned-reservations", _plannedReservations.Count),
            ]);
    }

    /// <summary>
    /// 计划里初始就存在的 jar 按模型初始标记锁定；被操作后产生的新类型
    /// 由 LinkOperationTargets 关联到同一只真实 jar，不额外锁新的。
    /// </summary>
    private void PlanLockInitialJars()
    {
        // 只锁规则路径明确要求的初始来源 Jar；同类型但不属于该路径的库存不应被占用。
        foreach (var group in _rulePath.Jars.GroupBy(jar => (jar.SourceZone, jar.SourceType)))
        {
            var zone = ZoneByIndex(group.Key.SourceZone);
            var key = new ModelJar(group.Key.SourceType, Operated: false);
            var required = group.Count();
            var selected = zone.Jars
                .Where(jar => jar.ExecutionId is null && jar.Type == group.Key.SourceType)
                .Take(required)
                .ToArray();

            if (selected.Length != required)
            {
                throw new InvalidOperationException(
                    $"规则路径需要 {required} 只 {key}（{zone.Name}），当前只有 {selected.Length} 只可用。");
            }

            if (!_map.TryGetValue(key, out var mapped))
            {
                mapped = new List<Jar>();
                _map[key] = mapped;
            }

            var lineages = group.ToArray();
            for (var index = 0; index < lineages.Length; index++)
            {
                var jar = selected[index];
                _locked.Add(jar);
                mapped.Add(jar);
                _lineageJars.Add(lineages[index], jar);
            }
        }
    }

    /// <summary>
    /// 只读预检：按提交时的同一顺序计算每个区需要预留的液体份额，并验证类型
    /// 与可用量。此时不写世界、不分配执行编号；任何失败都发生在首次写入之前。
    /// </summary>
    private void PlanLiquidReservations()
    {
        _plannedReservations.Clear();
        // 预留按 (区, 液性) 分账：资源区可同时持有 Yin/Yang，不能用单液种总量判断。
        var remaining = new Dictionary<(Zone Zone, LiquidMark Type), int>();

        int Available(Zone zone, LiquidMark type) =>
            remaining.TryGetValue((zone, type), out var value) ? value : zone.AvailableLiquidCountFor(type);

        void Take(Zone zone, LiquidMark type, int amount) =>
            remaining[(zone, type)] = Available(zone, type) - amount;

        // 预留所有闸门在源区已经可用的散装液；后续闸门依赖前面闸门搬来的液体，
        // 在 GateTransfer 成功到达目的区后再补预留（预留跟随液体跨区）。
        foreach (var gate in _plan.Actions
                     .OfType<GateAction>()
                     .Where(gate => gate.LiquidCount > 0))
        {
            var source = ZoneByIndex(_model.Route[gate.GateIndex].FromZone);
            var amount = Math.Min(gate.LiquidCount, Available(source, gate.LiquidType));
            if (amount <= 0)
            {
                // 这份液可能由更早的闸门搬入，届时在到达后补预留。
                continue;
            }

            _plannedReservations.Add((source, gate.LiquidType, amount));
            Take(source, gate.LiquidType, amount);
        }

        foreach (var group in _plan.Actions
                     .OfType<WorkbenchAction>()
                     .Where(operation => operation.LiquidCost > 0)
                     .GroupBy(operation => operation.Zone))
        {
            var zone = ZoneByIndex(group.Key);
            var liquidType = zone.LiquidStocks.Count == 1
                ? zone.LiquidStocks.Keys.Single()
                : zone.StoredLiquidType;
            var amount = Math.Min(group.Sum(operation => operation.LiquidCost), Available(zone, liquidType));
            if (amount <= 0)
            {
                continue;
            }

            if (liquidType == LiquidMark.Empty)
            {
                throw new InvalidOperationException(
                    $"执行需要预留 {amount} 份工作台存量液（{zone.Name}），但该区没有存量液。");
            }

            _plannedReservations.Add((zone, liquidType, amount));
            Take(zone, liquidType, amount);
        }
    }

    private void CaptureAndReleaseLiquidReservations(WorldTransitionScope? scope = null)
    {
        if (_executionId is not { } id) return;
        foreach (var zone in new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order })
        {
            var details = zone.LiquidReservationDetailsSnapshot()
                .Where(pair => pair.Key.ExecutionId == id && pair.Value > 0).ToArray();
            foreach (var detail in details)
                _terminalReservationChanges.Add(new LiquidReservationChange(zone, detail.Key.Type, 0, 0, detail.Value, 0));
            zone.ReleaseAllLiquidReservations(id, scope);
        }
    }

    private void LinkOperationTargets()
    {
        foreach (var operation in _plan.Actions.OfType<WorkbenchAction>())
        {
            var lineage = _rulePath.Operations.FirstOrDefault(candidate =>
                !_linkedLineages.Contains(candidate) &&
                candidate.OperationZone == operation.Zone &&
                candidate.SourceType == operation.Source.Type &&
                candidate.TargetType == operation.Target.Type &&
                candidate.OperationKind == operation.Kind);
            if (lineage is null || !_lineageJars.TryGetValue(lineage, out var source))
            {
                throw new InvalidOperationException(
                    $"操作 {operation.Describe()} 无法关联到规则路径中的初始 Jar。");
            }

            if (!_map.TryGetValue(operation.Target, out var targets))
            {
                targets = new List<Jar>();
                _map[operation.Target] = targets;
            }

            targets.Add(source);
            _linkedLineages.Add(lineage);
        }
    }

    /// <summary>
    /// 一次放闸过程事件：取临时列表，逐只/逐份调用区自己的单件转移；
    /// 观察上只发一个 GateOpened，代价=实际移动件数。放不下/目标失效→失败路线。
    /// </summary>
    private bool GateTransfer(GateAction gate)
    {
        var boundary = _model.Route[gate.GateIndex];
        var stepChecks = new List<ExecutionStepCheck>(_stageChecks);
        if (!TryResolveBoundaryZone(boundary.FromWorkbenchId, boundary.FromZone, out var source, out var sourceFailure))
        {
            stepChecks.Add(new ExecutionStepCheck("Precondition", "SourceBoundaryResolved", false,
                boundary.FromZone.ToString(), sourceFailure ?? "来源区域无法解析", sourceFailure));
            return SkipAction(sourceFailure!, stepChecks);
        }
        stepChecks.Add(new ExecutionStepCheck("Precondition", "SourceBoundaryResolved", true,
            boundary.FromZone.ToString(), source.Name));

        if (!TryResolveBoundaryZone(boundary.ToWorkbenchId, boundary.ToZone, out var target, out var targetFailure))
        {
            stepChecks.Add(new ExecutionStepCheck("Precondition", "TargetBoundaryResolved", false,
                boundary.ToZone.ToString(), targetFailure ?? "目标区域无法解析", targetFailure));
            return SkipAction(targetFailure!, stepChecks);
        }
        stepChecks.Add(new ExecutionStepCheck("Precondition", "TargetBoundaryResolved", true,
            boundary.ToZone.ToString(), target.Name));
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");

        // 候选校验（只读）：载荷中缺少本执行锁定的 jar 时，放闸整体拒绝。
        var requested = new List<Jar>();
        foreach (var (modelJar, count) in gate.Jars)
        {
            if (!_map.TryGetValue(modelJar, out var realJars))
            {
                var reason = $"闸门 {gate.From}→{gate.To} 找不到计划载荷 {modelJar}。";
                stepChecks.Add(new ExecutionStepCheck("Precondition", "PlannedJarMapped", false,
                    modelJar.ToString(), "未映射真实 Jar", reason));
                return SkipAction(reason, stepChecks);
            }

            var inZone = realJars
                .Where(jar => source.Jars.Contains(jar) && !requested.Contains(jar))
                .Take(count)
                .ToList();

            var enoughJars = inZone.Count == count;
            stepChecks.Add(new ExecutionStepCheck("Precondition", "SourceJarCount", enoughJars,
                count.ToString(), inZone.Count.ToString(), enoughJars ? null : "源区缺少计划要求的 Jar"));
            if (!enoughJars)
            {
                return SkipAction(
                    $"闸门 {gate.From}→{gate.To} 需要 {count} 只 {modelJar}，源区只有 {inZone.Count} 只；本次放闸未发生。", stepChecks);
            }

            requested.AddRange(inZone);
        }

        var liquidType = gate.LiquidType;
        var liquidCount = gate.LiquidCount;
        var sourceLiquidBefore = source.LiquidCount(liquidType);
        var targetLiquidBefore = target.LiquidCount(liquidType);
        var sourceReservationBefore = source.ReservedLiquidCountFor(executionId, liquidType);
        var targetReservationBefore = target.ReservedLiquidCountFor(executionId, liquidType);
        var availableLiquid = source.ReservedLiquidCountFor(executionId, liquidType) +
                              source.AvailableLiquidCountFor(liquidType);
        var enoughLiquid = availableLiquid >= liquidCount;
        stepChecks.Add(new ExecutionStepCheck("Precondition", "SourceLiquidAvailable", enoughLiquid,
            liquidCount.ToString(), availableLiquid.ToString(), enoughLiquid ? null : "来源区可用液体不足"));
        if (!enoughLiquid)
        {
            return SkipAction($"闸门 {gate.From}→{gate.To} 需要 {liquidCount} 份 {liquidType}，实际可用 {availableLiquid}；本次放闸未发生。", stepChecks);
        }
        var moves = new List<JarMove>();
        var liquidMoved = 0;
        var partial = false;

        var sourceReservedConsumed = 0;
        var result = _world.RunTransition(
            TransitionKind.GateOpened,
            executionId,
            scope =>
            {
                var ledger = scope.Ledger;
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.GateTransfer,
                    $"GateOpened {gate.From}→{gate.To}",
                    [nameof(GateOpenedFact)]));
                ledger.Freeze();

                var outcome = CommitExpanders.ExpandGate(
                    gate.From,
                    gate.To,
                    source,
                    target,
                    boundary.JarCapacity,
                    boundary.LiquidCapacity,
                    boundary.AcceptedLiquids,
                    requested,
                    liquidType,
                    liquidCount,
                    executionId,
                    availableLiquid);

                if (outcome.Rejection is { } rejection)
                {
                    ledger.Reject(rejection);
                    return rejection;
                }

                var expansion = outcome.Result!;
                ledger.AddExpansion(expansion);
                ledger.MarkChecked();

                // Check：逐项只读复核真实转移条件；任何一项不成立都在此拒绝，零世界写入。
                var reservedDecisions = new List<bool>();
                foreach (var op in expansion.Ops)
                {
                    switch (op)
                    {
                        case JarTransferOp transfer:
                        {
                            var check = transfer.Source.CheckTransferJarTo(
                                transfer.Target, transfer.Jar, executionId);
                            stepChecks.Add(new ExecutionStepCheck("Precondition", "JarTransferAccepted", check.Accepted,
                                transfer.Jar.Id.ToString(), check.Accepted ? "可转移" : check.Reason ?? "不可转移", check.Reason));
                            if (!check.Accepted)
                            {
                                var loadRejection = WorldCommandResult.Reject(
                                    WorldCommandRejection.Capacity,
                                    check.Reason ?? $"闸门 {gate.From}→{gate.To} 载荷不可转移。");
                                ledger.Reject(loadRejection);
                                return loadRejection;
                            }

                            break;
                        }

                        case ReservedLiquidTransferOp liquid:
                        {
                            for (var index = 0; index < liquid.Count; index++)
                            {
                                var check = liquid.Source.CheckTransferReservedLiquidTo(
                                    liquid.Target, liquid.Type, liquid.ExecutionId);
                                stepChecks.Add(new ExecutionStepCheck("Precondition", "ReservedLiquidTransferAccepted", check.Accepted,
                                    liquid.Type.ToString(), check.Accepted ? "可转移" : check.Reason ?? "不可转移", check.Reason));
                                if (!check.Accepted)
                                {
                                    var liquidRejection = WorldCommandResult.Reject(
                                        WorldCommandRejection.InvalidState,
                                        check.Reason ?? $"闸门 {gate.From}→{gate.To} 散装液不可转移。");
                                    ledger.Reject(liquidRejection);
                                    return liquidRejection;
                                }

                                reservedDecisions.Add(check.ConsumesReservation);
                            }

                            break;
                        }

                        default:
                            throw new InvalidOperationException(
                                $"闸门转移包含未知的 PrimitiveOp：{op.Kind}。");
                    }
                }

                sourceReservedConsumed = reservedDecisions.Count(value => value);
                ledger.MarkApplying();
                var reservedIndex = 0;
                foreach (var op in expansion.Ops)
                {
                    switch (op)
                    {
                        case JarTransferOp transfer:
                        {
                            var before = transfer.Source.Jars.ToList().IndexOf(transfer.Jar);
                            transfer.Source.ApplyTransferJarTo(transfer.Target, transfer.Jar, scope);
                            var after = transfer.Target.Jars.ToList().IndexOf(transfer.Jar);
                            moves.Add(new JarMove(transfer.Jar, transfer.Jar.Type, before, after));
                            break;
                        }

                        case ReservedLiquidTransferOp liquid:
                        {
                            for (var index = 0; index < liquid.Count; index++)
                            {
                                liquid.Source.ApplyTransferReservedLiquidTo(
                                    liquid.Target,
                                    liquid.Type,
                                    liquid.ExecutionId,
                                    reservedDecisions[reservedIndex++],
                                    scope);
                                liquidMoved++;
                            }

                            break;
                        }

                        default:
                            throw new InvalidOperationException(
                                $"闸门转移包含未知的 PrimitiveOp：{op.Kind}。");
                    }

                    ledger.MarkPrimitiveApplied();
                }

                partial = expansion.Partial;
                var fact = new GateOpenedFact(
                    executionId,
                    gate.GateIndex,
                    moves.Count,
                    requested.Count,
                    partial,
                    expansion.StopReason.ToString());
                scope.AddFact(fact);
                ledger.AddFactDraft(new FactDraft(nameof(GateOpenedFact), fact));
                ledger.MarkApplied();
                return WorldCommandResult.Success();
            },
            logicalActionId: $"execution:{executionId}:gate:{gate.GateIndex}");

        if (result.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted)
        {
            stepChecks.Add(new ExecutionStepCheck("Commit", "GateCommit", false, "提交成功", result.Message ?? "提交故障", result.Message));
            EmitGate(gate, source, target, sourceReservedConsumed, requested.Count, moves.Count, moves, liquidMoved, partial, "fault", stepChecks, "Failed",
                LatestFaultCommitId(executionId));
            return FailAfterFault(result.Message ?? $"闸门 {gate.From}→{gate.To} 提交故障。", stepChecks);
        }

        if (!result.Accepted)
        {
            stepChecks.Add(new ExecutionStepCheck("Commit", "GateCommit", false, "提交成功", result.Message ?? "转移被拒绝", result.Message));
            return SkipAction(result.Message ?? $"闸门 {gate.From}→{gate.To} 未发生转移。", stepChecks);
        }

        // Commit 后核对实际提交的前缀。容量导致的部分接收是正常物理结果：
        // “请求是否全量满足”与“已移动部分是否真实守恒”是两种不同检查。
        var movedJarsArrived = moves.All(move =>
            target.Jars.Contains(move.Jar) && !source.Jars.Contains(move.Jar));
        var allRequestedJarsArrived = !partial && moves.Count == requested.Count && movedJarsArrived;
        var liquidInventoryConserved =
            source.LiquidCount(liquidType) == sourceLiquidBefore - liquidMoved &&
            target.LiquidCount(liquidType) == targetLiquidBefore + liquidMoved;
        var reservationsFollowed = source.ReservedLiquidCountFor(executionId, liquidType) ==
                sourceReservationBefore - sourceReservedConsumed &&
            target.ReservedLiquidCountFor(executionId, liquidType) ==
                targetReservationBefore + liquidMoved;
        stepChecks.Add(new ExecutionStepCheck("Postcondition", "MovedJarsArrived", movedJarsArrived,
            moves.Count.ToString(), moves.Count(move => target.Jars.Contains(move.Jar) && !source.Jars.Contains(move.Jar)).ToString(),
            movedJarsArrived ? null : "已提交移动的 Jar 未全部位于目标区"));
        stepChecks.Add(new ExecutionStepCheck("Observation", "AllRequestedJarsArrived", allRequestedJarsArrived,
            requested.Count.ToString(), moves.Count.ToString(),
            allRequestedJarsArrived ? null : partial ? "目标区容量导致部分放行" : "计划请求未全量到达"));
        stepChecks.Add(new ExecutionStepCheck("Postcondition", "LiquidInventoryConserved", liquidInventoryConserved,
            $"{sourceLiquidBefore - liquidMoved}/{targetLiquidBefore + liquidMoved}",
            $"{source.LiquidCount(liquidType)}/{target.LiquidCount(liquidType)}",
            liquidInventoryConserved ? null : "液体源/目标库存与实际移动量不符"));
        stepChecks.Add(new ExecutionStepCheck("Postcondition", "LiquidReservationsFollowed", reservationsFollowed,
            $"{sourceReservationBefore - sourceReservedConsumed}/{targetReservationBefore + liquidMoved}",
            $"{source.ReservedLiquidCountFor(executionId, liquidType)}/{target.ReservedLiquidCountFor(executionId, liquidType)}",
            reservationsFollowed ? null : "执行专属预留账本与转移量不符"));
        var postconditionsSatisfied = movedJarsArrived && liquidInventoryConserved && reservationsFollowed;
        var observedStatus = partial ? "Partial" : postconditionsSatisfied ? "Succeeded" : "ObservedMismatch";
        EmitGate(gate, source, target, sourceReservedConsumed, requested.Count, moves.Count, moves, liquidMoved,
            partial, partial ? "capacity" : null, stepChecks, observedStatus,
            RequireCommittedId(TransitionKind.GateOpened, executionId,
                fact => fact is GateOpenedFact opened && opened.ExecutionId == executionId && opened.GateIndex == gate.GateIndex));
        // 动作后置条件是事实核对，不是订单验收。部分转移或与预测不同的结果
        // 记录在事件中；后续动作继续面对真实世界，最终只在交付边界判定订单。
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
        var prefix = partial ? "部分放闸" : "闸门";
        var remainingLiquid = Math.Max(0, gate.LiquidCount - liquidMoved);
        var reservationChanges = new List<LiquidReservationChange>();
        if (sourceReservedConsumed > 0)
            reservationChanges.Add(new LiquidReservationChange(source, gate.LiquidType, 0,
                sourceReservedConsumed, 0, source.ReservedLiquidCountFor(_executionId!.Value, gate.LiquidType)));
        if (liquidMoved > 0)
            reservationChanges.Add(new LiquidReservationChange(target, gate.LiquidType, liquidMoved,
                0, 0, target.ReservedLiquidCountFor(_executionId!.Value, gate.LiquidType)));
        var remainingJars = requestedJarCount - moves.Count;
        Emit(new ExecutionEvent(
            ExecutionEventKind.GateOpened,
            $"{prefix} {gate.From}→{gate.To}：请求 {requestedJarCount} 只 jar，" +
            $"接受 {acceptedJarCount} 只、移动 {moves.Count} 只；" +
            $"{liquidMoved} 份散装液（代价 {moves.Count + liquidMoved}）" +
            (partial ? $"；停止原因：{stopReason ?? "capacity"}" : ""),
            moves.Count,
            liquidMoved,
            gate.From,
            gate.To,
            JarMoves: moves,
            Liquid: new LiquidMove(gate.LiquidType, liquidMoved, remainingLiquid),
            Cost: moves.Count + liquidMoved,
            JarTransfer: new JarTransferSummary(requestedJarCount, moves.Count, remainingJars),
            LiquidReservationChanges: reservationChanges.Count == 0 ? null : reservationChanges,
            StepStatus: stepStatus,
            CanRetry: false,
            StepChecks: stepChecks,
            CommitId: commitId));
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
        if (_pendingOperation is null)
        {
            if (!_map.TryGetValue(operation.Source, out var sources))
            {
                var reason = $"操作源 {operation.Source} 没有对应的真实 Jar；本动作未发生。";
                stepChecks.Add(new ExecutionStepCheck("Observation", "SourceJarMapped", false,
                    operation.Source.ToString(), "未映射真实 Jar", reason));
                return SkipAction(reason, stepChecks);
            }

            var source = _map.TryGetValue(operation.Target, out var linkedTargets)
                ? sources.FirstOrDefault(jar =>
                    zone.Jars.Contains(jar) && !_operated.Contains(jar) && linkedTargets.Contains(jar))
                : sources.FirstOrDefault(jar => zone.Jars.Contains(jar) && !_operated.Contains(jar));
            if (source is null)
            {
                var reason = $"工作台区 {zone.Name} 当前没有可操作的 {operation.Source}；本动作未发生。";
                stepChecks.Add(new ExecutionStepCheck("Observation", "SourceJarInWorkbenchZone", false,
                    operation.Source.ToString(), "未找到未操作且位于工作台区的 Jar", reason));
                return SkipAction(reason, stepChecks);
            }
            stepChecks.Add(new ExecutionStepCheck("Precondition", "SourceJarInWorkbenchZone", true,
                operation.Source.ToString(), source.Type.ToString()));

            var workbenchOperation = BuildOperation(operation);
            var enqueueExecutionId = _executionId ??
                                     throw new InvalidOperationException("执行实例没有 id。");
            var enqueue = _world.RunTransition(
                TransitionKind.QueueEnqueue,
                enqueueExecutionId,
                scope =>
                {
                    var position = queue.Enqueue(enqueueExecutionId, workbenchOperation, source);
                    scope.AddFact(new QueueEnqueuedFact(
                        enqueueExecutionId, position, source.Id, workbenchOperation));
                    return WorldCommandResult.Success();
                },
                logicalActionId: $"execution:{enqueueExecutionId}:enqueue");
            if (!enqueue.Accepted)
            {
                _pendingOperation = null;
                _pendingSource = null;
                _pendingWorkbenchOperation = null;
                var reason = enqueue.Message ?? "工作台操作入队失败。";
                stepChecks.Add(new ExecutionStepCheck("Precondition", "WorkbenchQueueAccepted", false,
                    "队列接受当前动作", reason, reason));
                return enqueue.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted
                    ? FailAfterFault(reason, stepChecks)
                    : SkipAction(reason, stepChecks);
            }
            stepChecks.Add(new ExecutionStepCheck("Precondition", "WorkbenchQueueAccepted", true,
                "队列接受当前动作", "已入队"));

            _pendingOperation = operation;
            _pendingSource = source;
            _pendingWorkbenchOperation = workbenchOperation;
            _state = ExecutionState.WaitingBench;
            stepChecks.Add(new ExecutionStepCheck("Readiness", "WorkbenchResultReady", false,
                "工作台结果就绪", "等待工作台处理", null));
            var enqueueCommit = _world.LastCommit;
            var enqueueFact = enqueueCommit is { Kind: TransitionKind.QueueEnqueue }
                ? enqueueCommit.Facts.OfType<QueueEnqueuedFact>().SingleOrDefault(fact =>
                    fact.ExecutionId == enqueueExecutionId &&
                    fact.JarId == source.Id &&
                    fact.Operation == workbenchOperation)
                : null;
            if (enqueueFact is null)
                throw new InvalidOperationException("工作台入队已提交，但未找到对应的 QueueEnqueuedFact。");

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
                StepChecks: stepChecks,
                QueueEntryEnqueued: new QueueEntryEnqueue(
                    enqueueFact.ExecutionId, enqueueFact.JarId, enqueueFact.Operation, enqueueFact.Position),
                CommitId: enqueueCommit!.Identity.CommitId.Value));
            return false;
        }

        var pendingZone = ZoneByIndex(_pendingOperation.Zone);
        var pendingQueue = pendingZone.Workbench?.OperationQueue;
        if (pendingQueue is null)
        {
            var reason = $"区 {pendingZone.Name} 的工作台已不存在；待处理动作未完成。";
            var checks = new[] { new ExecutionStepCheck("Observation", "PendingWorkbenchAvailable", false,
                "待执行工作台仍存在", "工作台缺失", reason) };
            _pendingOperation = null;
            _pendingSource = null;
            _pendingWorkbenchOperation = null;
            return SkipAction(reason, checks);
        }
        var takeExecutionId = _executionId ??
                              throw new InvalidOperationException("执行实例没有 id。");
        WorkbenchHeadResult? result = null;
        var resultTaken = false;
        long? consumeCommitId = null;
        var take = _world.RunTransition(
            TransitionKind.QueueResultConsume,
            takeExecutionId,
            scope =>
            {
                consumeCommitId = scope.CandidateCommitId;
                if (!pendingQueue.TryTakeResult(takeExecutionId, _pendingSource!, out var taken))
                {
                    return WorldCommandResult.Reject(
                        WorldCommandRejection.InvalidState, "工作台结果尚未就绪。");
                }

                result = taken;
                resultTaken = true;
                scope.AddFact(new QueueResultConsumedFact(
                    takeExecutionId, _pendingSource!.Id, _pendingWorkbenchOperation!.Value));
                return WorldCommandResult.Success();
            },
            logicalActionId: $"execution:{takeExecutionId}:take-result");
        if (!take.Accepted)
        {
            if (take.Rejection == WorldCommandRejection.CommitFaulted || _world.IsCommitFaulted)
            {
                // QueueExecute Apply may already have produced a result before the World
                // faulted. Read it without consuming so the Faulted event can retain the
                // physical Jar/liquid outcome even though QueueResultConsume cannot run.
                if (result is null &&
                    pendingQueue.TryPeekResult(takeExecutionId, _pendingSource!, out var pendingResult))
                {
                    result = pendingResult;
                }

                return FailAfterFault(
                    take.Message ?? "工作台结果消费提交故障。",
                    jarChanges: BuildWorkbenchJarChanges(pendingZone, result),
                    liquidReservationChanges: BuildWorkbenchReservationChanges(pendingZone, result),
                    queueResultProduced: ToQueueResultProduction(result),
                    queueResultConsumed: resultTaken ? ToQueueResultConsumption(result, consumeCommitId) : null);
            }

            _state = ExecutionState.WaitingBench;
            return false;
        }

        if (result is null || !result.Executed)
        {
            var reason = result?.FailureReason ?? "工作台队首没有产生可执行结果。";
            var checks = new[] { new ExecutionStepCheck("Observation", "WorkbenchOperationExecuted", false,
                "工作台成功执行队首", result is null ? "没有结果" : "未执行", reason) };
            _pendingOperation = null;
            _pendingSource = null;
            _pendingWorkbenchOperation = null;
            return SkipAction(
                reason,
                checks,
                resultTaken ? ToQueueResultConsumption(result, consumeCommitId) : null,
                ToQueueResultProduction(result));
        }

        var completedOperation = _pendingOperation;
        var completedSource = _pendingSource!;
        var completedEntry = result.Entry;
        var operationChecks = new List<ExecutionStepCheck>(_stageChecks)
        {
            new("Readiness", "WorkbenchOperationExecuted", result.Executed,
                "工作台成功执行", result.Executed ? "执行成功" : result.FailureReason ?? "执行失败",
                result.Executed ? null : result.FailureReason),
            new("Readiness", "WorkbenchResultConsumed", take.Accepted,
                "队列结果已被当前执行取回", take.Accepted ? "已取回" : take.Message ?? "未取回"),
            new("Postcondition", "ResultExecutionIdentity", completedEntry?.ExecutionId == _executionId,
                _executionId?.ToString() ?? "无执行 ID", completedEntry?.ExecutionId.ToString() ?? "无队列项执行 ID"),
            new("Postcondition", "ResultJarIdentity", completedEntry is not null && ReferenceEquals(completedEntry.Jar, completedSource),
                "与计划锁定 Jar 为同一对象", completedEntry is not null && ReferenceEquals(completedEntry.Jar, completedSource) ? "身份匹配" : "身份不匹配"),
            new("Postcondition", "ResultOperationIdentity", completedEntry?.Operation == _pendingWorkbenchOperation,
                _pendingWorkbenchOperation?.ToString() ?? "无计划操作", completedEntry?.Operation.ToString() ?? "无实际操作"),
            new("Postcondition", "OperationBeforeType", result.Before == completedOperation.Source.Type,
                completedOperation.Source.Type.ToString(), result.Before?.ToString() ?? "未记录"),
            new("Postcondition", "OperationAfterType", result.After == completedOperation.Target.Type,
                completedOperation.Target.Type.ToString(), result.After?.ToString() ?? "未记录"),
            new("Postcondition", "JarCurrentType", completedSource.Type == completedOperation.Target.Type,
                completedOperation.Target.Type.ToString(), completedSource.Type.ToString()),
        };
        var postconditionSatisfied = operationChecks
            .Where(check => check.Phase == "Postcondition")
            .All(check => check.Passed);

        _operated.Add(completedSource);
        if (!_map.TryGetValue(_pendingOperation.Target, out var targets))
        {
            targets = new List<Jar>();
            _map[_pendingOperation.Target] = targets;
        }

        if (!targets.Contains(_pendingSource!))
        {
            targets.Add(_pendingSource!);
        }

        var operationLiquidType = pendingZone.Workbench!.StoredLiquidType;
        var operationReservationChanges = result.ReservedLiquidConsumed > 0
            ? new[] { new LiquidReservationChange(pendingZone, operationLiquidType, 0,
                result.ReservedLiquidConsumed, 0,
                pendingZone.ReservedLiquidCountFor(_executionId!.Value, operationLiquidType)) }
            : null;
        Emit(new ExecutionEvent(
            ExecutionEventKind.OperationApplied,
            $"{_pendingWorkbenchOperation}：{result.Before} → {result.After}",
            1,
            0,
            pendingZone.Name,
            pendingZone.Name,
            JarChanges:
            [
                new JarChange(
                    _pendingSource!,
                    pendingZone.Name,
                    pendingZone.Jars.ToList().IndexOf(_pendingSource!),
                    result.Before!.Value,
                    result.After!.Value),
            ],
            LiquidReservationChanges: operationReservationChanges,
            QueueResultConsumed: ToQueueResultConsumption(result, consumeCommitId),
            QueueResultProduced: ToQueueResultProduction(result),
            CommitId: consumeCommitId,
            StepStatus: postconditionSatisfied ? "Succeeded" : "ObservedMismatch",
            CanRetry: false,
            StepChecks: operationChecks));

        _pendingOperation = null;
        _pendingSource = null;
        _pendingWorkbenchOperation = null;
        if (IsTerminal)
        {
            return false;
        }

        if (!postconditionSatisfied)
        {
            // 实际操作已提交：保留真实 Jar 类型，不伪造计划目标；后续计划动作会按真实状态尝试，
            // 最终交付只按订单需求向量统一验收。
            if (_map.TryGetValue(completedOperation.Target, out var plannedTargets))
                plannedTargets.Remove(completedSource);
            var actualKey = new ModelJar(completedSource.Type, Operated: true);
            if (!_map.TryGetValue(actualKey, out var actualTargets))
            {
                actualTargets = new List<Jar>();
                _map[actualKey] = actualTargets;
            }
            if (!actualTargets.Contains(completedSource))
                actualTargets.Add(completedSource);
        }

        _state = ExecutionState.Ready;
        return true;
    }

    private static WorkbenchOperation BuildOperation(WorkbenchAction operation) => operation.Kind switch
    {
        WorkbenchOperationKind.Fill => WorkbenchOperation.Fill(),
        WorkbenchOperationKind.Drain => WorkbenchOperation.Drain(),
        WorkbenchOperationKind.Reshape => WorkbenchOperation.Reshape(operation.Target.Type.Shape),
        _ => throw new InvalidOperationException($"未知的工作台操作 {operation.Kind}。"),
    };

    private ExecutionState Deliver()
    {
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        var delivered = _locked
            .Where(jar => jar.ExecutionId == executionId && _world.Order.Jars.Contains(jar))
            .ToList();

        // ---- Preflight：数量与需求向量都必须在写入前复核，拒绝时零世界写入。
        var deliveryChecks = new List<ExecutionStepCheck>
        {
            new("Precondition", "DeliveryJarCount", delivered.Count == _order.TotalJars,
                _order.TotalJars.ToString(), delivered.Count.ToString(),
                delivered.Count == _order.TotalJars ? null : "交付 Jar 数量与订单不符"),
        };
        if (delivered.Count != _order.TotalJars)
        {
            Finish(ExecutionState.Failed, ExecutionEventKind.Failed,
                $"最终验收未通过：订单需要 {_order.TotalJars} 只 Jar，订单区实际只有 {delivered.Count} 只。",
                stepStatus: "Failed", stepChecks: deliveryChecks);
            return _state;
        }

        var demandMatches = DemandMatches(delivered);
        deliveryChecks.Add(new ExecutionStepCheck("Precondition", "DeliveryDemandMatches", demandMatches,
            "交付批次与订单需求向量一致", demandMatches ? "匹配" : "类型计数不匹配",
            demandMatches ? null : "交付批次的类型计数与订单需求不同"));
        if (!demandMatches)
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
                        nameof(ExecutionDeliveredFact),
                        nameof(AttemptSucceededFact),
                        nameof(OrderFulfilledFact),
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
                    _terminalJarLockChanges.AddRange(delivered.Select(jar =>
                        new JarLockChange(jar, _world.Order.Name, executionId, null)));
                    ledger.MarkPrimitiveApplied();
                }

                _delivered = delivered.Count;
                _locked.RemoveAll(jar => delivered.Contains(jar));
                var cancelledQueues = CancelQueuedOperations();
                if (cancelledQueues.Count > 0)
                {
                    scope.AddFact(new QueueCancelledFact(executionId, cancelledQueues));
                }

                ReleaseLocked(scope);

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

    /// <summary>交付批次是否与订单需求逐类型相等（数量与形状/液性一起比较）。</summary>
    private bool DemandMatches(IReadOnlyList<Jar> delivered)
    {
        var actual = new Dictionary<JarType, int>();
        foreach (var jar in delivered)
        {
            actual[jar.Type] = actual.GetValueOrDefault(jar.Type) + 1;
        }

        if (actual.Count != _order.Counts.Count)
        {
            return false;
        }

        foreach (var pair in _order.Counts)
        {
            if (!actual.TryGetValue(pair.Key, out var count) || count != pair.Value)
            {
                return false;
            }
        }

        return true;
    }

    private static QueueResultProduction? ToQueueResultProduction(WorkbenchHeadResult? result)
    {
        if (result?.Entry is not { } entry) return null;
        return new QueueResultProduction(
            entry.ExecutionId, entry.Jar.Id, entry.Operation,
            result.Executed, result.FailureReason, result.Before, result.After,
            result.ReservedLiquidConsumed,
            result.ProducedCommitId);
    }

    private static QueueResultConsumption? ToQueueResultConsumption(WorkbenchHeadResult? result, long? commitId = null)
    {
        if (result?.Entry is not { } entry) return null;
        return new QueueResultConsumption(entry.ExecutionId, entry.Jar.Id, entry.Operation, commitId);
    }

    private static IReadOnlyList<JarChange>? BuildWorkbenchJarChanges(
        Zone zone,
        WorkbenchHeadResult? result)
    {
        if (result is null || !result.Executed || result.Entry is null ||
            result.Before is null || result.After is null)
        {
            return null;
        }

        return
        [
            new JarChange(
                result.Entry.Jar,
                zone.Name,
                zone.Jars.ToList().IndexOf(result.Entry.Jar),
                result.Before.Value,
                result.After.Value),
        ];
    }

    private static IReadOnlyList<LiquidReservationChange>? BuildWorkbenchReservationChanges(
        Zone zone,
        WorkbenchHeadResult? result)
    {
        if (result is null || !result.Executed || result.Entry is null ||
            result.ReservedLiquidConsumed <= 0)
        {
            return null;
        }

        // Workbench inventory may become empty after the operation; derive the consumed
        // liquid identity from the resulting Jar rather than the post-Apply stock.
        var liquidType = result.After!.Value.Liquid;
        return
        [
            new LiquidReservationChange(
                zone,
                liquidType,
                0,
                result.ReservedLiquidConsumed,
                0,
                zone.ReservedLiquidCountFor(result.Entry.ExecutionId, liquidType)),
        ];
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

    private void ReleaseLocked(WorldTransitionScope? scope = null)
    {
        foreach (var jar in _locked)
        {
            if (jar.ExecutionId != _executionId)
            {
                continue;
            }

            var zone = new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order }
                .FirstOrDefault(candidate => candidate.Jars.Contains(jar));
            if (zone is not null)
            {
                _terminalJarLockChanges.Add(new JarLockChange(jar, zone.Name, _executionId, null));
            }

            jar.ExecutionId = null;
        }

        MarkLockedZones(scope);
        CaptureAndReleaseLiquidReservations(scope);
        _locked.Clear();
        _map.Clear();
    }

    private void MarkLockedZones(WorldTransitionScope? scope = null)
    {
        var touched = new HashSet<Zone>();
        foreach (var jar in _locked)
        {
            if (_world.Resource.Jars.Contains(jar)) touched.Add(_world.Resource);
            else if (_world.Main.Jars.Contains(jar)) touched.Add(_world.Main);
            else if (_world.Secondary.Jars.Contains(jar)) touched.Add(_world.Secondary);
            else if (_world.Order.Jars.Contains(jar)) touched.Add(_world.Order);
        }

        foreach (var zone in touched)
        {
            if (scope is null)
            {
                _world.Touch(zone);
            }
            else
            {
                scope.MarkChanged(zone);
            }
        }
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
        var enriched = executionEvent with
        {
            Sequence = _events.Count + 1,
            SchemaVersion = 10,
            ExecutionId = _executionId,
            StageIndex = _stageIndex,
            Jars = executionEvent.Jars is null ? null : Array.AsReadOnly(executionEvent.Jars.ToArray()),
            JarMoves = executionEvent.JarMoves is null ? null : Array.AsReadOnly(executionEvent.JarMoves.ToArray()),
            JarChanges = executionEvent.JarChanges is null ? null : Array.AsReadOnly(executionEvent.JarChanges.ToArray()),
            LiquidReservationChanges = executionEvent.LiquidReservationChanges is null ? null :
                Array.AsReadOnly(executionEvent.LiquidReservationChanges.ToArray()),
            JarLockChanges = executionEvent.JarLockChanges is null ? null :
                Array.AsReadOnly(executionEvent.JarLockChanges.ToArray()),
            QueueCancellationChanges = executionEvent.QueueCancellationChanges is null ? null :
                Array.AsReadOnly(executionEvent.QueueCancellationChanges.ToArray()),
            StepChecks = executionEvent.StepChecks is null ? null :
                Array.AsReadOnly(executionEvent.StepChecks.ToArray()),
            ActionIndex = Math.Min(_nextAction, _plan.Actions.Count),
            ActionCount = _plan.Actions.Count,
            ActionDescription = _nextAction < _plan.Actions.Count
                ? _plan.Actions[_nextAction].Describe()
                : "完成",
        };
        _events.Add(enriched);
        _actualCost += enriched.Cost;
        _notifying = true;
        _world.EnterObserver();
        try
        {
            _onEvent?.Invoke(enriched);
        }
        catch (Exception exception)
        {
            _observerErrors.Add(exception);
        }
        finally
        {
            _world.ExitObserver();
            _notifying = false;
        }
    }

    private void EnsureNotObserving()
    {
        if (_notifying)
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
    private bool TryResolveBoundaryZone(
        WorkbenchId? workbenchId,
        int modelZone,
        out Zone zone,
        out string? failure)
    {
        zone = ZoneByIndex(modelZone);
        failure = null;
        if (workbenchId is not { } id)
        {
            return true;
        }

        if (_world.TryGetWorkbenchZone(id, out var installed)
            && ReferenceEquals(installed, zone))
        {
            return true;
        }

        failure = $"工作台 {id} 已不再装配在模型路线期望的位置，闸门无法推进。";
        return false;
    }
}

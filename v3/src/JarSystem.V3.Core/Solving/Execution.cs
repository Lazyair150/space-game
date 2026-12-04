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
}

/// <summary>一只 jar 在一次放闸中的位置变化；源/目的是放闸前后的列表下标。</summary>
public sealed record JarMove(Jar Jar, JarType Type, int SourceIndex, int TargetIndex);

/// <summary>一只 jar 在工作台被改写；槽位不变。</summary>
public sealed record JarChange(Jar Jar, string Zone, int SlotIndex, JarType Before, JarType After);

/// <summary>散装液在一次放闸中的变化。</summary>
public sealed record LiquidMove(LiquidMark Type, int Moved, int Remaining);

/// <summary>一次路径事件中 Jar 载荷的请求、成功移动与剩余数量。</summary>
public sealed record JarTransferSummary(int Requested, int Moved, int Remaining);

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
    JarTransferSummary? JarTransfer = null);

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
    private readonly List<Jar> _locked;
    private readonly ReadOnlyCollection<Jar> _lockedView;
    private readonly Dictionary<ModelJar, List<Jar>> _map;
    private readonly HashSet<Jar> _operated;
    private readonly List<(Zone Zone, LiquidMark Type, int Count)> _plannedReservations = [];
    // 预留数量只由 Zone 按 ExecutionId 记账；Execution 不复制数量，避免双账本漂移。
    private readonly IReadOnlyList<ModelStage> _stages;
    private int _stageIndex;
    private bool _stageOk = true;
    private readonly List<ExecutionEvent> _events;
    private readonly ReadOnlyCollection<ExecutionEvent> _eventsView;
    private readonly List<Exception> _observerErrors = [];
    private readonly ReadOnlyCollection<Exception> _observerErrorsView;
    private readonly Action<ExecutionEvent>? _onEvent;
    private ExecutionState _state;
    private int? _executionId;
    private int _delivered;
    private int _stepCount;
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
        Action<ExecutionEvent>? onEvent)
    {
        _world = world;
        _order = order;
        _model = model;
        _plan = plan;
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
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);

        var model = ModelWorld.From(world, order);
        var plan = ModelPlanner.Solve(model)
            ?? throw new InvalidOperationException("订单不可行：模型找不到计划。");

        var execution = new Execution(world, order, model, plan, onEvent);
        execution.Lock();
        execution.CheckInitialStage();
        return execution;
    }

    public ExecutionState State => _state;

    public ModelPlan Plan => _plan;

    public IReadOnlyList<ExecutionEvent> Events => _eventsView;

    /// <summary>观察回调抛出的异常；记录异常但不允许观察者中断领域清理。</summary>
    public IReadOnlyList<Exception> ObserverErrors => _observerErrorsView;

    /// <summary>成功推进的计划步数；失败/阻塞的 Step 不计数。</summary>
    public int StepCount => _stepCount;

    /// <summary>本执行已经记录的局部事件数；不是世界全局事件序号。</summary>
    public int EventCount => _events.Count;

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

        var transition = _world.RunTransition(
            TransitionKind.QueueExecute,
            _executionId,
            scope =>
            {
                _world.ExecuteWorkbenchQueueHead(zone, scope);
                return WorldCommandResult.Success();
            });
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
                _stageIndex++;
            }

            if (completed)
            {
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

        if (!CheckStage(_stageIndex))
        {
            return false;
        }

        var action = _plan.Actions[_nextAction++];
        var advanced = action switch
        {
            GateAction gate => StepGate(gate),
            WorkbenchAction operation => StepOperation(operation),
            _ => Fail($"未知的模型动作：{action.GetType().Name}"),
        };

        if (advanced && !IsTerminal)
        {
            _stageIndex++;
        }

        if (advanced)
        {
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
            return Fail("该 jar 在本执行中已被操作。");
        }

        var zone = _world.ZoneOf(source);
        if (zone?.Workbench is null)
        {
            return Fail("源 jar 不在工作台区。");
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
            if (transition.Rejection == WorldCommandRejection.ReentrantMutation)
            {
                return false;
            }

            return Fail(transition.Message ?? result?.FailureReason ?? "工作台操作失败。");
        }

        if (result is null)
        {
            _state = stateBefore;
            return Fail("工作台操作没有返回结果。");
        }

        var before = result.Before!.Value;
        _operated.Add(source);
        Emit(new ExecutionEvent(
            ExecutionEventKind.OperationApplied,
            $"{operation}：{before} → {source.Type}",
            1,
            0,
            zone.Name,
            zone.Name));
        if (IsTerminal)
        {
            return false;
        }

        _state = ExecutionState.Ready;
        return true;
    }

    public ExecutionState Abort(string reason)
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
                CancelQueuedOperations();
                ReleaseLocked(scope);
                _state = ExecutionState.Aborted;
                return WorldCommandResult.Success();
            });

        if (!result.Accepted)
        {
            throw new InvalidOperationException(result.Message ?? "终止执行失败。");
        }

        Emit(new ExecutionEvent(ExecutionEventKind.Aborted, reason, 0, 0, Cost: 0));
        return _state;
    }

    private void CancelQueuedOperations()
    {
        if (_executionId is not { } id)
        {
            return;
        }

        foreach (var zone in new[] { _world.Main, _world.Secondary })
        {
            zone.Workbench?.OperationQueue.CancelExecution(id);
        }
    }

    private void CheckInitialStage()
    {
        if (CheckStage(0))
        {
            return;
        }

        var message = _events.LastOrDefault(static e => e.Kind == ExecutionEventKind.Failed)?.Description
                      ?? "阶段 0 未达成。";
        throw new InvalidOperationException(message);
    }

    /// <summary>
    /// 只读地检查当前阶段；不改变世界、不结束执行。这是运行时验证的“监视器”部分，
    /// 失败后是否进入失败路线由调用方（Step/Create）决定。
    /// </summary>
    public StageCheckResult EvaluateCurrentStage()
    {
        if (_stageIndex >= _stages.Count)
        {
            return new StageCheckResult(_stageIndex, "完成", true, Array.Empty<string>());
        }

        return EvaluateStage(_stageIndex);
    }

    private bool CheckStage(int index)
    {
        var result = EvaluateStage(index);
        _stageOk = result.Satisfied;
        return result.Satisfied ||
               Fail($"阶段 {index}「{result.Name}」未达成：{string.Join("；", result.Problems)}。");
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
                    jar.Type == requirement.JarType);
                if (usable < requirement.JarCount)
                {
                    problems.Add($"{zone.Name} 需要 {requirement.JarType}×{requirement.JarCount}，可用 {usable}");
                }
            }
            else
            {
                var own = _executionId is { } id ? zone.ReservedLiquidCountFor(id) : 0;
                if (zone.StoredLiquidType != requirement.LiquidType ||
                    zone.StoredLiquidCount < requirement.LiquidCount ||
                    zone.AvailableLiquidCount + own < requirement.LiquidCount)
                {
                    problems.Add(
                        $"{zone.Name} 需要 {requirement.LiquidType}×{requirement.LiquidCount}" +
                        $"（类型 {zone.StoredLiquidType}，总量 {zone.StoredLiquidCount}，可用 {zone.AvailableLiquidCount + own}）");
                }
            }
        }

        return new StageCheckResult(index, stage.Name, problems.Count == 0, problems);
    }

    private void Lock()
    {
        // 所有可能失败的选择与预检都在写入世界之前完成：失败时不消耗执行编号，
        // 也不产生任何区版本变化或通知。
        PlanLockInitialJars();
        LinkOperationTargets();
        PlanLiquidReservations();

        try
        {
            var result = _world.RunTransition(
                TransitionKind.ExecutionLock,
                executionId: null,
                scope =>
                {
                    try
                    {
                        // 编号在预检之后、首次写入之前取候选值；只有转移成功提交才推进计数器。
                        var executionId = _world.PeekNextExecutionId();
                        _executionId = executionId;
                        scope.AssignExecutionId(executionId);
                        ApplyLockedJars(scope);
                        ApplyPlannedReservations(scope);
                        return WorldCommandResult.Success();
                    }
                    catch
                    {
                        // 写入阶段若发生程序异常，在未提交的 scope 内恢复已写状态；
                        // RunTransition 不会发布任何变更，外部观察不到半提交。
                        ReleaseLocked(scope);
                        _executionId = null;
                        throw;
                    }
                });

            if (!result.Accepted)
            {
                throw new InvalidOperationException(result.Message ?? "锁定执行资源失败。");
            }
        }
        catch
        {
            ReleaseLocked();
            _executionId = null;
            throw;
        }

        _plannedReservations.Clear();
        var lockedTypes = string.Join("、", _locked.Select(jar => jar.Type.ToString()));
        _state = ExecutionState.Locked;
        Emit(new ExecutionEvent(
            ExecutionEventKind.Locked,
            $"锁定 {_locked.Count} 只 jar（执行 #{_executionId}）：{lockedTypes}",
            _locked.Count,
            0,
            Jars: _locked.ToList(),
            Cost: 0));
    }

    private void ApplyLockedJars(WorldTransitionScope scope)
    {
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        foreach (var jar in _locked)
        {
            jar.ExecutionId = executionId;
        }

        MarkLockedZones(scope);
    }

    /// <summary>
    /// 计划里初始就存在的 jar 按模型初始标记锁定；被操作后产生的新类型
    /// 由 LinkOperationTargets 关联到同一只真实 jar，不额外锁新的。
    /// </summary>
    private void PlanLockInitialJars()
    {
        // 计划最小化：只锁订单需求与工作台操作的源 jar。
        // 闸门载荷里可能带无关 jar（例如为了凑容量），它们不应提前锁走别的订单的源。
        var demand = _order.Counts;
        var producedForDemand = _plan.Actions
            .OfType<WorkbenchAction>()
            .Where(operation => demand.ContainsKey(operation.Target.Type))
            .GroupBy(operation => operation.Target.Type)
            .ToDictionary(group => group.Key, group => group.Count());

        var keys = new HashSet<ModelJar>();
        foreach (var pair in demand)
        {
            var type = pair.Key;
            var count = pair.Value;
            var produced = producedForDemand.GetValueOrDefault(type);
            if (produced < count)
            {
                keys.Add(new ModelJar(type, Operated: false));
            }
        }

        foreach (var operation in _plan.Actions.OfType<WorkbenchAction>())
        {
            if (!operation.Source.Operated)
            {
                keys.Add(operation.Source);
            }
        }

        foreach (var key in keys)
        {
            if (!_map.TryGetValue(key, out var realJars))
            {
                realJars = new List<Jar>();
                _map[key] = realJars;
            }

            for (var zoneIndex = 0; zoneIndex < ModelState.ZoneCount; zoneIndex++)
            {
                var count = _model.Initial.CountOf(zoneIndex, key);
                if (count == 0)
                {
                    continue;
                }

                var zone = ZoneByIndex(zoneIndex);
                var taken = 0;
                foreach (var jar in zone.Jars)
                {
                    if (taken == count)
                    {
                        break;
                    }

                    if (jar.ExecutionId is null && jar.Type == key.Type && !realJars.Contains(jar))
                    {
                        _locked.Add(jar);
                        realJars.Add(jar);
                        taken++;
                    }
                }

                if (taken != count)
                {
                    throw new InvalidOperationException(
                        $"模型初始状态需要 {count} 只 {key}（{zone.Name}），世界里只有 {taken} 只可用。");
                }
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
        var remaining = new Dictionary<Zone, int>(ReferenceEqualityComparer.Instance);

        int Available(Zone zone) =>
            remaining.TryGetValue(zone, out var value) ? value : zone.AvailableLiquidCount;

        void Take(Zone zone, int amount) => remaining[zone] = Available(zone) - amount;

        // 预留所有闸门在源区已经可用的散装液；后续闸门依赖前面闸门搬来的液体，
        // 在 GateTransfer 成功到达目的区后再补预留（预留跟随液体跨区）。
        foreach (var gate in _plan.Actions
                     .OfType<GateAction>()
                     .Where(gate => gate.LiquidCount > 0))
        {
            var source = ZoneByIndex(_model.Route[gate.GateIndex].FromZone);
            var amount = Math.Min(gate.LiquidCount, Available(source));
            if (amount <= 0)
            {
                continue;
            }

            if (source.StoredLiquidType != gate.LiquidType)
            {
                throw new InvalidOperationException(
                    $"执行需要预留 {amount} 份 {gate.LiquidType}（{source.Name}），" +
                    $"该区存量液类型为 {source.StoredLiquidType}。");
            }

            _plannedReservations.Add((source, gate.LiquidType, amount));
            Take(source, amount);
        }

        foreach (var group in _plan.Actions
                     .OfType<WorkbenchAction>()
                     .Where(operation => operation.LiquidCost > 0)
                     .GroupBy(operation => operation.Zone))
        {
            var zone = ZoneByIndex(group.Key);
            var amount = Math.Min(group.Sum(operation => operation.LiquidCost), Available(zone));
            if (amount <= 0)
            {
                continue;
            }

            if (zone.StoredLiquidType == LiquidMark.Empty)
            {
                throw new InvalidOperationException(
                    $"执行需要预留 {amount} 份工作台存量液（{zone.Name}），但该区没有存量液。");
            }

            _plannedReservations.Add((zone, zone.StoredLiquidType, amount));
            Take(zone, amount);
        }
    }

    /// <summary>把预检过的预留计划写入 Zone 账本；只登记 changed，不发布通知。</summary>
    private void ApplyPlannedReservations(WorldTransitionScope scope)
    {
        var executionId = _executionId ?? throw new InvalidOperationException("执行实例没有 id。");
        foreach (var (zone, type, count) in _plannedReservations)
        {
            if (!zone.TryReserveLiquid(type, count, executionId, scope))
            {
                throw new InvalidOperationException(
                    $"执行需要预留 {count} 份 {type}（{zone.Name}），可用量不足。");
            }
        }
    }

    private void ReleaseLiquidReservations(WorldTransitionScope? scope = null)
    {
        if (_executionId is not { } id) return;

        // Zone 是唯一账本；按执行 ID 在所有世界区域释放，不维护数量镜像。
        foreach (var zone in new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order })
        {
            zone.ReleaseAllLiquidReservations(id, scope);
        }
    }

    private void LinkOperationTargets()
    {
        foreach (var operation in _plan.Actions.OfType<WorkbenchAction>())
        {
            if (!_map.TryGetValue(operation.Source, out var sources))
            {
                throw new InvalidOperationException($"操作源 {operation.Source} 没有锁定的真实 jar。");
            }

            if (!_map.TryGetValue(operation.Target, out var targets))
            {
                targets = new List<Jar>();
                _map[operation.Target] = targets;
            }

            var candidate = sources.FirstOrDefault(jar => !targets.Contains(jar));
            if (candidate is null)
            {
                throw new InvalidOperationException($"操作目标 {operation.Target} 没有可关联的真实 jar。");
            }

            targets.Add(candidate);
        }
    }

    /// <summary>
    /// 一次放闸过程事件：取临时列表，逐只/逐份调用区自己的单件转移；
    /// 观察上只发一个 GateOpened，代价=实际移动件数。放不下/目标失效→失败路线。
    /// </summary>
    private bool GateTransfer(GateAction gate)
    {
        var boundary = _model.Route[gate.GateIndex];
        var source = ZoneByIndex(boundary.FromZone);
        var target = ZoneByIndex(boundary.ToZone);

        var payload = new List<Jar>();
        foreach (var (modelJar, count) in gate.Jars)
        {
            if (!_map.TryGetValue(modelJar, out var realJars))
            {
                // 计划最小化后，闸门载荷里可能包含没有锁定、也不属于本订单的 jar；
                // 它们留在原地，由其它机制使用。
                continue;
            }

            var inZone = realJars
                .Where(jar => source.Jars.Contains(jar) && !payload.Contains(jar))
                .Take(count)
                .ToList();

            if (inZone.Count != count)
            {
                return Fail(
                    $"闸门 {gate.From}→{gate.To} 需要 {count} 只 {modelJar}，源区只有 {inZone.Count} 只。");
            }

            payload.AddRange(inZone);
        }

        if (target.Jars.Count + payload.Count > boundary.JarCapacity)
        {
            return Fail(
                $"闸门 {gate.From}→{gate.To} 放不下：目的区容量 {boundary.JarCapacity}，" +
                $"已有 {target.Jars.Count}，要放 {payload.Count}。");
        }

        if (gate.LiquidCount > 0)
        {
            if (!boundary.AcceptedLiquids.Contains(gate.LiquidType))
            {
                return Fail($"闸门 {gate.From}→{gate.To} 不接受 {gate.LiquidType}。");
            }

            if (target.StoredLiquidCount + gate.LiquidCount > boundary.LiquidCapacity)
            {
                return Fail(
                    $"闸门 {gate.From}→{gate.To} 散装液放不下：目的区容量 {boundary.LiquidCapacity}，" +
                    $"已有 {target.StoredLiquidCount}，要放 {gate.LiquidCount}。");
            }

        }

        var moves = new List<JarMove>();
        var liquidMoved = 0;
        string? failure = null;

        var result = _world.RunTransition(
            TransitionKind.GateOpened,
            _executionId,
            scope =>
            {
                foreach (var jar in payload)
                {
                    var before = source.Jars.ToList().IndexOf(jar);
                    if (!source.TryTransferJarTo(target, jar, _executionId, scope))
                    {
                        failure = $"闸门 {gate.From}→{gate.To} 转移 {jar.Type} 失败。";
                        // 已经移动的 jar 不能回滚；把本次已提交部分保留为一个 Partial 转移。
                        return moves.Count == 0
                            ? WorldCommandResult.Reject(WorldCommandRejection.InvalidState, failure)
                            : WorldCommandResult.Success();
                    }

                    var after = target.Jars.ToList().IndexOf(jar);
                    moves.Add(new JarMove(jar, jar.Type, before, after));
                }

                for (var index = 0; index < gate.LiquidCount; index++)
                {
                    if (!source.TryTransferReservedLiquidTo(
                            target,
                            gate.LiquidType,
                            _executionId ?? throw new InvalidOperationException("执行实例没有 id。"),
                            out _,
                            scope))
                    {
                        failure = $"闸门 {gate.From}→{gate.To} 转移散装液 {gate.LiquidType} 失败。";
                        return moves.Count == 0 && liquidMoved == 0
                            ? WorldCommandResult.Reject(WorldCommandRejection.InvalidState, failure)
                            : WorldCommandResult.Success();
                    }

                    liquidMoved++;
                }

                return WorldCommandResult.Success();
            });

        if (failure is not null)
        {
            EmitGate(gate, payload.Count, moves, liquidMoved, partial: true);
            return Fail(failure);
        }

        if (!result.Accepted)
        {
            return Fail(result.Message ?? $"闸门 {gate.From}→{gate.To} 转移失败。");
        }

        EmitGate(gate, payload.Count, moves, liquidMoved);
        return true;
    }

    private void EmitGate(
        GateAction gate,
        int requestedJarCount,
        List<JarMove> moves,
        int liquidMoved,
        bool partial = false)
    {
        var prefix = partial ? "部分放闸" : "闸门";
        var remainingLiquid = partial ? gate.LiquidCount - liquidMoved : 0;
        var remainingJars = requestedJarCount - moves.Count;
        Emit(new ExecutionEvent(
            ExecutionEventKind.GateOpened,
            $"{prefix} {gate.From}→{gate.To}：请求 {requestedJarCount} 只 jar，移动 {moves.Count} 只；" +
            $"{liquidMoved} 份散装液（代价 {moves.Count + liquidMoved}）",
            moves.Count,
            liquidMoved,
            gate.From,
            gate.To,
            JarMoves: moves,
            Liquid: new LiquidMove(gate.LiquidType, liquidMoved, remainingLiquid),
            Cost: moves.Count + liquidMoved,
            JarTransfer: new JarTransferSummary(requestedJarCount, moves.Count, remainingJars)));
    }

    private bool StepOperation(WorkbenchAction operation)
    {
        var zone = ZoneByIndex(operation.Zone);
        if (zone.Workbench is null)
        {
            return Fail($"区 {zone.Name} 没有工作台。");
        }

        var queue = zone.Workbench.OperationQueue;
        if (_pendingOperation is null)
        {
            if (!_map.TryGetValue(operation.Source, out var sources))
            {
                return Fail($"操作源 {operation.Source} 没有锁定的真实 jar。");
            }

            var source = sources.FirstOrDefault(jar => zone.Jars.Contains(jar) && !_operated.Contains(jar));
            if (source is null)
            {
                return Fail($"工作台区 {zone.Name} 找不到可操作的 {operation.Source}。");
            }

            var workbenchOperation = BuildOperation(operation);
            _pendingOperation = operation;
            _pendingSource = source;
            _pendingWorkbenchOperation = workbenchOperation;
            _state = ExecutionState.WaitingBench;
            queue.Enqueue(
                _executionId ?? throw new InvalidOperationException("执行实例没有 id。"),
                workbenchOperation,
                source);
            return false;
        }

        var pendingZone = ZoneByIndex(_pendingOperation.Zone);
        var pendingQueue = pendingZone.Workbench!.OperationQueue;
        if (!pendingQueue.TryTakeResult(
                _executionId ?? throw new InvalidOperationException("执行实例没有 id。"),
                _pendingSource!,
                out var result))
        {
            _state = ExecutionState.WaitingBench;
            return false;
        }

        if (result is null || !result.Executed)
        {
            return Fail(result?.FailureReason ?? "工作台队首执行失败。");
        }

        _operated.Add(_pendingSource!);
        if (!_map.TryGetValue(_pendingOperation.Target, out var targets))
        {
            targets = new List<Jar>();
            _map[_pendingOperation.Target] = targets;
        }

        if (!targets.Contains(_pendingSource!))
        {
            targets.Add(_pendingSource!);
        }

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
            ]));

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

        if (delivered.Count != _order.TotalJars)
        {
            {
                Fail($"交付数量不完整：订单需要 {_order.TotalJars} 只，订单区中属于本执行的只有 {delivered.Count} 只。");
                return _state;
            }
        }

        var result = _world.RunTransition(
            TransitionKind.ExecutionDeliver,
            executionId,
            scope =>
            {
                if (!_world.Order.TryDeliverJars(delivered, executionId, scope))
                {
                    return WorldCommandResult.Reject(
                        WorldCommandRejection.InvalidState,
                        "交付批次复核失败：订单区中的 Jar 归属或位置已变化。");
                }

                _delivered = delivered.Count;
                _locked.RemoveAll(jar => delivered.Contains(jar));
                CancelQueuedOperations();
                ReleaseLocked(scope);
                _state = ExecutionState.Delivered;
                return WorldCommandResult.Success();
            });

        if (!result.Accepted)
        {
            Fail(result.Message ?? "交付失败。");
            return _state;
        }

        Emit(new ExecutionEvent(
            ExecutionEventKind.Delivered,
            $"交付 {_delivered} 只 jar；其余锁定 jar 留在原区并释放。",
            _delivered,
            0,
            Jars: delivered,
            Cost: 0));
        return _state;
    }

    private void ReleaseLocked(WorldTransitionScope? scope = null)
    {
        foreach (var jar in _locked)
        {
            if (jar.ExecutionId == _executionId)
            {
                jar.ExecutionId = null;
            }
        }

        MarkLockedZones(scope);
        ReleaseLiquidReservations(scope);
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

    private bool Fail(string reason)
    {
        Emit(new ExecutionEvent(ExecutionEventKind.Failed, reason, 0, 0, Cost: 0));
        Abort(reason);
        return false;
    }

    private bool IsTerminal => _state is ExecutionState.Delivered or ExecutionState.Aborted;

    private void EnsureRunning()
    {
        if (IsTerminal)
        {
            throw new InvalidOperationException("执行事务已经结束。");
        }
    }

    private void Emit(ExecutionEvent executionEvent)
    {
        var enriched = executionEvent with
        {
            Sequence = _events.Count + 1,
            SchemaVersion = 2,
            ExecutionId = _executionId,
            StageIndex = _stageIndex,
            Jars = executionEvent.Jars is null ? null : Array.AsReadOnly(executionEvent.Jars.ToArray()),
            JarMoves = executionEvent.JarMoves is null ? null : Array.AsReadOnly(executionEvent.JarMoves.ToArray()),
            JarChanges = executionEvent.JarChanges is null ? null : Array.AsReadOnly(executionEvent.JarChanges.ToArray()),
        };
        _events.Add(enriched);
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
}

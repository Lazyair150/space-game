using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Web;

/// <summary>
/// 沙盒会话：自定义世界 + 自定义订单 + 世界监视器 + 最近一次执行的逐帧快照。
/// 单例，供页面调用；所有修改都在服务端串行发生。
/// </summary>
public sealed class GameSession
{
    private readonly PresetStore _presets;
    private readonly object _sync = new();
    private WorldConfigDto _baselineConfig;
    private IReadOnlyList<OrderConfigDto> _orderConfigs;
    private World _world = null!;
    private IReadOnlyList<OrderDemand> _orders = Array.Empty<OrderDemand>();
    private WorldMonitor _monitor = null!;
    private WorldScheduler _scheduler = null!;
    private readonly Dictionary<int, Execution> _executions = new();
    private readonly Dictionary<int, int> _startedAt = new();
    private readonly List<HistoryEntry> _history = new();
    private readonly HashSet<(int OrderIndex, int StartedTick)> _suppressedHistory = new();
    private Dictionary<string, ZoneDto>? _lastZones;
    private SchedulerTickDto? _lastScheduler;
    private IReadOnlyList<FrameDto> _lastFrames = Array.Empty<FrameDto>();
    private readonly List<WorldCommitRecord> _commitsSinceTick = [];
    private IDisposable? _commitSubscription;
    private int _sequence;
    private string? _lastOrderSignature;

    public GameSession(PresetStore presets)
    {
        _presets = presets;
        _baselineConfig = ScenarioBuilder.Clone(Demo.DefaultWorld);
        _orderConfigs = ScenarioBuilder.CloneOrders(Demo.DefaultOrders);
        Reset();
    }

    /// <summary>回到“上一次应用/载入的场景 + 当前订单列表”的起点。</summary>
    public void Reset()
    {
        lock (_sync)
        {
            (_world, _orders) = ScenarioBuilder.Build(_baselineConfig, _orderConfigs);
            _monitor = new WorldMonitor(_world, _orders);
            _monitor.TickOnce();
            _scheduler = new WorldScheduler(_world);
            AttachCommitObserver();
            _executions.Clear();
            _startedAt.Clear();
            _history.Clear();
            _suppressedHistory.Clear();
            _lastZones = null;
            _lastScheduler = null;
            _lastFrames = Array.Empty<FrameDto>();
            _sequence = 0;
            _lastOrderSignature = null;
        }
    }

    public void Tick()
    {
        lock (_sync)
        {
            var beforeWorld = WorldDto();
            var beforeEvents = _executions.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Events.Count);
            var traceBefore = _scheduler.Trace.Count;
            var tick = _scheduler.Tick();
            _monitor.TickOnce();
            _lastScheduler = ToSchedulerDto(tick, _scheduler.Trace.Skip(traceBefore));
            _lastFrames = BuildFrames(beforeWorld, beforeEvents);
            CaptureHistory();
        }
    }

    public StateDto ApplyWorld(WorldConfigDto config)
    {
        lock (_sync)
        {
            var baseline = ScenarioBuilder.Clone(config);
            var (world, orders) = ScenarioBuilder.Build(baseline, _orderConfigs);
            _baselineConfig = baseline;
            _world = world;
            _orders = orders;
            AttachCommitObserver();
            _monitor = new WorldMonitor(_world, _orders);
            _monitor.TickOnce();
            _scheduler = new WorldScheduler(_world);
            _executions.Clear();
            _startedAt.Clear();
            _suppressedHistory.Clear();
            _lastZones = null;
            _lastScheduler = null;
            _lastFrames = Array.Empty<FrameDto>();
            _sequence = 0;
            _lastOrderSignature = null;
            return State();
        }
    }

    /// <summary>整体载入组件库中的一个场景（世界 + 订单），作为新的基线。</summary>
    public StateDto ApplyScenario(string id)
    {
        lock (_sync)
        {
            var preset = SandboxCatalog.Scenarios.FirstOrDefault(s => s.Id == id)
                ?? throw new ArgumentException($"未知场景：{id}");
            // Catalog presets and saved scenarios are different DTOs; copy the
            // runtime configuration explicitly instead of conflating their contracts.
            var scenario = new ScenarioDto(
                preset.Name,
                ScenarioBuilder.Clone(preset.World),
                ScenarioBuilder.CloneOrders(preset.Orders));
            var (world, orders) = ScenarioBuilder.Build(scenario.World, scenario.Orders);
            _baselineConfig = scenario.World;
            _orderConfigs = scenario.Orders;
            _world = world;
            _orders = orders;
            AttachCommitObserver();
            _monitor = new WorldMonitor(_world, _orders);
            _monitor.TickOnce();
            _scheduler = new WorldScheduler(_world);
            _executions.Clear();
            _startedAt.Clear();
            _history.Clear();
            _suppressedHistory.Clear();
            _lastZones = null;
            _lastScheduler = null;
            _lastFrames = Array.Empty<FrameDto>();
            _sequence = 0;
            _lastOrderSignature = null;
            return State();
        }
    }

    public StateDto CreateOrder(OrderConfigDto config)
    {
        lock (_sync)
        {
            // 先校验，再落列表；避免坏订单进入场景。
            var orderConfig = ScenarioBuilder.Clone(config);
            _ = ScenarioBuilder.ToOrder(orderConfig);
            var configs = _orderConfigs.ToList();
            configs.Add(orderConfig);
            _orderConfigs = configs;
            RefreshOrders();
            return State();
        }
    }

    public StateDto RemoveOrder(int index)
    {
        lock (_sync)
        {
            if (index < 0 || index >= _orderConfigs.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "订单序号越界。");
            }

            // 只有被删除的订单才允许终止：终止是显式动作，带原因。
            if (_executions.TryGetValue(index, out var execution))
            {
                if (execution.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed))
                {
                    execution.Abort("订单被删除。");
                }
                _scheduler.RemoveExecution(execution);
            }

            _executions.Remove(index);
            _startedAt.Remove(index);

            // 下标只是宿主展示槽位，不是身份：删除后把幸存执行的槽位前移。
            RemapExecutionSlotsAfterRemoval(index);

            var configs = _orderConfigs.ToList();
            configs.RemoveAt(index);
            _orderConfigs = configs;
            RefreshOrders();
            return State();
        }
    }

    public StateDto Place(string zoneId, string shape, string liquid, int count)
    {
        lock (_sync)
        {
            if (count <= 0)
            {
                throw new ArgumentException("数量必须大于 0。");
            }

            var zone = ScenarioBuilder.ResolveZone(_world, zoneId);
            if (zone.Workbench is not null && zone.Jars.Count + count > zone.Workbench.JarCapacity)
            {
                throw new InvalidOperationException(
                    $"{zone.Name} 的 jar 容量不足（当前 {zone.Jars.Count}，上限 {zone.Workbench.JarCapacity}）。");
            }

            var type = new JarType(ScenarioBuilder.Shape(shape), ScenarioBuilder.ParseLiquid(liquid));
            for (var i = 0; i < count; i++)
            {
                if (!_world.TryAddJar(zone, new Jar(type)))
                {
                    throw new InvalidOperationException($"{zone.Name} 无法放置更多 jar（容量或归属约束不满足）。");
                }
            }

            _monitor.TickOnce();
            return State();
        }
    }

    public StateDto RemoveJar(string zoneId, int index)
    {
        lock (_sync)
        {
            var zone = ScenarioBuilder.ResolveZone(_world, zoneId);
            if (index < 0 || index >= zone.Jars.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "jar 序号越界。");
            }

            var jar = zone.Jars[index];
            // 占用检查由核心的 Zone.RemoveJar 负责；这里只做序号/存在性边界。
            _world.TryRemoveJar(zone, jar);
            _monitor.TickOnce();
            return State();
        }
    }

    /// <summary>
    /// 为订单创建并锁定一个执行实例；不推进执行。推进由 <see cref="Tick"/> 负责。
    /// 同一订单只允许一个执行实例；已存在则返回 false。
    /// </summary>
    public bool Select(int index)
    {
        lock (_sync)
        {
            if (index < 0 || index >= _orders.Count || _executions.ContainsKey(index))
            {
                return false;
            }

            if (!_scheduler.TryStart(_orders[index], out var execution) || execution is null)
            {
                return false;
            }

            _executions[index] = execution;
            _startedAt[index] = _monitor.Snapshot().Tick;
            _monitor.TickOnce();
            return true;
        }
    }

    public StateDto ClearHistory()
    {
        lock (_sync)
        {
            foreach (var (index, execution) in _executions)
            {
                if (execution.State is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed)
                {
                    _suppressedHistory.Add((index, _startedAt.GetValueOrDefault(index)));
                }
            }

            _history.Clear();
            return State();
        }
    }

    public StateDto DeleteHistory(int index)
    {
        lock (_sync)
        {
            if (index < 0 || index >= _history.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "历史序号越界。");
            }

            var entry = _history[index];
            _suppressedHistory.Add((entry.OrderIndex, entry.StartedTick));
            _history.RemoveAt(index);
            return State();
        }
    }

    public StateDto SavePreset(string name)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("预设名不能为空。");
            }

            var scenario = new ScenarioDto(
                name.Trim(),
                ScenarioBuilder.Clone(ScenarioBuilder.Capture(_world)),
                ScenarioBuilder.CloneOrders(_orderConfigs));
            _presets.Save(name, scenario);
            return State();
        }
    }

    public StateDto LoadPreset(string name)
    {
        lock (_sync)
        {
            var scenario = ScenarioBuilder.Clone(_presets.Load(name));
            _baselineConfig = scenario.World;
            _orderConfigs = scenario.Orders;
            Reset();
            return State();
        }
    }

    public StateDto DeletePreset(string name)
    {
        lock (_sync)
        {
            _presets.Delete(name);
            return State();
        }
    }

    public StateDto State()
    {
        lock (_sync)
        {
            var world = WorldDto();
            var state = BuildState(world, null);
            RememberZones(world);
            _lastOrderSignature = OrdersSignature(state);
            return state;
        }
    }

    public StateDto StateDelta()
    {
        lock (_sync)
        {
            var world = WorldDto();
            var changed = ChangedZones(world);
            var state = BuildState(null, null);
            var signature = OrdersSignature(state);
            var changedAny = changed.Count > 0 || signature != _lastOrderSignature;
            RememberZones(world);
            _lastOrderSignature = signature;
            DeltaDto? delta = changedAny ? new DeltaDto(++_sequence, ReadOnly(changed)) : null;
            return state with { Delta = delta, Sequence = _sequence };
        }
    }

    private StateDto BuildState(WorldDto? world, DeltaDto? delta)
    {
        lock (_sync)
        {
            CaptureHistory();
            var snapshot = _monitor.Snapshot();
            var orders = new List<OrderDto>();
            var feasible = new List<int>();
            var pending = 0;
            var blockedByOther = _executions.Values.Any(e =>
                e.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed));
            for (var i = 0; i < _orders.Count; i++)
            {
                var readout = snapshot.Readouts[i];
                var order = readout.Order;
                var execution = _executions.GetValueOrDefault(i);
                var status = OrderStatusMapper.Map(
                    readout.Feasible,
                    execution is not null,
                    execution?.State,
                    blockedByOther);
                if (execution is not null &&
                    execution.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed))
                {
                    pending++;
                }

                var executionDto = execution is null
                    ? null
                    : new ExecutionDto(
                        i,
                        execution.State.ToString(),
                        status.ToString(),
                        OrderStatusMapper.Text(status),
                        execution.StageName,
                        execution.StageIndex,
                        execution.StageOk,
                        ReadOnly(execution.Events.Select(ToEventDto)),
                        execution.ExecutionId,
                        execution.StepCount,
                        execution.EventCount,
                        ReadOnly(execution.LockedJars
                            .Select(jar => new JarDto(jar.Id.Value.ToString(), jar.Type.Shape.Value, Liquid(jar.Type.Liquid), jar.ExecutionId))),
                        ReadOnly(execution.ObserverErrors.Select(error => error.Message)));

                orders.Add(new OrderDto(
                    i,
                    order.Type.ToString(),
                    ReadOnly(order.Counts
                        .Select(pair => new DemandDto(pair.Key.Shape.Value, Liquid(pair.Key.Liquid), pair.Value))),
                    order.TotalJars,
                    readout.Feasible,
                    readout.Stage,
                    ReadOnly(readout.Missing),
                    ReadOnly(readout.Sources),
                    readout.CanFitAtEnd,
                    status.ToString(),
                    OrderStatusMapper.Text(status),
                    executionDto));
                if (snapshot.FeasibleOrders.Contains(order))
                {
                    feasible.Add(i);
                }
            }

            var events = snapshot.Events
                .Select(e => new MonitorEventDto(e.Tick, e.Kind.ToString(), IndexOf(e.Order)))
                .ToList();

            var history = _history
                .Select((entry, i) => new HistoryDto(
                    i,
                    entry.OrderIndex,
                    entry.OrderType,
                    entry.Status.ToString(),
                    entry.StatusText,
                    entry.StartedTick,
                    entry.FinishedTick,
                    entry.State.ToString(),
                    entry.StageName,
                    entry.Events.Select(ToEventDto).ToList()))
                .ToList();

            var counters = new CountersDto(_orders.Count, _history.Count, feasible.Count, pending);

            return new StateDto(
                snapshot.Tick,
                world,
                ScenarioBuilder.Capture(_world),
                ReadOnly(orders),
                ReadOnly(feasible),
                ReadOnly(events),
                null,
                ReadOnly(_presets.List().Select(n => new PresetInfoDto(n))),
                counters,
                ReadOnly(history),
                delta,
                _sequence,
                _world.Version,
                _lastScheduler,
                _lastFrames);
        }
    }

    /// <summary>把已结束的执行实例归档为历史记录；同一订单 + 起始刻度只归档一次。</summary>
    private void CaptureHistory()
    {
        foreach (var (index, execution) in _executions)
        {
            if (execution.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed))
            {
                continue;
            }

            var started = _startedAt.GetValueOrDefault(index);
            if (_suppressedHistory.Contains((index, started)) ||
                _history.Any(h => h.OrderIndex == index && h.StartedTick == started))
            {
                continue;
            }

            var status = OrderStatusMapper.Map(true, true, execution.State);
            _history.Add(new HistoryEntry(
                index,
                _orders[index].Type.ToString(),
                status,
                OrderStatusMapper.Text(status),
                started,
                _monitor.Snapshot().Tick,
                execution.State,
                execution.StageName,
                execution.Events.ToList()));
        }
    }

    /// <summary>
    /// 订单列表变更只重建只读观察面，不触碰世界、调度器和在跑执行。
    /// 执行是世界的既成事实：除非宿主显式取消对应订单，否则列表编辑无权终止它。
    /// </summary>
    private void RefreshOrders()
    {
        _orders = _orderConfigs.Select(ScenarioBuilder.ToOrder).ToList();
        _monitor = new WorldMonitor(_world, _orders);
        _monitor.TickOnce();
        _lastOrderSignature = null;
    }

    /// <summary>删除一个订单后，把其后所有执行的展示槽位前移一位。</summary>
    private void RemapExecutionSlotsAfterRemoval(int removedIndex)
    {
        foreach (var index in _executions.Keys.Where(i => i > removedIndex).OrderBy(i => i).ToArray())
        {
            _executions[index - 1] = _executions[index];
            _executions.Remove(index);
            if (_startedAt.TryGetValue(index, out var started))
            {
                _startedAt[index - 1] = started;
                _startedAt.Remove(index);
            }
        }

        var remapped = new HashSet<(int OrderIndex, int StartedTick)>(
            _suppressedHistory.Select(entry => entry.OrderIndex > removedIndex
                ? (entry.OrderIndex - 1, entry.StartedTick)
                : entry));
        _suppressedHistory.Clear();
        foreach (var entry in remapped)
        {
            _suppressedHistory.Add(entry);
        }
    }

    private int IndexOf(OrderDemand order)
    {
        for (var i = 0; i < _orders.Count; i++)
        {
            if (ReferenceEquals(_orders[i], order))
            {
                return i;
            }
        }

        return -1;
    }

    private static string OrdersSignature(StateDto state) =>
        string.Join("|", state.Orders.Select(o =>
            $"{o.Index}:{o.Status}:{o.Feasible}:{o.Execution?.State}:{o.Execution?.StageIndex}:{o.Execution?.StageName}:{o.Execution?.Events.Count}")) +
        $"#{state.Counters.Valid},{state.Counters.Archived},{state.Counters.Feasible},{state.Counters.Pending}#{state.History.Count}";

    private void RememberZones(WorldDto world) =>
        _lastZones = world.Zones.ToDictionary(z => z.Id);

    private List<ZoneDto> ChangedZones(WorldDto world)
    {
        var changed = new List<ZoneDto>();
        foreach (var zone in world.Zones)
        {
            if (_lastZones is null ||
                !_lastZones.TryGetValue(zone.Id, out var old) ||
                !SameZone(old, zone))
            {
                changed.Add(zone);
            }
        }

        return changed;
    }

    private static bool SameZone(ZoneDto a, ZoneDto b)
    {
        if (a.Name != b.Name || a.LiquidType != b.LiquidType || a.LiquidCount != b.LiquidCount ||
            a.Jars.Count != b.Jars.Count || a.Version != b.Version ||
            a.ReservedLiquidCount != b.ReservedLiquidCount || a.AvailableLiquidCount != b.AvailableLiquidCount)
        {
            return false;
        }

        for (var i = 0; i < a.Jars.Count; i++)
        {
            if (a.Jars[i] != b.Jars[i])
            {
                return false;
            }
        }

        var aw = a.Workbench;
        var bw = b.Workbench;
        if (aw is null || bw is null)
        {
            return aw is null && bw is null;
        }

        // A Resource Zone may contain multiple liquid types with an unchanged total count.
        // Compare the per-type inventory as part of delta identity.
        return aw.StoredLiquidType == bw.StoredLiquidType && aw.StoredLiquidCount == bw.StoredLiquidCount
            && (a.LiquidStocks ?? Array.Empty<LiquidStockDto>()).OrderBy(stock => stock.Type).SequenceEqual(
                (b.LiquidStocks ?? Array.Empty<LiquidStockDto>()).OrderBy(stock => stock.Type));
    }

    private WorldDto WorldDto()
    {
        var zones = new List<ZoneDto>
        {
            ToZoneDto("resource", _world.Resource),
            ToZoneDto("main", _world.Main),
            ToZoneDto("secondary", _world.Secondary),
            ToZoneDto("order", _world.Order),
        };
        return new WorldDto(_world.Version, ReadOnly(zones));
    }

    private ZoneDto ToZoneDto(string id, Zone zone)
    {
        var workbench = zone.Workbench;
        var workbenchDto = workbench is null
            ? null
            : new WorkbenchDto(
                ReadOnly(workbench.MainShapes.Select(s => s.Value)),
                ReadOnly(workbench.ExtraShapes.Select(s => s.Value)),
                ReadOnly(workbench.AcceptedLiquids.Select(Liquid)),
                Liquid(workbench.StoredLiquidType),
                workbench.StoredLiquidCount,
                workbench.JarCapacity,
                workbench.LiquidCapacity);
        return new ZoneDto(
            id,
            zone.Name,
            ReadOnly(zone.Jars.Select(j => new JarDto(j.Id.Value.ToString(), j.Type.Shape.Value, Liquid(j.Type.Liquid), j.ExecutionId))),
            workbenchDto,
            Liquid(zone.StoredLiquidType),
            zone.StoredLiquidCount,
            _world.ZoneVersion(zone),
            zone.ReservedLiquidCount,
            zone.AvailableLiquidCount,
            ReadOnly(zone.LiquidStocks.Select(pair => new LiquidStockDto(
                Liquid(pair.Key), pair.Value, zone.ReservedLiquidCountForType(pair.Key), zone.AvailableLiquidCountFor(pair.Key)))));
    }

    private void AttachCommitObserver()
    {
        _commitSubscription?.Dispose();
        _commitsSinceTick.Clear();
        _commitSubscription = _world.ObserveCommits(commit => _commitsSinceTick.Add(commit));
    }

    private IReadOnlyList<FrameDto> BuildFrames(
        WorldDto before,
        IReadOnlyDictionary<int, int> beforeEvents)
    {
        var after = WorldDto();
        var tick = _monitor.Snapshot().Tick;
        var frames = new List<FrameDto>
        {
            new(0, $"t{tick} 开始", "TickStart", before, null),
        };
        var matchedEvents = new HashSet<(int ExecutionId, int Sequence)>();
        foreach (var commit in _commitsSinceTick)
        {
            var commitWorld = commit.Snapshot is null ? after : WorldDto(commit.Snapshot);
            var eventDto = FindCommitEvent(commit, beforeEvents, matchedEvents);
            frames.Add(new FrameDto(
                frames.Count,
                $"t{tick} · C{commit.CommitId} · {commit.Transition}",
                commit.Transition,
                commitWorld,
                eventDto,
                commit.CommitId,
                commit.ExecutionId,
                commit.Facts,
                commit.SnapshotCaptureFailed,
                commit.WorldVersion));
        }

        frames.Add(new FrameDto(frames.Count, $"t{tick} 结束", "TickEnd", after, null));
        _commitsSinceTick.Clear();
        return ReadOnly(frames);
    }

    private ExecutionEventDto? FindCommitEvent(
        WorldCommitRecord commit,
        IReadOnlyDictionary<int, int> beforeEvents,
        ISet<(int ExecutionId, int Sequence)> matched)
    {
        if (commit.ExecutionId is not { } executionId)
        {
            return null;
        }

        var expectedKind = commit.Transition switch
        {
            "ExecutionLock" => ExecutionEventKind.Locked,
            "GateOpened" => ExecutionEventKind.GateOpened,
            "QueueExecute" => ExecutionEventKind.OperationApplied,
            "ExecutionDeliver" => ExecutionEventKind.Delivered,
            "ExecutionAbort" => ExecutionEventKind.Aborted,
            _ => (ExecutionEventKind?)null,
        };
        if (expectedKind is null)
        {
            return null;
        }

        foreach (var pair in _executions)
        {
            var execution = pair.Value;
            if (execution.ExecutionId != executionId)
            {
                continue;
            }

            foreach (var item in execution.Events.Skip(beforeEvents.GetValueOrDefault(pair.Key, 0)))
            {
                if (item.Kind == expectedKind.Value && item.ExecutionId == executionId &&
                    matched.Add((executionId, item.Sequence)))
                {
                    return ToEventDto(item);
                }
            }
        }

        return null;
    }

    private WorldDto WorldDto(WorldResourceSnapshot snapshot)
    {
        var ids = new[] { "resource", "main", "secondary", "order" };
        return new WorldDto(snapshot.WorldVersion, ReadOnly(snapshot.Zones.Select(zone =>
        {
            var workbench = zone.Workbench;
            var workbenchDto = workbench is null
                ? null
                : new WorkbenchDto(
                    ReadOnly(workbench.MainShapes.Select(shape => shape.Value)),
                    ReadOnly(workbench.ExtraShapes.Select(shape => shape.Value)),
                    ReadOnly(workbench.AcceptedLiquids.Select(Liquid)),
                    Liquid(workbench.StoredLiquidType),
                    workbench.StoredLiquidCount,
                    workbench.JarCapacity,
                    workbench.LiquidCapacity);
            return new ZoneDto(
                ids[zone.ZoneIndex],
                zone.Name,
                ReadOnly(zone.Jars.Select(jar => new JarDto(jar.JarId.ToString(), jar.Shape.Value, Liquid(jar.Liquid), jar.ExecutionId))),
                workbenchDto,
                Liquid(zone.StoredLiquidType),
                zone.StoredLiquidCount,
                zone.ZoneVersion,
                zone.ReservedLiquidCount,
                zone.AvailableLiquidCount,
                ReadOnly((zone.LiquidStocks ?? Array.Empty<LiquidStockSnapshot>()).Select(stock => new LiquidStockDto(
                    Liquid(stock.Type), stock.Count, stock.ReservedCount, stock.AvailableCount))));
        })));
    }

    private static SchedulerTickDto ToSchedulerDto(SchedulerTick tick, IEnumerable<SchedulerStep> steps) =>
        new(
            tick.Events,
            tick.Waiting,
            tick.Pumped,
            tick.Blocked,
            ReadOnly(tick.BlockReasons),
            ReadOnly(steps.Select(step => new SchedulerStepDto(
                step.ExecutionId,
                step.Before.ToString(),
                step.After.ToString(),
                step.Advanced,
                step.EventCount,
                step.Description))));

    private static ExecutionEventDto ToEventDto(ExecutionEvent e) => new(
        e.Kind.ToString(),
        e.Description,
        e.JarCount,
        e.LiquidCount,
        e.FromZone,
        e.ToZone,
        e.Cost,
        e.Sequence,
        e.SchemaVersion,
        e.ExecutionId,
        e.StageIndex,
        e.Jars is null
            ? null
            : ReadOnly(e.Jars.Select(jar => new JarDto(
                jar.Id.Value.ToString(),
                jar.Type.Shape.Value,
                Liquid(jar.Type.Liquid),
                jar.ExecutionId))),
        e.JarMoves is null
            ? null
            : ReadOnly(e.JarMoves.Select(move => new JarMoveDto(
                move.Jar.Id.Value.ToString(),
                move.Type.Shape.Value,
                Liquid(move.Type.Liquid),
                move.SourceIndex,
                move.TargetIndex))),
        e.JarChanges is null
            ? null
            : ReadOnly(e.JarChanges.Select(change => new JarChangeDto(
                change.Jar.Id.Value.ToString(),
                change.Zone,
                change.SlotIndex,
                change.Before.Shape.Value,
                Liquid(change.Before.Liquid),
                change.After.Shape.Value,
                Liquid(change.After.Liquid)))),
        e.Liquid is null
            ? null
            : new LiquidMoveDto(Liquid(e.Liquid.Type), e.Liquid.Moved, e.Liquid.Remaining),
        e.JarTransfer is null
            ? null
            : new JarTransferDto(e.JarTransfer.Requested, e.JarTransfer.Moved, e.JarTransfer.Remaining));

    private static IReadOnlyList<T> ReadOnly<T>(IEnumerable<T> values) =>
        Array.AsReadOnly(values.ToArray());

    private static string Liquid(LiquidMark mark) => mark switch
    {
        LiquidMark.Yin => "阴",
        LiquidMark.Yang => "阳",
        _ => "空",
    };

    private sealed record HistoryEntry(
        int OrderIndex,
        string OrderType,
        OrderStatus Status,
        string StatusText,
        int StartedTick,
        int FinishedTick,
        ExecutionState State,
        string StageName,
        IReadOnlyList<ExecutionEvent> Events);
}

public sealed record SelectResult(bool Ok, StateDto State);

public sealed record StateDto(
    int Tick,
    WorldDto? World,
    WorldConfigDto WorldConfig,
    IReadOnlyList<OrderDto> Orders,
    IReadOnlyList<int> Feasible,
    IReadOnlyList<MonitorEventDto> Events,
    ExecutionDto? LastExecution,
    IReadOnlyList<PresetInfoDto> Presets,
    CountersDto Counters,
    IReadOnlyList<HistoryDto> History,
    DeltaDto? Delta,
    int Sequence,
    int WorldVersion,
    SchedulerTickDto? Scheduler,
    IReadOnlyList<FrameDto> Frames);

public sealed record DeltaDto(int Sequence, IReadOnlyList<ZoneDto> Zones);

public sealed record CountersDto(int Valid, int Archived, int Feasible, int Pending);

public sealed record HistoryDto(
    int Index,
    int OrderIndex,
    string OrderType,
    string Status,
    string StatusText,
    int StartedTick,
    int FinishedTick,
    string State,
    string StageName,
    IReadOnlyList<ExecutionEventDto> Events);

public sealed record WorldDto(int Version, IReadOnlyList<ZoneDto> Zones);

public sealed record ZoneDto(
    string Id,
    string Name,
    IReadOnlyList<JarDto> Jars,
    WorkbenchDto? Workbench,
    string LiquidType,
    int LiquidCount,
    int Version,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    IReadOnlyList<LiquidStockDto>? LiquidStocks = null);

public sealed record LiquidStockDto(string Type, int Count, int ReservedCount, int AvailableCount);

public sealed record JarDto(string JarId, string Shape, string Liquid, int? ExecutionId);

public sealed record WorkbenchDto(
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<string> AcceptedLiquids,
    string StoredLiquidType,
    int StoredLiquidCount,
    int JarCapacity,
    int LiquidCapacity);

public sealed record OrderDto(
    int Index,
    string Type,
    IReadOnlyList<DemandDto> Demand,
    int Total,
    bool Feasible,
    string Stage,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Sources,
    bool CanFitAtEnd,
    string Status,
    string StatusText,
    ExecutionDto? Execution);

public sealed record DemandDto(string Shape, string Liquid, int Count);

public sealed record MonitorEventDto(int Tick, string Kind, int OrderIndex);

public sealed record ExecutionDto(
    int OrderIndex,
    string State,
    string Status,
    string StatusText,
    string StageName,
    int StageIndex,
    bool StageOk,
    IReadOnlyList<ExecutionEventDto> Events,
    int? ExecutionId,
    int StepCount,
    int EventCount,
    IReadOnlyList<JarDto> LockedJars,
    IReadOnlyList<string> ObserverErrors);

public sealed record ExecutionEventDto(
    string Kind,
    string Description,
    int JarCount,
    int Liquid,
    string? From,
    string? To,
    int Cost,
    int Sequence,
    int SchemaVersion,
    int? ExecutionId,
    int StageIndex,
    IReadOnlyList<JarDto>? Jars,
    IReadOnlyList<JarMoveDto>? JarMoves,
    IReadOnlyList<JarChangeDto>? JarChanges,
    LiquidMoveDto? LiquidMove,
    JarTransferDto? JarTransfer);

public sealed record JarMoveDto(string JarId, string Shape, string Liquid, int SourceIndex, int TargetIndex);

public sealed record JarChangeDto(
    string JarId,
    string Zone,
    int SlotIndex,
    string BeforeShape,
    string BeforeLiquid,
    string AfterShape,
    string AfterLiquid);

public sealed record LiquidMoveDto(string Type, int Moved, int Remaining);

public sealed record JarTransferDto(int Requested, int Moved, int Remaining);

public sealed record SchedulerTickDto(
    int Events,
    int Waiting,
    int Pumped,
    bool Blocked,
    IReadOnlyList<string> BlockReasons,
    IReadOnlyList<SchedulerStepDto> Steps);

public sealed record SchedulerStepDto(
    int ExecutionId,
    string Before,
    string After,
    bool Advanced,
    int EventCount,
    string? Description);

public sealed record FrameDto(
    int Index,
    string Label,
    string? Kind,
    WorldDto World,
    ExecutionEventDto? Event,
    long? CommitId = null,
    int? ExecutionId = null,
    IReadOnlyList<string>? Facts = null,
    bool SnapshotCaptureFailed = false,
    int? WorldVersion = null);

public sealed record PlaceRequest(string Zone, string Shape, string Liquid, int Count);

public sealed record RemoveJarRequest(string Zone, int Index);

public sealed record SavePresetRequest(string Name);

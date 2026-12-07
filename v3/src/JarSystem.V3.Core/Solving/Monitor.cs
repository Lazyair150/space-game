using System.Collections.ObjectModel;
using System;
using System.Collections.Generic;
using System.Linq;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Core.Solving;

/// <summary>订单在监视器中的结局。监视器不改世界，只记录订单状态。</summary>
public enum OrderOutcome
{
    Pending,
    Fulfilled,
    Aborted,
}

/// <summary>监视器对一张订单的只读读出。</summary>
public sealed record OrderReadout(
    OrderDemand Order,
    OrderOutcome Outcome,
    bool Feasible,
    string Stage,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Sources,
    bool CanFitAtEnd)
{
    /// <summary>模型路线上按边界顺序记录的工作台身份；空槽端为 null。</summary>
    public IReadOnlyList<WorkbenchId?> RouteWorkbenchIds { get; init; } = Array.Empty<WorkbenchId?>();

    /// <summary>
    /// 该订单计划的逻辑代价（<b>预测</b>口径）；不可行时为 0，不给出虚假预期。
    /// 它是"如果按计划走完要花多少"，不是已发生的消耗；已发生代价见执行侧的实际代价，
    /// 界面必须分别标注「预计 / 实际」（ADR-0008 V8）。
    /// </summary>
    public int PredictedCost { get; init; } = 0;

    /// <summary>规则求解器枚举出的来源/操作组合数量。</summary>
    public int RulePathCount { get; init; }

    /// <summary>被当前资源状态满足且代价最低的规则路径；供执行预览/启动复用。</summary>
    public ModelFeasibilityPath? SelectedPath { get; init; }

    /// <summary>是否已完整枚举规则路径；达到枚举上限时为 false。</summary>
    public bool RulePathsComplete { get; init; } = true;
}

/// <summary>监视事件：可行集变化、订单完成/中止。</summary>
public enum MonitorEventKind
{
    OrderBecameFeasible,
    OrderBecameInfeasible,
    OrderFulfilled,
    OrderAborted,
}

public sealed record MonitorEvent(int Tick, MonitorEventKind Kind, OrderDemand Order);

public sealed record MonitorSnapshot(
    int Tick,
    IReadOnlyList<MonitorEvent> Events,
    IReadOnlyList<OrderReadout> Readouts,
    IReadOnlyList<OrderDemand> FeasibleOrders);

/// <summary>
/// 只读观察者/读模型：每个时间刻度只读自由资源和订单，计算可行集并记录事件。
/// 不做执行、不做玩家选择；它不在世界状态里。见 09-求解器与执行器。
/// </summary>
public sealed class Monitor
{
    private readonly World _world;
    private readonly List<OrderDemand> _orders = new();
    private readonly ReadOnlyCollection<OrderDemand> _ordersView;
    private readonly List<OrderOutcome> _outcomes = new();
    private readonly List<OrderReadout> _readouts = new();
    private readonly ReadOnlyCollection<OrderReadout> _readoutsView;
    private readonly HashSet<OrderDemand> _feasible = new();
    private readonly List<MonitorEvent> _events = new();
    private readonly Dictionary<OrderDemand, (WorkbenchId? Main, WorkbenchId? Secondary, ModelFeasibilityResult Result)> _rulePaths = new();
    private int _tick;

    public Monitor(World world, IEnumerable<OrderDemand> orders)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(orders);
        _world = world;
        _ordersView = _orders.AsReadOnly();
        _readoutsView = _readouts.AsReadOnly();
        foreach (var order in orders)
        {
            _orders.Add(order);
            _outcomes.Add(OrderOutcome.Pending);
            _readouts.Add(BuildReadout(order, OrderOutcome.Pending));
        }
    }

    public IReadOnlyList<OrderDemand> Orders => _ordersView;

    public IReadOnlyList<OrderReadout> Readouts => _readoutsView;

    public IReadOnlyList<OrderDemand> FeasibleOrders => Array.AsReadOnly(_feasible.ToArray());

    public int Tick => _tick;

    /// <summary>测试用：实际调用求解器的次数（缓存命中不计）。</summary>
    internal int PlanSolves { get; private set; }

    public MonitorSnapshot Snapshot() => new(
        _tick,
        Array.AsReadOnly(_events.ToArray()),
        Array.AsReadOnly(_readouts.ToArray()),
        Array.AsReadOnly(_feasible.ToArray()));

    public OrderReadout Readout(OrderDemand order) => _readouts[IndexOf(order)];

    /// <summary>订单被交付：标记完成并移出可行集。</summary>
    public void Fulfill(OrderDemand order)
    {
        SetOutcome(order, OrderOutcome.Fulfilled);
        _feasible.Remove(order);
        _events.Add(new MonitorEvent(_tick, MonitorEventKind.OrderFulfilled, order));
    }

    /// <summary>订单被中止：标记中止并移出可行集。</summary>
    public void Abort(OrderDemand order)
    {
        SetOutcome(order, OrderOutcome.Aborted);
        _feasible.Remove(order);
        _events.Add(new MonitorEvent(_tick, MonitorEventKind.OrderAborted, order));
    }

    /// <summary>推进一个时间刻度：只读重算可行集，记录变化事件。</summary>
    public void RunTick()
    {
        _tick++;
        var next = new HashSet<OrderDemand>();
        for (var i = 0; i < _orders.Count; i++)
        {
            var readout = BuildReadout(_orders[i], _outcomes[i]);
            _readouts[i] = readout;
            if (_outcomes[i] != OrderOutcome.Pending || !readout.Feasible)
            {
                continue;
            }

            next.Add(_orders[i]);
            if (!_feasible.Contains(_orders[i]))
            {
                _events.Add(new MonitorEvent(_tick, MonitorEventKind.OrderBecameFeasible, _orders[i]));
            }
        }

        foreach (var lost in _feasible.Where(order => !next.Contains(order)))
        {
            _events.Add(new MonitorEvent(_tick, MonitorEventKind.OrderBecameInfeasible, lost));
        }

        _feasible.Clear();
        _feasible.UnionWith(next);
    }

    private void SetOutcome(OrderDemand order, OrderOutcome outcome)
    {
        var index = IndexOf(order);
        _outcomes[index] = outcome;
        _readouts[index] = BuildReadout(order, outcome);
    }

    private int IndexOf(OrderDemand order)
    {
        var index = _orders.IndexOf(order);
        if (index < 0)
        {
            throw new ArgumentException("订单不在监视器内。", nameof(order));
        }

        return index;
    }

    private ModelFeasibilityResult RulePathsFor(OrderDemand order)
    {
        var mainId = _world.Main.Workbench?.Id;
        var secondaryId = order.Type == OrderType.B ? _world.Secondary.Workbench?.Id : null;
        if (_rulePaths.TryGetValue(order, out var cached) &&
            cached.Main == mainId && cached.Secondary == secondaryId)
        {
            return cached.Result;
        }

        PlanSolves++;
        var result = ModelFeasibilityPlanner.Solve(_world, order);
        _rulePaths[order] = (mainId, secondaryId, result);
        return result;
    }

    private OrderReadout BuildReadout(OrderDemand order, OrderOutcome outcome)
    {
        var rules = RulePathsFor(order);
        var matched = rules.Paths
            .Where(path => path.Matches(_world))
            .OrderBy(path => path.PredictedCost(_world))
            .ThenBy(path => path.Signature, StringComparer.Ordinal)
            .FirstOrDefault();
        var feasible = matched is not null;
        var lastWorkbench = order.Type == OrderType.A
            ? _world.Main.Workbench
            : _world.Secondary.Workbench;
        var canFit = lastWorkbench is not null && order.TotalJars <= lastWorkbench.JarCapacity;
        var stage = outcome == OrderOutcome.Fulfilled
            ? "已交付"
            : outcome == OrderOutcome.Aborted
                ? "已中止"
                : feasible
                    ? "可行"
                    : rules.Paths.Count == 0
                        ? "不可行"
                        : "待定";
        var sources = matched is null
            ? new List<string>()
            : matched.SourceJars.Keys
                .Select(key => key.Zone switch
                {
                    ModelState.Resource => "资源区",
                    ModelState.Main => "主工作台",
                    ModelState.Secondary => "从工作台",
                    _ => "未知区域",
                })
                .Concat(matched.Operations.Select(operation =>
                    operation.OperationZone == ModelState.Main ? "主工作台" : "从工作台"))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        var missing = feasible
            ? new List<string>()
            : rules.Paths.Count == 0
                ? new List<string> { rules.Rejection ?? "工作台规则下不存在可行路径。" }
                : new List<string>
                {
                    rules.IsComplete
                        ? "当前资源状态尚未满足任何一条规则路径。"
                        : "当前资源状态尚未匹配到已枚举路径，且规则路径枚举尚未完成。"
                };
        var routeIds = _world.RouteFor(order.Type)
            .Skip(1)
            .Select(zone => zone.Workbench?.Id)
            .ToArray();
        return new OrderReadout(
            order,
            outcome,
            feasible,
            stage,
            Array.AsReadOnly(missing.ToArray()),
            Array.AsReadOnly(sources.ToArray()),
            canFit)
        {
            RouteWorkbenchIds = routeIds,
            PredictedCost = matched?.PredictedCost(_world) ?? 0,
            RulePathCount = rules.Paths.Count,
            SelectedPath = matched,
            RulePathsComplete = rules.IsComplete,
        };
    }

    private string MissingReason(OrderDemand order)
    {
        if (_world.Main.Workbench is null)
        {
            return "主工作台槽位为空，A/B 路线都不可行。";
        }

        if (order.Type == OrderType.B && _world.Secondary.Workbench is null)
        {
            return "从工作台槽位为空，B 路线不可行。";
        }

        return "模型找不到计划。";
    }
}

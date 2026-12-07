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

    /// <summary>当前读出中选出的具体路径数量；因子化规则空间不会全量物化路径组合。</summary>
    public int RulePathCount { get; init; }

    /// <summary>因子化规则空间中的单 Jar 规则选项总数。</summary>
    public int RuleOptionCount { get; init; }

    /// <summary>被当前资源状态满足且代价最低的规则路径；供执行预览/启动复用。</summary>
    public ModelFeasibilityPath? SelectedPath { get; init; }

    /// <summary>规则空间是否完整构造；不再受具体路径物化上限影响。</summary>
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
/// 只读观察者/读模型：规则路径由工作台配置与订单需求生成并缓存；每个时间刻度只匹配
/// 当前自由资源，计算可行集并记录事件。不做执行、不做玩家选择；它不在世界状态里。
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
    private readonly Dictionary<OrderDemand, (WorkbenchId? Main, WorkbenchId? Secondary, ModelFeasibilityRuleSpace RuleSpace)> _ruleSpaces = new();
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
            // 只有完整规则空间的当前匹配结果才能触发可行性丢失事件。
            if (_readouts[IndexOf(lost)].RulePathsComplete)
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

    private ModelFeasibilityRuleSpace RuleSpaceFor(OrderDemand order)
    {
        var mainId = _world.Main.Workbench?.Id;
        var secondaryId = order.Type == OrderType.B ? _world.Secondary.Workbench?.Id : null;
        if (_ruleSpaces.TryGetValue(order, out var cached) &&
            cached.Main == mainId && cached.Secondary == secondaryId)
        {
            return cached.RuleSpace;
        }

        PlanSolves++;
        var ruleSpace = ModelPlanner.BuildRuleSpace(_world, order);
        _ruleSpaces[order] = (mainId, secondaryId, ruleSpace);
        return ruleSpace;
    }

    private OrderReadout BuildReadout(OrderDemand order, OrderOutcome outcome)
    {
        var rules = RuleSpaceFor(order);
        // Monitor is the production inventory-matching entry point. It now uses
        // quantity-state search; the legacy Matcher remains available through
        // ModelPlanner for differential verification and compatibility.
        var matched = ModelFeasibilityQuantitySolver.FindBest(_world, order, rules, out _);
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
                    : rules.Rejection is not null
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
            : rules.Rejection is not null
                ? new List<string> { rules.Rejection }
                : new List<string>
                {
                    "当前库存尚未满足因子化规则空间中的任何可执行组合。"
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
            RulePathCount = matched is null ? 0 : 1,
            RuleOptionCount = rules.DemandGroups.Sum(group => group.Alternatives.Count) +
                              rules.Workbenches.Sum(bench => bench.HelperDrainAlternatives.Count),
            SelectedPath = matched,
            RulePathsComplete = true,
        };
    }
}

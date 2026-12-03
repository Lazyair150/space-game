using System;
using System.Collections.Generic;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

/// <summary>
/// 演示/宿主组合：把只读监视器与执行过程接起来。
/// 它不是世界实体；玩家显式推进时间刻度、显式选择一张可行订单；监视器本身不自动执行。
/// 见 09-求解器与执行器。
/// </summary>
public sealed class WorldMonitor
{
    private readonly World _world;
    private readonly Monitor _monitor;

    public WorldMonitor(World world, IEnumerable<OrderDemand> orders)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(orders);
        _world = world;
        _monitor = new Monitor(world, orders);
    }

    internal Monitor Monitor => _monitor;

    public IReadOnlyList<OrderDemand> Orders => _monitor.Orders;

    public IReadOnlyList<OrderReadout> Readouts => _monitor.Readouts;

    public IReadOnlyList<OrderDemand> FeasibleOrders => _monitor.FeasibleOrders;

    public int Tick => _monitor.Tick;

    public MonitorSnapshot Snapshot() => _monitor.Snapshot();

    public OrderReadout Readout(OrderDemand order) => _monitor.Readout(order);

    /// <summary>显式推进一个时间刻度；只重算监视结果，不动世界。</summary>
    public void TickOnce() => _monitor.RunTick();

    /// <summary>
    /// 玩家选择：只有当前可行集里的订单才能启动。
    /// 启动后跑完事务，按交付/中止回写监视器，并再推进一个刻度。
    /// </summary>
    public bool TryStart(OrderDemand order, out Execution? execution) => TryStart(order, null, out execution);

    public bool TryStart(OrderDemand order, Action<ExecutionEvent>? onEvent, out Execution? execution)
    {
        execution = null;
        if (!_monitor.FeasibleOrders.Contains(order))
        {
            return false;
        }

        try
        {
            execution = Execution.Create(_world, order, onEvent);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        var state = execution.Run();
        if (state == ExecutionState.Delivered)
        {
            _monitor.Fulfill(order);
        }
        else
        {
            _monitor.Abort(order);
        }

        _monitor.RunTick();
        return true;
    }
}

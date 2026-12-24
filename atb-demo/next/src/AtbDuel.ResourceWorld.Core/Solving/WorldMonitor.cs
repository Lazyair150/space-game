using System;
using System.Collections.Generic;
using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 演示/宿主组合：把只读监视器与执行过程接起来。
/// 它不是世界实体；玩家显式推进时间刻度、显式选择一张可行订单；监视器本身不自动执行。
/// </summary>
internal sealed class WorldMonitor
{
    private readonly Monitor _monitor;

    public WorldMonitor(World world, IEnumerable<OrderDemand> orders)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(orders);
        _monitor = new Monitor(world, orders);
    }

    internal void Fulfill(OrderDemand order) => _monitor.Fulfill(order);

    internal void Abort(OrderDemand order) => _monitor.Abort(order);

    public IReadOnlyList<OrderDemand> Orders => _monitor.Orders;

    public IReadOnlyList<OrderReadout> Readouts => _monitor.Readouts;

    public IReadOnlyList<OrderDemand> FeasibleOrders => _monitor.FeasibleOrders;

    public int Tick => _monitor.Tick;

    public MonitorSnapshot Snapshot() => _monitor.Snapshot();

    public OrderReadout Readout(OrderDemand order) => _monitor.Readout(order);

    /// <summary>显式推进一个时间刻度；只重算监视结果，不动世界。</summary>
    public void TickOnce() => _monitor.RunTick();
}

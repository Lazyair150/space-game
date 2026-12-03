using System.Collections.Generic;
using System.Linq;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class WorldMonitorTests
{
    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(type, counts);
    }

    private static (World World, OrderDemand Order, Jar Produced) UserExample()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var produced = TestData.Jar("方");
        world.Main.AddJar(produced);
        world.Secondary.AddJar(TestData.Jar("三角"));
        var order = Demand(OrderType.B, ("长", LiquidMark.Empty, 1), ("三角", LiquidMark.Empty, 1));
        return (world, order, produced);
    }

    [Fact]
    public void RawMonitorIsNotExposedAsPublicWorldMonitorApi()
    {
        Assert.Null(typeof(WorldMonitor).GetProperty("Monitor"));
        Assert.NotNull(typeof(WorldMonitor).GetMethod("Snapshot"));
        Assert.Contains(typeof(WorldMonitor).GetMethods(), method => method.Name == "TryStart");
    }

    [Fact]
    public void FeasibleOrderStartsAndDelivers()
    {
        var (world, order, _) = UserExample();
        var monitor = new WorldMonitor(world, new[] { order });
        monitor.TickOnce();

        Assert.True(monitor.TryStart(order, out var execution));
        Assert.NotNull(execution);
        Assert.Equal(ExecutionState.Delivered, execution!.State);
        Assert.Empty(monitor.FeasibleOrders);
        Assert.Empty(world.Order.Jars);
        Assert.Contains(
            monitor.Snapshot().Events,
            e => e.Kind == MonitorEventKind.OrderFulfilled && ReferenceEquals(e.Order, order));
    }

    [Fact]
    public void InfeasibleOrderCannotStart()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var order = Demand(OrderType.B, ("长", LiquidMark.Empty, 1));
        var monitor = new WorldMonitor(world, new[] { order });
        monitor.TickOnce();

        Assert.False(monitor.TryStart(order, out var execution));
        Assert.Null(execution);
        Assert.Empty(monitor.FeasibleOrders);
    }

    [Fact]
    public void PlayerMustTickBeforeSelecting()
    {
        var (world, order, _) = UserExample();
        var monitor = new WorldMonitor(world, new[] { order });

        Assert.False(monitor.TryStart(order, out _));
        monitor.TickOnce();
        Assert.True(monitor.TryStart(order, out _));
    }

    [Fact]
    public void TickIsExplicitAndReadOnly()
    {
        var (world, order, produced) = UserExample();
        var monitor = new WorldMonitor(world, new[] { order });

        Assert.Empty(monitor.FeasibleOrders);
        monitor.TickOnce();

        Assert.Equal(1, monitor.Tick);
        Assert.Single(monitor.FeasibleOrders);
        Assert.Single(world.Main.Jars);
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, produced));
        Assert.Empty(world.Order.Jars);
    }

    [Fact]
    public void StartRemovesFeasibleAndUpdatesReadout()
    {
        var (world, order, _) = UserExample();
        var monitor = new WorldMonitor(world, new[] { order });
        monitor.TickOnce();

        Assert.True(monitor.TryStart(order, out _));
        Assert.Empty(monitor.FeasibleOrders);
        Assert.Equal("已交付", monitor.Readout(order).Stage);
        Assert.Empty(monitor.Snapshot().FeasibleOrders);
    }
}

using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;
using Monitor = AtbDuel.ResourceWorld.Core.Solving.Monitor;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class MonitorTests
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

    private static (World World, OrderDemand Order, Jar Produced, Jar Passed) UserExample()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var produced = TestData.Jar("方");
        var passed = TestData.Jar("三角");
        world.Main.AddJar(produced);
        world.Secondary.AddJar(passed);
        var order = Demand(OrderType.B, ("长", LiquidMark.Empty, 1), ("三角", LiquidMark.Empty, 1));
        return (world, order, produced, passed);
    }

    [Fact]
    public void UserExampleReadoutIsFeasible()
    {
        var (world, order, _, _) = UserExample();
        var monitor = new Monitor(world, new[] { order });

        monitor.RunTick();

        var readout = monitor.Readout(order);
        Assert.True(readout.Feasible);
        Assert.Equal("可行", readout.Stage);
        Assert.Contains(order, monitor.FeasibleOrders);
        Assert.Contains(order, monitor.Snapshot().FeasibleOrders);
    }

    [Fact]
    public void InfeasibleOrderHasReasons()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var order = Demand(OrderType.B, ("长", LiquidMark.Empty, 1));
        var monitor = new Monitor(world, new[] { order });

        monitor.RunTick();

        var readout = monitor.Readout(order);
        Assert.False(readout.Feasible);
        Assert.Equal("待定", readout.Stage);
        Assert.NotEmpty(readout.Missing);
        Assert.True(readout.CanFitAtEnd);
    }

    [Fact]
    public void OrderBeyondLastCapacityCannotFit()
    {
        var main = new Workbench(
            1,
            7,
            new[] { TestData.Shape("圆"), TestData.Shape("方") },
            new[] { TestData.Shape("三角") },
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.AddJar(TestData.Jar("方"));
        var order = Demand(OrderType.A, ("方", LiquidMark.Empty, 2));
        var monitor = new Monitor(world, new[] { order });

        monitor.RunTick();

        var readout = monitor.Readout(order);
        Assert.False(readout.CanFitAtEnd);
        Assert.False(readout.Feasible);
    }

    [Fact]
    public void RunTickRecordsFeasibilityEvents()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var produced = TestData.Jar("方");
        world.Main.AddJar(produced);
        var order = Demand(OrderType.A, ("方", LiquidMark.Empty, 1));
        var monitor = new Monitor(world, new[] { order });

        monitor.RunTick();
        Assert.True(monitor.Readout(order).RulePathsComplete);
        Assert.Contains(
            monitor.Snapshot().Events,
            e => e.Kind == MonitorEventKind.OrderBecameFeasible && ReferenceEquals(e.Order, order));

        Assert.True(world.Main.RemoveJar(produced));
        monitor.RunTick();
        Assert.Contains(
            monitor.Snapshot().Events,
            e => e.Kind == MonitorEventKind.OrderBecameInfeasible && ReferenceEquals(e.Order, order));
        Assert.Empty(monitor.FeasibleOrders);
    }

    [Fact]
    public void FulfillMarksOrder()
    {
        var (world, order, _, _) = UserExample();
        var monitor = new Monitor(world, new[] { order });
        monitor.RunTick();

        monitor.Fulfill(order);

        Assert.Equal("已交付", monitor.Readout(order).Stage);
        Assert.Empty(monitor.FeasibleOrders);
        Assert.Contains(
            monitor.Snapshot().Events,
            e => e.Kind == MonitorEventKind.OrderFulfilled && ReferenceEquals(e.Order, order));
    }

    [Fact]
    public void AbortMarksOrder()
    {
        var (world, order, _, _) = UserExample();
        var monitor = new Monitor(world, new[] { order });
        monitor.RunTick();

        monitor.Abort(order);

        Assert.Equal("已中止", monitor.Readout(order).Stage);
        Assert.Empty(monitor.FeasibleOrders);
        Assert.Contains(
            monitor.Snapshot().Events,
            e => e.Kind == MonitorEventKind.OrderAborted && ReferenceEquals(e.Order, order));
    }

    [Fact]
    public void MonitorDoesNotMutateWorld()
    {
        var (world, order, produced, _) = UserExample();
        var mainLiquid = world.Main.Workbench!.StoredLiquidCount;
        var monitor = new Monitor(world, new[] { order });

        monitor.RunTick();
        _ = monitor.Readout(order);

        Assert.Single(world.Main.Jars);
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, produced));
        Assert.Equal(mainLiquid, world.Main.Workbench!.StoredLiquidCount);
    }

    [Fact]
    public void CachesRulePathsAcrossInventoryChanges()
    {
        var (world, order, _, _) = UserExample();
        var monitor = new Monitor(world, new[] { order });
        var initial = monitor.PlanSolves;

        monitor.RunTick();
        monitor.RunTick();

        Assert.Equal(initial, monitor.PlanSolves);

        world.Resource.AddJar(TestData.Jar("圆"));
        monitor.RunTick();

        Assert.Equal(initial, monitor.PlanSolves);
    }

    [Fact]
    public void InventoryChangesDoNotRecomputeRulePaths()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆", LiquidMark.Yang));
        var order = Demand(OrderType.A, ("圆", LiquidMark.Yang, 1));
        var monitor = new Monitor(world, new[] { order });
        var initial = monitor.PlanSolves;

        monitor.RunTick();
        monitor.RunTick();
        Assert.Equal(initial, monitor.PlanSolves);

        world.Secondary.AddJar(TestData.Jar("长"));
        monitor.RunTick();
        Assert.Equal(initial, monitor.PlanSolves);

        world.Main.AddJar(TestData.Jar("方"));
        monitor.RunTick();
        Assert.Equal(initial, monitor.PlanSolves);
    }

    [Fact]
    public void RulePathSetIsIndependentOfCurrentJarAndLiquidStocks()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var order = Demand(OrderType.B, ("长", LiquidMark.Yang, 1), ("三角", LiquidMark.Empty, 1));

        var before = ModelPlanner.Solve(world, order);
        world.Resource.AddJar(TestData.Jar("方"));
        world.Main.AddJar(TestData.Jar("圆", LiquidMark.Yang));
        world.Secondary.AddJar(TestData.Jar("长"));
        world.TryAddLiquid(world.Resource, LiquidMark.Yang, 3);
        world.TryAddLiquid(world.Main, LiquidMark.Yang, 1);

        var after = ModelPlanner.Solve(world, order);

        Assert.Equal(before.IsComplete, after.IsComplete);
        Assert.Equal(before.Paths.Count, after.Paths.Count);
        Assert.Equal(
            before.Paths.SelectMany(path => path.Jars),
            after.Paths.SelectMany(path => path.Jars));
    }

    [Fact]
    public void FinalWorkbenchCapacityIsAStockIndependentHardLimit()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 4),
            TestData.Secondary(jarCapacity: 5));
        var fits = Demand(OrderType.B, ("长", LiquidMark.Empty, 5));
        var exceeds = Demand(OrderType.B, ("长", LiquidMark.Empty, 6));

        var fitsResult = ModelPlanner.Solve(world, fits);
        var exceedsResult = ModelPlanner.Solve(world, exceeds);

        Assert.True(fitsResult.CanBeFeasible);
        Assert.Empty(exceedsResult.Paths);
        Assert.Contains("最终交付工作台", exceedsResult.Rejection!);
    }

    [Fact]
    public void SnapshotCarriesTickAndReadouts()
    {
        var (world, order, _, _) = UserExample();
        var monitor = new Monitor(world, new[] { order });

        monitor.RunTick();
        var snapshot = monitor.Snapshot();

        Assert.Equal(1, snapshot.Tick);
        Assert.Single(snapshot.Readouts);
        Assert.Single(snapshot.FeasibleOrders);
        Assert.NotEmpty(snapshot.Events);
    }
}

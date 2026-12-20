using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>WB-04/WB-05：空槽位在模型、规划器与监视器中的行为。</summary>
public sealed class SlotModelTests
{
    private static World DetachedMain()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        world.Seal();
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        return world;
    }

    private static World DetachedSecondary()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());
        world.Seal();
        Assert.True(world.TryDetachWorkbench(world.Secondary).Accepted);
        return world;
    }

    private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] lines) =>
        new(type, new Dictionary<JarType, int>(
            lines.Select(line => new KeyValuePair<JarType, int>(
                new JarType(new ShapeId(line.Shape), line.Liquid),
                line.Count))));

    [Fact]
    public void ModelWorldFromEmptySlotHasNullBenchAndZeroCapacity()
    {
        var world = DetachedMain();
        world.Resource.AddJar(TestData.Jar("方"));

        var model = ModelWorld.From(world, Demand(OrderType.A, ("方", LiquidMark.Empty, 1)));

        Assert.Null(model.Main);
        Assert.NotNull(model.Secondary);
        Assert.Equal(0, model.Route[0].JarCapacity);
        Assert.False(model.Route[0].ToIsWorkbench);
    }

    [Fact]
    public void PlannerRejectsRouteAWhenMainSlotIsEmpty()
    {
        var world = DetachedMain();
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 1));

        Assert.Empty(ModelPlanner.Solve(world, demand).Paths);
    }

    [Fact]
    public void PlannerRejectsRouteBWhenSecondarySlotIsEmpty()
    {
        var world = DetachedSecondary();
        world.Resource.AddJar(TestData.Jar("长"));

        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1));

        Assert.Empty(ModelPlanner.Solve(world, demand).Paths);
    }

    [Fact]
    public void PlannerStillSolvesRouteAWhenSecondarySlotIsEmpty()
    {
        var world = DetachedSecondary();
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = Demand(OrderType.A, ("方", LiquidMark.Yang, 1));

        Assert.NotEmpty(ModelPlanner.Solve(world, demand).Paths);
    }

    [Fact]
    public void MonitorExplainsEmptyMainSlot()
    {
        var world = DetachedMain();
        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 1));
        var monitor = new AtbDuel.ResourceWorld.Core.Solving.Monitor(world, new[] { demand });

        var readout = monitor.Readout(demand);

        Assert.False(readout.Feasible);
        Assert.Contains(readout.Missing, reason => reason.Contains("主工作台槽位为空"));
    }

    [Fact]
    public void MonitorExplainsEmptySecondarySlotForRouteB()
    {
        var world = DetachedSecondary();
        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1));
        var monitor = new AtbDuel.ResourceWorld.Core.Solving.Monitor(world, new[] { demand });

        var readout = monitor.Readout(demand);

        Assert.False(readout.Feasible);
        Assert.Contains(readout.Missing, reason => reason.Contains("从工作台槽位为空"));
    }
}

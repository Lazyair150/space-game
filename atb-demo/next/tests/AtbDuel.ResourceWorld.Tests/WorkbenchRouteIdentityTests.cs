using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>P1c：模型路线与监视读出携带 Workbench 身份，而不是只靠固定 Zone 索引。</summary>
public sealed class WorkbenchRouteIdentityTests
{
    [Fact]
    public void ModelBoundariesCarryInstalledWorkbenchIdentity()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var secondary = TestData.Secondary();
        var world = new World(main, secondary);
        Assert.True(world.Seal().Accepted);

        var model = ModelWorld.From(world, Demand(OrderType.B, ("长", LiquidMark.Empty, 1)));

        Assert.Equal(main.Id, model.Route[0].ToWorkbenchId);
        Assert.Equal(main.Id, model.Route[1].FromWorkbenchId);
        Assert.Equal(secondary.Id, model.Route[1].ToWorkbenchId);
        Assert.Equal(secondary.Id, model.Route[2].FromWorkbenchId);
        Assert.Null(model.Route[2].ToWorkbenchId);
    }

    [Fact]
    public void EmptySlotContributesNoWorkbenchIdentity()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var world = new World(main, null);
        Assert.True(world.Seal().Accepted);

        var model = ModelWorld.From(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.Equal(main.Id, model.Route[0].ToWorkbenchId);
        Assert.Null(model.Route[1].ToWorkbenchId);
        Assert.Null(model.Route[0].FromWorkbenchId);
    }

    [Fact]
    public void MonitorReadoutCarriesRouteWorkbenchIdentity()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var world = new World(main, null);
        Assert.True(world.BootstrapAddJar(world.Resource, TestData.Jar("圆")).Accepted);
        Assert.True(world.Seal().Accepted);
        var monitor = new AtbDuel.ResourceWorld.Core.Solving.Monitor(world, new[] { Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)) });

        var readout = monitor.Readouts[0];

        Assert.True(readout.Feasible);
        Assert.Contains(main.Id, readout.RouteWorkbenchIds);
    }

    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] lines)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var (shape, liquid, count) in lines)
        {
            counts[new JarType(TestData.Shape(shape), liquid)] = count;
        }

        return new OrderDemand(type, counts);
    }
}

using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>WB-06：Execution 创建时对空槽位的拓扑校验。</summary>
public sealed class ExecutionSlotTests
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
    public void CreateRejectsOrderWhenMainSlotIsEmpty()
    {
        var world = DetachedMain();
        world.Resource.AddJar(TestData.Jar("方"));
        var version = world.Version;

        var exception = Assert.Throws<InvalidOperationException>(
            () => Execution.Create(world, Demand(OrderType.A, ("方", LiquidMark.Empty, 1))));

        Assert.Contains("主工作台槽位为空", exception.Message);
        Assert.Equal(version, world.Version);
    }

    [Fact]
    public void CreateRejectsRouteBWhenSecondarySlotIsEmpty()
    {
        var world = DetachedSecondary();
        world.Resource.AddJar(TestData.Jar("长"));
        var version = world.Version;

        var exception = Assert.Throws<InvalidOperationException>(
            () => Execution.Create(world, Demand(OrderType.B, ("长", LiquidMark.Yang, 1))));

        Assert.Contains("从工作台槽位为空", exception.Message);
        Assert.Equal(version, world.Version);
    }

    [Fact]
    public void SchedulerReportsStartFailureInsteadOfThrowingOnEmptySlot()
    {
        var world = DetachedMain();
        world.Resource.AddJar(TestData.Jar("方"));
        var scheduler = new WorldScheduler(world);

        var started = scheduler.TryStart(Demand(OrderType.A, ("方", LiquidMark.Empty, 1)), out var execution);

        Assert.False(started);
        Assert.Null(execution);
    }

    [Fact]
    public void RouteAStillRunsWhenOnlySecondarySlotIsEmpty()
    {
        var world = DetachedSecondary();
        world.Resource.AddJar(TestData.Jar("方"));
        var demand = Demand(OrderType.A, ("方", LiquidMark.Yang, 1));
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(demand, out var execution));
        var result = scheduler.RunUntilIdle();

        Assert.NotNull(execution);
        Assert.Equal(ExecutionState.Delivered, execution!.State);
        Assert.False(result.Blocked);
    }
}

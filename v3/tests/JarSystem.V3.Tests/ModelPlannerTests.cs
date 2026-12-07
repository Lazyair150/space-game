using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using JarSystem.V3.Core.Solving.Model;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class ModelPlannerTests
{
    [Fact]
    public void GateActionCostCountsEveryLiquidUnit()
    {
        var action = new GateAction(
            0,
            "source",
            "target",
            new Dictionary<ModelJar, int>(),
            LiquidMark.Yang,
            liquidCount: 3);

        Assert.Equal(3, action.Cost);
    }

    [Fact]
    public void PlannerKeepsYinAndYangInResourceAndSelectsWorkbenchAcceptedLiquid()
    {
        var world = new World(
            TestData.MainWorkbench(storedLiquidType: LiquidMark.Yin, storedLiquidCount: 0),
            TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yin, 1));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));

        var model = ModelWorld.From(world, Demand(OrderType.A, ("圆", LiquidMark.Yin, 1)));
        var initial = model.Initial;
        Assert.Equal(1, initial.LiquidCountOf(ModelState.Resource, LiquidMark.Yin));
        Assert.Equal(2, initial.LiquidCountOf(ModelState.Resource, LiquidMark.Yang));

        var plan = ModelPlanner.Solve(model);
        Assert.NotNull(plan);
        var transfer = Assert.Single(plan!.Actions.OfType<GateAction>(), action => action.LiquidCount > 0);
        Assert.Equal(LiquidMark.Yin, transfer.LiquidType);
        Assert.Equal(1, transfer.LiquidCount);
    }

    [Fact]
    public void UserExampleLogicalCostIsFive()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));

        var demand = Demand(
            OrderType.B,
            ("长", LiquidMark.Empty, 1),
            ("三角", LiquidMark.Empty, 1));

        var plan = ModelPlanner.Solve(ModelWorld.From(world, demand));

        Assert.NotNull(plan);
        Assert.Equal(5, plan!.Cost);
        Assert.Equal(3, plan.GateCount);
        Assert.Equal(1, plan.OperationCount);
    }

    [Fact]
    public void AOrderLogicalCostIsTwo()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));

        var demand = Demand(OrderType.A, ("三角", LiquidMark.Empty, 1));

        var plan = ModelPlanner.Solve(ModelWorld.From(world, demand));

        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Cost);
        Assert.Equal(2, plan.GateCount);
        Assert.Equal(1, plan.OperationCount);
    }

    [Fact]
    public void ReshapeThenFillChainIsUnreachableInTheModel()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));

        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1));

        Assert.Null(ModelPlanner.Solve(ModelWorld.From(world, demand)));
    }

    [Fact]
    public void OrderExceedingLastWorkbenchCapacityIsUnreachableInTheModel()
    {
        var world = new World(TestData.MainWorkbench(jarCapacity: 4), TestData.Secondary());

        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 5));

        Assert.Null(ModelPlanner.Solve(ModelWorld.From(world, demand)));
    }

    [Fact]
    public void LockedJarInTargetZoneStillOccupiesModelCapacity()
    {
        var world = new World(TestData.MainWorkbench(jarCapacity: 1, storedLiquidCount: 1), TestData.Secondary());
        var blocker = TestData.Jar("方");
        blocker.ExecutionId = 7;
        world.Main.AddJar(blocker);
        world.Resource.AddJar(TestData.Jar("圆"));

        var model = ModelWorld.From(world, Demand(OrderType.A, ("三角", LiquidMark.Empty, 1)));

        Assert.Equal(1, model.Initial.JarOccupancyOf(ModelState.Main));
        Assert.Equal(0, model.Initial.JarCountOf(ModelState.Main));
        Assert.Null(ModelPlanner.Solve(model));
    }

    [Fact]
    public void ReservedLiquidCountsAsOccupancyButNotUsableStock()
    {
        var world = new World(TestData.MainWorkbench(liquidCapacity: 2, storedLiquidCount: 1), TestData.Secondary());
        Assert.True(world.Main.TryAddLiquid(LiquidMark.Yang, 1));
        world.Main.AddReservedLiquid(7, LiquidMark.Yang, 1);

        var model = ModelWorld.From(world, Demand(OrderType.A, ("三角", LiquidMark.Empty, 1)));

        Assert.Equal(1, model.Initial.LiquidCountOf(ModelState.Main));
        Assert.Equal(2, model.Initial.LiquidOccupancyOf(ModelState.Main));
        Assert.Equal(2, model.Initial.LiquidOccupancyOf(ModelState.Main, LiquidMark.Yang));
    }

    [Fact]
    public void SharedStoredAndBulkLiquidLogicalCostIsSeven()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var demand = Demand(
            OrderType.A,
            ("圆", LiquidMark.Yang, 1),
            ("方", LiquidMark.Yang, 1));

        var plan = ModelPlanner.Solve(ModelWorld.From(world, demand));

        Assert.NotNull(plan);
        Assert.Equal(7, plan!.Cost);
        Assert.Equal(2, plan.GateCount);
        Assert.Equal(2, plan.OperationCount);
    }

    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var (shape, liquid, count) in items)
        {
            counts[new JarType(TestData.Shape(shape), liquid)] = count;
        }

        return new OrderDemand(type, counts);
    }
}

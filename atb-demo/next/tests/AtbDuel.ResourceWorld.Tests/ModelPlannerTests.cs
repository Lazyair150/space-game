using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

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
    public void UserExampleSelectsAReversePathWithPredictedCostFive()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));
        var demand = Demand(
            OrderType.B,
            ("长", LiquidMark.Empty, 1),
            ("三角", LiquidMark.Empty, 1));

        var ruleSpace = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPath(world, demand, ruleSpace);

        Assert.NotNull(selected);
        Assert.Equal(5, selected!.PredictedCost(world));
        Assert.Contains(selected!.Operations, operation =>
            operation.OperationZone == ModelState.Secondary &&
            operation.SourceType.Shape == TestData.Shape("方") &&
            operation.TargetType == new JarType(TestData.Shape("长"), LiquidMark.Empty));
    }

    [Fact]
    public void AOrderCanBeSatisfiedByOneMainWorkbenchReshape()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        var demand = Demand(OrderType.A, ("三角", LiquidMark.Empty, 1));

        var result = ModelPlanner.Solve(world, demand);
        var selected = result.Paths.Single(path => path.Matches(world));

        Assert.Equal(2, selected.PredictedCost(world));
        Assert.Single(selected.Operations);
        Assert.Equal(ModelState.Main, selected.Operations[0].OperationZone);
    }

    [Fact]
    public void OneJarCannotBeReshapedAndThenFilledAcrossTwoWorkbenches()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1));

        var result = ModelPlanner.Solve(world, demand);

        Assert.NotEmpty(result.Paths);
        Assert.DoesNotContain(result.Paths, path => path.Matches(world));
    }

    [Fact]
    public void OrderExceedingFinalWorkbenchCapacityHasNoRulePath()
    {
        var world = new World(TestData.MainWorkbench(jarCapacity: 4), TestData.Secondary());
        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 5));

        var result = ModelPlanner.Solve(world, demand);

        Assert.Empty(result.Paths);
        Assert.Contains("最终交付工作台", result.Rejection!);
    }

    [Fact]
    public void BOrderCanBypassSmallerMainCapacityWhenAllRequiredJarsStartAtSecondary()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 4),
            TestData.Secondary(jarCapacity: 5));
        var demand = Demand(OrderType.B, ("长", LiquidMark.Empty, 5));
        for (var i = 0; i < 5; i++)
            world.Secondary.AddJar(TestData.Jar("长"));

        var result = ModelPlanner.Solve(world, demand);

        Assert.Contains(result.Paths, path =>
            path.Matches(world) &&
            path.SourceJars.Keys.All(source => source.Zone == ModelState.Secondary));
    }

    [Fact]
    public void LockedJarInTargetWorkbenchOccupiesCapacityButCannotSatisfyPath()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 1, storedLiquidCount: 1),
            TestData.Secondary());
        var blocker = TestData.Jar("方");
        blocker.ExecutionId = 7;
        world.Main.AddJar(blocker);
        world.Resource.AddJar(TestData.Jar("圆"));
        var demand = Demand(OrderType.A, ("三角", LiquidMark.Empty, 1));

        var rules = ModelPlanner.Solve(world, demand);
        var model = ModelWorld.From(world, demand);

        Assert.Equal(1, model.Initial.JarOccupancyOf(ModelState.Main));
        Assert.Equal(0, model.Initial.JarCountOf(ModelState.Main));
        Assert.NotEmpty(rules.Paths);
        Assert.All(rules.Paths, path => Assert.False(path.Matches(world)));
    }

    [Fact]
    public void ReservedLiquidCountsAsOccupancyButNotUsableStockInExecutionSnapshot()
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
    public void MainHelperDrainCanSupplyLiquidToSecondaryWorkbench()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0));
        world.Main.AddJar(TestData.Jar("长"));
        world.Main.AddJar(TestData.Jar("方", LiquidMark.Yang));
        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1));

        var result = ModelPlanner.Solve(world, demand);
        var selected = result.Paths.First(path => path.Matches(world));
        var model = ModelWorld.From(world, demand);
        var plan = selected.BuildPlan(model, world);
        var mainToSecondary = Assert.Single(
            plan.Actions.OfType<GateAction>(),
            action => action.GateIndex == 1);

        Assert.Contains(selected.Operations, operation =>
            operation.OperationZone == ModelState.Main &&
            operation.OperationKind == WorkbenchOperationKind.Drain &&
            operation.IsHelper);
        Assert.Equal(LiquidMark.Yang, mainToSecondary.LiquidType);
        Assert.Equal(1, mainToSecondary.LiquidCount);
    }

    [Fact]
    public void BRouteMatcherDoesNotReuseOneJarAcrossTwoDistinctDemandGroups()
    {
        var main = new Workbench(
            jarCapacity: 3,
            liquidCapacity: 2,
            mainTypeIds: new[] { new JarTypeId(11) },
            extraTypeIds: new[] { new JarTypeId(12) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 1);
        var secondary = new Workbench(
            jarCapacity: 3,
            liquidCapacity: 2,
            mainTypeIds: new[] { new JarTypeId(13) },
            extraTypeIds: new[] { new JarTypeId(11) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 1);
        var world = new World(main, secondary);
        world.Resource.AddJar(new Jar(new JarType(new JarTypeId(11), LiquidMark.Empty)));
        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int>
            {
                [new JarType(new JarTypeId(12), LiquidMark.Empty)] = 1,
                [new JarType(new JarTypeId(13), LiquidMark.Empty)] = 1,
            });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPath(world, demand, rules);

        Assert.Null(selected);
    }

    [Fact]
    public void SecondaryLocalHelperDrainCanSupplyFinalWorkbenchFill()
    {
        var main = new Workbench(
            jarCapacity: 3,
            liquidCapacity: 2,
            mainTypeIds: new[] { new JarTypeId(11), new JarTypeId(12) },
            extraTypeIds: new[] { new JarTypeId(13) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0);
        var secondary = new Workbench(
            jarCapacity: 2,
            liquidCapacity: 2,
            mainTypeIds: new[] { new JarTypeId(13) },
            extraTypeIds: new[] { new JarTypeId(11) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0);
        var world = new World(main, secondary);
        world.Resource.AddJar(new Jar(new JarType(new JarTypeId(13), LiquidMark.Empty)));
        world.Secondary.AddJar(new Jar(new JarType(new JarTypeId(11), LiquidMark.Yang)));
        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int>
            {
                [new JarType(new JarTypeId(13), LiquidMark.Yang)] = 1,
            });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPath(world, demand, rules);

        Assert.NotNull(selected);
        Assert.Contains(selected!.Operations, operation =>
            operation.OperationZone == ModelState.Secondary &&
            operation.OperationKind == WorkbenchOperationKind.Drain &&
            operation.IsHelper);
        Assert.Contains(selected.Operations, operation =>
            operation.OperationZone == ModelState.Secondary &&
            operation.OperationKind == WorkbenchOperationKind.Fill &&
            !operation.IsHelper);
        Assert.True(selected.Matches(world));
    }

    [Fact]
    public void SharedStoredAndBulkLiquidPredictedCostIsSeven()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var demand = Demand(
            OrderType.A,
            ("圆", LiquidMark.Yang, 1),
            ("方", LiquidMark.Yang, 1));

        var result = ModelPlanner.Solve(world, demand);
        var selected = result.Paths
            .Where(path => path.Matches(world))
            .OrderBy(path => path.PredictedCost(world))
            .ThenBy(path => path.Signature, System.StringComparer.Ordinal)
            .FirstOrDefault();

        Assert.NotNull(selected);
        Assert.Equal(7, selected!.PredictedCost(world));
        Assert.Equal(2, selected!.Operations.Count);
    }

    [Fact]
    public void RulePathSetDoesNotChangeWhenWorldInventoryChanges()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1), ("三角", LiquidMark.Empty, 1));

        var before = ModelPlanner.Solve(world, demand);
        world.Resource.AddJar(TestData.Jar("方"));
        world.Main.AddJar(TestData.Jar("圆", LiquidMark.Yang));
        world.Secondary.AddJar(TestData.Jar("长"));
        world.TryAddLiquid(world.Resource, LiquidMark.Yang, 3);
        world.TryAddLiquid(world.Main, LiquidMark.Yang, 1);
        var after = ModelPlanner.Solve(world, demand);

        Assert.Equal(before.IsComplete, after.IsComplete);
        Assert.Equal(before.Paths.Select(path => path.Signature), after.Paths.Select(path => path.Signature));
    }

    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var (shape, liquid, count) in items)
            counts[new JarType(TestData.Shape(shape), liquid)] = count;
        return new OrderDemand(type, counts);
    }
}

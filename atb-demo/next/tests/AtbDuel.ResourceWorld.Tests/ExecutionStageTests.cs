using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ExecutionStageTests
{
    [Fact]
    public void UserExamplePassesEveryStage()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));
        var demand = Demand(OrderType.B, ("长", 1), ("三角", 1));

        var execution = Execution.Create(world, demand);
        var stageCount = execution.Plan.Actions.Count(static action => action is not PhaseAdvanceAction);

        Assert.True(execution.StageOk);
        Assert.Equal(0, execution.StageIndex);
        Assert.NotEqual("完成", execution.StageName);

        execution.Run();

        Assert.Equal(ExecutionState.Delivered, execution.State);
        Assert.True(execution.StageOk);
        Assert.Equal(stageCount, execution.StageIndex);
        Assert.Equal("完成", execution.StageName);
    }

    [Fact]
    public void ExecutionUsesMainHelperLiquidForSecondaryWorkbenchOperation()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0));
        var source = TestData.Jar("长");
        var helper = TestData.Jar("方", LiquidMark.Yang);
        world.Main.AddJar(source);
        world.Main.AddJar(helper);
        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1,
            });

        var execution = Execution.Create(world, demand);
        execution.Run();

        Assert.Equal(ExecutionState.Delivered, execution.State);
        Assert.Equal(new JarType(TestData.Shape("方"), LiquidMark.Empty), helper.Type);
        Assert.Same(helper, Assert.Single(world.Main.Jars));
        Assert.Empty(world.Order.Jars);
        Assert.Contains(execution.Events, item =>
            item.Kind == ExecutionEventKind.Delivered && item.JarCount == 1);
    }

    [Fact]
    public void EventsCarrySequenceSchemaAndStage()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));
        var demand = Demand(OrderType.B, ("长", 1), ("三角", 1));

        var execution = Execution.Create(world, demand);
        execution.Run();

        Assert.Equal(
            Enumerable.Range(1, execution.Events.Count),
            execution.Events.Select(static e => e.Sequence));
        Assert.All(execution.Events, e => Assert.Equal(10, e.SchemaVersion));
        Assert.All(execution.Events, e => Assert.Equal(execution.ExecutionId, e.ExecutionId));
        Assert.Equal(execution.StageIndex, execution.Events.Last().StageIndex);
    }

    [Fact]
    public void StageRequirementsKeepOperatedDimension()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));
        var demand = Demand(OrderType.B, ("长", 1), ("三角", 1));
        var model = ModelWorld.From(world, demand);
        var rules = ModelPlanner.Solve(world, demand);
        var path = rules.Paths.First(candidate => candidate.Matches(world));
        var plan = path.BuildPlan(model, world);
        var stages = ModelStages.Build(model, plan.Actions);
        Assert.Contains(stages, stage => stage.Requirements.Any(requirement => requirement.Operated));
    }

    [Fact]
    public void StageCheckIsReadOnly()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 1);
        var world = new World(main, TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("方"), LiquidMark.Yang)] = 1 });

        var execution = Execution.Create(world, demand);
        // 放闸现在跨两步：登记 → 世界处理 → 取回结果（ADR-0016 H3）。
        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.Equal(ExecutionState.Ready, execution.State);

        main.RemoveLiquid(1);

        var before = execution.Events.Count;
        var check = execution.EvaluateCurrentStage();

        Assert.False(check.Satisfied);
        Assert.NotEmpty(check.Problems);
        Assert.Equal(ExecutionState.Ready, execution.State);
        Assert.Equal(before, execution.Events.Count);
        Assert.True(execution.StageOk);
    }

    [Fact]
    public void IntermediateResourceShortageDoesNotDecideOrderFailure()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 1);
        var world = new World(main, TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("方"), LiquidMark.Yang)] = 1 });

        var execution = Execution.Create(world, demand);
        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.Equal(1, execution.StageIndex);
        Assert.True(execution.StageOk);

        // 外部消耗使后续 Fill 不再具备预测条件；这只影响实际轨迹，不提前判定订单失败。
        main.RemoveLiquid(1);

        Assert.Equal(ExecutionState.Failed, execution.Run());
        Assert.False(execution.StageOk);
        var failed = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Failed);
        Assert.StartsWith("最终验收未通过", failed.Description, StringComparison.Ordinal);
        Assert.Contains(failed.StepChecks!, check => check.Code == "DeliveryDemandMatches" && !check.Passed);
        Assert.DoesNotContain(execution.Events, item =>
            item.Kind == ExecutionEventKind.Failed &&
            item.StepChecks?.Any(check => check.Code == "CurrentStageSatisfied") == true);
        Assert.Contains(execution.Events, item =>
            item.Kind == ExecutionEventKind.ActionSkipped &&
            item.StepChecks?.Any(check => check.Code == "WorkbenchOperationExecuted" && !check.Passed) == true);
    }

    private static OrderDemand Demand(OrderType type, params (string Shape, int Count)[] items) =>
        new(
            type,
            items.ToDictionary(
                static item => new JarType(TestData.Shape(item.Shape), LiquidMark.Empty),
                static item => item.Count));
}

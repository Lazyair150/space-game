using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorldInvariantTests
{
    [Fact]
    public void ValidWorldHasNoProblems()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));

        Assert.Empty(WorldInvariants.Check(world));
    }


    [Fact]
    public void ActiveExecutionReservationsAreRecognizedAndTerminalReservationsAreRejected()
    {
        var main = new Workbench(
            4, 4,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        var jar = TestData.Jar("长");
        world.Main.AddJar(jar);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1,
            });

        var execution = Execution.Create(world, demand);
        Assert.Empty(WorldInvariants.Check(world, new[] { execution }));
        Assert.Equal(1, world.Main.ReservedLiquidCountFor(execution.ExecutionId!.Value));

        execution.Abort("test cleanup");
        Assert.Empty(WorldInvariants.Check(world, new[] { execution }));

        Assert.True(world.Main.TryReserveLiquid(
            LiquidMark.Yang, 1, execution.ExecutionId.Value));
        var problems = WorldInvariants.Check(world, new[] { execution });
        Assert.Contains(problems, problem => problem.Contains("终态执行", StringComparison.Ordinal));
    }


    [Fact]
    public void QueueEntriesMustReferenceAnActiveExecutionAndItsLockedJar()
    {
        var main = new Workbench(
            4, 4,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        var jar = TestData.Jar("长");
        world.Main.AddJar(jar);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1,
            });
        var execution = Execution.Create(world, demand);

        for (var attempt = 0; attempt < 10 && execution.State != ExecutionState.WaitingBench; attempt++)
            TestData.StepThroughGate(world, execution);
        Assert.Equal(ExecutionState.WaitingBench, execution.State);
        Assert.Empty(WorldInvariants.Check(world, new[] { execution }));

        execution.Abort("test cleanup");
        world.Main.Workbench!.OperationQueue.Enqueue(
            execution.ExecutionId!.Value,
            WorkbenchOperation.Fill(),
            jar);

        var problems = WorldInvariants.Check(world, new[] { execution });
        Assert.Contains(problems, problem => problem.Contains("已终止的执行", StringComparison.Ordinal));
    }


    [Fact]
    public void DetectsCachedQueueResultForTerminalExecution()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("方");
        world.Main.AddJar(jar);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1,
            });
        var execution = Execution.Create(world, demand);
        var id = execution.ExecutionId!.Value;
        execution.Abort("test cleanup");

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(id, WorkbenchOperation.Fill(), jar);
        var rejected = queue.TryExecuteHead();
        Assert.False(rejected.Executed);
        Assert.True(queue.HasPendingResultForExecution(id));

        var problems = WorldInvariants.Check(world, new[] { execution });
        Assert.Contains(problems, problem => problem.Contains("队列结果缓存", StringComparison.Ordinal));
    }

    [Fact]
    public void DetectsJarInTwoZones()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);
        world.Order.AddJar(jar);

        var problems = WorldInvariants.Check(world);

        Assert.Contains(problems, static problem => problem.Contains("同时在", StringComparison.Ordinal));
    }
}

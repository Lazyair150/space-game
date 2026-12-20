using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorkbenchQueueTests
{
    [Fact]
    public void TwoExecutionsExecuteInEnqueueOrder()
    {
        var bench = TestData.MainWorkbench();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        first.ExecutionId = 7;
        second.ExecutionId = 8;
        bench.AddJar(first);
        bench.AddJar(second);

        var queue = bench.OperationQueue;
        Assert.Equal(0, queue.Enqueue(7, WorkbenchOperation.Fill(), first));
        Assert.Equal(1, queue.Enqueue(8, WorkbenchOperation.Fill(), second));
        Assert.Equal(2, queue.Count);

        // 入队不占用、不改变 jar。
        Assert.Equal(LiquidMark.Empty, first.Type.Liquid);
        Assert.Equal(LiquidMark.Empty, second.Type.Liquid);
        Assert.Equal(7, queue.Head!.ExecutionId);

        var head = queue.TryExecuteHead();
        Assert.True(head.Executed);
        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), first.Type);

        // 第二个还在等，没被执行。
        Assert.Equal(LiquidMark.Empty, second.Type.Liquid);
        Assert.Equal(8, queue.Head!.ExecutionId);
        Assert.Equal(1, queue.Count);

        var next = queue.TryExecuteHead();
        Assert.True(next.Executed);
        Assert.Equal(new JarType(TestData.Shape("方"), LiquidMark.Yang), second.Type);
        Assert.Empty(queue.Entries);
    }

    [Fact]
    public void CancelExecutionCompactsQueue()
    {
        var bench = TestData.MainWorkbench();
        var jars = new[]
        {
            TestData.Jar("圆"),
            TestData.Jar("方"),
            TestData.Jar("圆"),
            TestData.Jar("方"),
        };
        foreach (var jar in jars)
        {
            bench.AddJar(jar);
        }

        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jars[0]);
        queue.Enqueue(8, WorkbenchOperation.Fill(), jars[1]);
        queue.Enqueue(7, WorkbenchOperation.Fill(), jars[2]);
        queue.Enqueue(8, WorkbenchOperation.Fill(), jars[3]);

        var canceled = queue.CancelExecution(7);

        Assert.Equal(2, canceled.Count);
        Assert.Same(jars[0], canceled[0].Jar);
        Assert.Same(jars[2], canceled[1].Jar);
        Assert.Equal(2, queue.Count);
        Assert.Equal(new[] { 8, 8 }, queue.Entries.Select(entry => entry.ExecutionId));
        Assert.Same(jars[1], queue.Entries[0].Jar);
        Assert.Same(jars[3], queue.Entries[1].Jar);
        Assert.DoesNotContain(queue.Entries, entry => entry.ExecutionId == 7);
    }

    [Fact]
    public void FailedHeadReportsAndStaysUntilCanceled()
    {
        var bench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        bench.AddJar(jar);

        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);

        // 队首执行前 jar 已不属该执行；操作不执行，队列不前进。
        jar.ExecutionId = 8;
        var result = queue.TryExecuteHead();

        Assert.True(result.HasHead);
        Assert.False(result.Executed);
        Assert.NotNull(result.FailureReason);
        Assert.Contains("不属", result.FailureReason!);
        Assert.Equal(1, queue.Count);
        Assert.Equal(LiquidMark.Empty, jar.Type.Liquid);

        var canceled = queue.CancelExecution(7);
        Assert.Single(canceled);
        Assert.Empty(queue.Entries);
    }

    [Fact]
    public void WorldQueueConsumesOnlyTheExecutingOwnersReservationAtomically()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        world.Main.AddJar(jar);
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);
        var beforeVersion = world.Version;

        var result = queue.TryExecuteHead();

        Assert.True(result.Executed);
        Assert.Equal(LiquidMark.Yang, jar.Type.Liquid);
        Assert.Equal(1, world.Main.StoredLiquidCount);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Equal(beforeVersion + 1, world.Version);
        Assert.Empty(queue.Entries);
    }

    [Fact]
    public void WorldQueueCanConsumeAvailableLiquidWithoutTouchingForeignReservation()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        world.Main.AddJar(jar);
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 8));

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);

        var result = queue.TryExecuteHead();

        Assert.True(result.Executed);
        Assert.Equal(LiquidMark.Yang, jar.Type.Liquid);
        Assert.Equal(1, world.Main.StoredLiquidCount);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Main.AvailableLiquidCount);
    }

    [Fact]
    public void WorldQueueCannotConsumeAnotherExecutionsReservation()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        world.Main.AddJar(jar);
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 8));

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);

        var result = queue.TryExecuteHead();

        Assert.False(result.Executed);
        Assert.Contains("可用量不足", result.FailureReason);
        Assert.Equal(LiquidMark.Empty, jar.Type.Liquid);
        Assert.Equal(1, world.Main.StoredLiquidCount);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void ExecutionAbortCancelsItsQueuedEntries()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1,
            });

        var execution = Execution.Create(world, demand);
        var id = execution.ExecutionId!.Value;

        var queued = TestData.Jar("圆");
        queued.ExecutionId = id;
        world.Main.AddJar(queued);

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(id, WorkbenchOperation.Fill(), queued);
        Assert.Single(queue.Entries);

        execution.Abort("测试中止。");

        Assert.Empty(queue.Entries);
        Assert.Equal(ExecutionState.Aborted, execution.State);
    }

    [Fact]
    public void TakingResultRemovesCachedResult()
    {
        var bench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        bench.AddJar(jar);
        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);

        var head = queue.TryExecuteHead();
        Assert.True(head.Executed);
        Assert.Equal(1, queue.PendingResultCount);

        Assert.True(queue.TryTakeResult(7, jar, out var result));
        Assert.Equal(0, queue.PendingResultCount);
        Assert.True(result!.Executed);
    }

    [Fact]
    public void CancelingExecutionDropsEntriesAndCachedResults()
    {
        var bench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        var waiting = TestData.Jar("方");
        jar.ExecutionId = 7;
        waiting.ExecutionId = 7;
        bench.AddJar(jar);
        bench.AddJar(waiting);
        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);
        queue.Enqueue(7, WorkbenchOperation.Fill(), waiting);

        var head = queue.TryExecuteHead();
        Assert.True(head.Executed);
        Assert.Equal(1, queue.PendingResultCount);
        Assert.Equal(1, queue.PendingResultCountForExecution(7));
        Assert.Single(queue.Entries);

        var cancelled = queue.CancelExecution(7);

        Assert.Single(cancelled);
        Assert.Empty(queue.Entries);
        Assert.Equal(0, queue.PendingResultCount);
    }
}

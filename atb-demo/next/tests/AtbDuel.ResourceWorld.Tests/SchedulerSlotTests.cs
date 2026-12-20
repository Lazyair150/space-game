using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>WB-07：Scheduler 只泵送当前已装配的工作台队列。</summary>
public sealed class SchedulerSlotTests
{
    private static World DetachedMain(int storedLiquidCount = 1)
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: storedLiquidCount), TestData.Secondary());
        world.Seal();
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        return world;
    }

    [Fact]
    public void TickOnEmptySlotDoesNotPumpOrThrow()
    {
        var world = DetachedMain();
        var scheduler = new WorldScheduler(world);

        var tick = scheduler.Tick();

        Assert.Equal(0, tick.Pumped);
        Assert.Equal(0, tick.Events);
    }

    [Fact]
    public void AttachedWorkbenchQueueIsPumpedByTick()
    {
        var world = DetachedMain(storedLiquidCount: 1);
        Assert.True(world.TryAttachWorkbench(world.Main, TestData.MainWorkbench(storedLiquidCount: 1)).Accepted);

        var jar = TestData.Jar("方");
        world.Main.AddJar(jar);
        jar.ExecutionId = 1;
        world.Main.Workbench!.OperationQueue.Enqueue(1, WorkbenchOperation.Fill(), jar);

        var scheduler = new WorldScheduler(world);
        var tick = scheduler.Tick();

        Assert.Equal(1, tick.Pumped);
        Assert.Equal(LiquidMark.Yang, jar.Type.Liquid);
        Assert.Equal(0, world.Main.Workbench!.OperationQueue.Count);
        Assert.Equal(1, world.Main.Workbench!.OperationQueue.PendingResultCount);
    }
}

using System;
using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorkbenchReservationAtomicityTests
{
    private static (World World, Jar First, Jar Second) CreateWorld(int storedLiquid)
    {
        var main = new Workbench(
            4,
            4,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            storedLiquid);
        var world = new World(main, TestData.Secondary());
        var first = TestData.Jar("长");
        var second = TestData.Jar("长");
        world.Main.AddJar(first);
        world.Main.AddJar(second);
        return (world, first, second);
    }

    [Fact]
    public void QueueConsumesEachExecutionsOwnReservationWithTotalInOneTransition()
    {
        var (world, first, second) = CreateWorld(storedLiquid: 2);
        first.ExecutionId = 7;
        second.ExecutionId = 8;

        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 8));

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), first);
        queue.Enqueue(8, WorkbenchOperation.Fill(), second);

        var firstResult = queue.TryExecuteHead();

        Assert.True(firstResult.Executed);
        Assert.Equal(1, world.Main.StoredLiquidCount);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Main.AvailableLiquidCount);
        Assert.Equal(LiquidMark.Yang, first.Type.Liquid);
        Assert.Equal(LiquidMark.Empty, second.Type.Liquid);
        Assert.Equal(1, firstResult.ReservedLiquidConsumed);

        var secondResult = queue.TryExecuteHead();

        Assert.True(secondResult.Executed);
        Assert.Equal(0, world.Main.StoredLiquidCount);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Main.AvailableLiquidCount);
        Assert.Equal(LiquidMark.Yang, second.Type.Liquid);
        Assert.Equal(1, secondResult.ReservedLiquidConsumed);
        Assert.Empty(queue.Entries);
    }

    [Fact]
    public void QueueCannotConsumeAnotherExecutionsReservedLiquidAndRejectionHasNoSideEffects()
    {
        var (world, first, second) = CreateWorld(storedLiquid: 1);
        first.ExecutionId = 7;
        second.ExecutionId = 8;

        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(8, WorkbenchOperation.Fill(), second);

        var result = queue.TryExecuteHead();

        Assert.False(result.Executed);
        Assert.Equal(1, world.Main.StoredLiquidCount);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Main.AvailableLiquidCount);
        Assert.Equal(LiquidMark.Empty, second.Type.Liquid);
        Assert.Single(queue.Entries);
        Assert.Equal(8, Assert.Single(queue.Entries).ExecutionId);
        Assert.Equal(0, result.ReservedLiquidConsumed);
    }
}

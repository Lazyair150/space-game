using System;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ZoneTransferTests
{
    private static World WorldWithMainCapacity(int jarCapacity) =>
        new(
            new Workbench(
                jarCapacity,
                7,
                new[] { TestData.Shape("圆") },
                Array.Empty<ShapeId>(),
                new[] { LiquidMark.Yang },
                LiquidMark.Yang,
                0),
            TestData.Secondary());

    [Fact]
    public void TransfersExactlyOneJarPerCall()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        Assert.True(world.Resource.TryTransferJarTo(world.Main, jar));

        Assert.Empty(world.Resource.Jars);
        Assert.Single(world.Main.Jars);
        Assert.Same(jar, world.Main.Jars[0]);
    }

    [Fact]
    public void RejectsWhenTargetJarCapacityIsFull()
    {
        var world = WorldWithMainCapacity(1);
        var first = TestData.Jar("圆");
        var second = TestData.Jar("圆");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        Assert.True(world.Resource.TryTransferJarTo(world.Main, first));
        Assert.False(world.Resource.TryTransferJarTo(world.Main, second));

        Assert.Single(world.Main.Jars);
        Assert.Single(world.Resource.Jars);
        Assert.Same(second, world.Resource.Jars[0]);
    }

    [Fact]
    public void TransfersOneLiquidUnitPerCall()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));

        Assert.True(world.Resource.TryTransferLiquidTo(world.Main, LiquidMark.Yang));

        Assert.Equal(1, world.Resource.StoredLiquidCount);
        Assert.Equal(3, world.Main.StoredLiquidCount);

        Assert.True(world.Resource.TryTransferLiquidTo(world.Main, LiquidMark.Yang));
        Assert.Equal(0, world.Resource.StoredLiquidCount);
        Assert.Equal(4, world.Main.StoredLiquidCount);
    }

    [Fact]
    public void OrderZoneAcceptsJarsButRejectsLiquid()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("圆");
        world.Secondary.AddJar(jar);

        Assert.False(world.Secondary.TryTransferLiquidTo(world.Order, LiquidMark.Yang));
        Assert.True(world.Secondary.TryTransferJarTo(world.Order, jar));
        Assert.Single(world.Order.Jars);
    }

    [Fact]
    public void RejectsJarOwnedByAnotherExecution()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        world.Resource.AddJar(jar);

        Assert.Throws<InvalidOperationException>(
            () => world.Resource.TryTransferJarTo(world.Main, jar, 8));
        Assert.Single(world.Resource.Jars);
    }

    [Fact]
    public void RejectsLiquidTypeThatTargetDoesNotAccept()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yin, 1));

        Assert.False(world.Resource.TryTransferLiquidTo(world.Main, LiquidMark.Yin));
        Assert.Equal(1, world.Resource.StoredLiquidCount);
    }

    [Fact]
    public void PartialReservedLiquidTransferKeepsUnmovedSourceLiquidReserved()
    {
        var source = new Zone("源区");
        var target = new Zone(
            "目标区",
            liquidCapacity: 1,
            acceptedLiquids: new[] { LiquidMark.Yang });

        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 7));

        Assert.True(source.TryTransferReservedLiquidTo(
            target, LiquidMark.Yang, executionId: 7, out var consumedReservation));
        Assert.True(consumedReservation);
        Assert.Equal(1, source.StoredLiquidCount);
        Assert.Equal(1, source.ReservedLiquidCount);
        Assert.Equal(1, target.StoredLiquidCount);
        Assert.Equal(1, target.ReservedLiquidCount);
        Assert.Equal(0, source.AvailableLiquidCount);
        Assert.Equal(0, target.AvailableLiquidCount);

        Assert.False(source.TryTransferReservedLiquidTo(
            target, LiquidMark.Yang, executionId: 7, out _));
        Assert.Equal(1, source.StoredLiquidCount);
        Assert.Equal(1, source.ReservedLiquidCount);
        Assert.Equal(1, target.StoredLiquidCount);
        Assert.Equal(1, target.ReservedLiquidCount);
    }

    [Fact]
    public void DeliveryBatchRejectsWithoutRemovingAnyJarWhenOwnershipIsMixed()
    {
        var order = new Zone("订单区");
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        first.ExecutionId = 7;
        second.ExecutionId = 8;
        order.AddJar(first);
        order.AddJar(second);

        Assert.False(order.TryDeliverJars(new[] { first, second }, executionId: 7));
        Assert.Equal(2, order.Jars.Count);
        Assert.Contains(first, order.Jars);
        Assert.Contains(second, order.Jars);
        Assert.Equal(7, first.ExecutionId);
        Assert.Equal(8, second.ExecutionId);

        second.ExecutionId = 7;
        Assert.True(order.TryDeliverJars(new[] { first, second }, executionId: 7));
        Assert.Empty(order.Jars);
        Assert.Null(first.ExecutionId);
        Assert.Null(second.ExecutionId);
    }

    [Fact]
    public void ReservedLiquidCannotBeTransferredByAnotherCaller()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));

        Assert.False(world.Resource.TryTransferLiquidTo(world.Main, LiquidMark.Yang));

        world.Resource.ReleaseAllLiquidReservations(7);
        Assert.True(world.Resource.TryTransferLiquidTo(world.Main, LiquidMark.Yang));
    }
}

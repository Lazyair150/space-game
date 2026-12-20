using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorldTopologyTests
{
    [Fact]
    public void RouteAIsResourceMainOrder()
    {
        var world = BuildWorld();

        Assert.Equal(3, world.RouteA.Count);
        Assert.Same(world.RouteA, world.RouteFor(OrderType.A));
        Assert.Same(world.Resource, world.RouteA[0]);
        Assert.Same(world.Main, world.RouteA[1]);
        Assert.Same(world.Order, world.RouteA[2]);
        Assert.DoesNotContain(world.Secondary, world.RouteA);
    }

    [Fact]
    public void RouteBIsResourceMainSecondaryOrder()
    {
        var world = BuildWorld();

        Assert.Equal(4, world.RouteB.Count);
        Assert.Same(world.RouteB, world.RouteFor(OrderType.B));
        Assert.Same(world.Resource, world.RouteB[0]);
        Assert.Same(world.Main, world.RouteB[1]);
        Assert.Same(world.Secondary, world.RouteB[2]);
        Assert.Same(world.Order, world.RouteB[3]);
    }

    [Fact]
    public void ZoneCapacitiesAreDeclaredByTheZoneItself()
    {
        var world = BuildWorld();

        Assert.Equal(5, world.Main.JarCapacity);
        Assert.Equal(6, world.Main.LiquidCapacity);
        Assert.Equal(4, world.Secondary.JarCapacity);
        Assert.Equal(3, world.Secondary.LiquidCapacity);
        Assert.Empty(world.Order.AcceptedLiquids);
    }

    [Fact]
    public void WorkbenchZonesDelegateJarSlots()
    {
        var world = BuildWorld();

        Assert.NotNull(world.Main.Workbench);
        Assert.NotNull(world.Secondary.Workbench);
        Assert.Null(world.Resource.Workbench);
        Assert.Null(world.Order.Workbench);

        var jar = TestData.Jar("圆");
        world.Main.AddJar(jar);

        Assert.Contains(jar, world.Main.Workbench!.Jars);
    }

    private static World BuildWorld() =>
        new(
            TestData.MainWorkbench(jarCapacity: 5, liquidCapacity: 6),
            TestData.Secondary(jarCapacity: 4, liquidCapacity: 3));
}

using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorldVersionTests
{
    [Fact]
    public void ZoneVersionOnlyInvalidatesRoutesThatUseIt()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var a0 = world.RouteVersion(OrderType.A);
        var b0 = world.RouteVersion(OrderType.B);

        world.Secondary.AddJar(TestData.Jar("长"));

        Assert.Equal(a0, world.RouteVersion(OrderType.A));
        Assert.NotEqual(b0, world.RouteVersion(OrderType.B));

        var a1 = world.RouteVersion(OrderType.A);
        var b1 = world.RouteVersion(OrderType.B);
        world.Main.AddJar(TestData.Jar("圆"));

        Assert.NotEqual(a1, world.RouteVersion(OrderType.A));
        Assert.NotEqual(b1, world.RouteVersion(OrderType.B));
    }

    [Fact]
    public void LockingAndReleasingJarsTouchesRouteVersion()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1,
            });

        var before = world.RouteVersion(OrderType.A);
        var execution = Execution.Create(world, demand);
        var locked = world.RouteVersion(OrderType.A);
        Assert.NotEqual(before, locked);

        execution.Abort("test");
        Assert.NotEqual(locked, world.RouteVersion(OrderType.A));
    }
}

using System;
using System.Linq;
using JarSystem.V3.Core.Domain;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class WorldMutationBoundaryTests
{
    private static World CreateWorld(int mainJarCapacity = 2) =>
        new(
            new Workbench(
                mainJarCapacity,
                4,
                new[] { TestData.Shape("圆") },
                Array.Empty<ShapeId>(),
                new[] { LiquidMark.Yang },
                LiquidMark.Yang,
                0),
            TestData.Secondary());

    [Fact]
    public void WorldRejectsJarWhenTargetCapacityIsFull()
    {
        var world = CreateWorld(mainJarCapacity: 1);
        Assert.True(world.TryAddJar(world.Main, TestData.Jar("圆")));
        Assert.False(world.TryAddJar(world.Main, TestData.Jar("圆")));
        Assert.Single(world.Main.Jars);
    }

    [Fact]
    public void WorldRejectsSameJarInAnotherZone()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");

        Assert.True(world.TryAddJar(world.Resource, jar));
        Assert.False(world.TryAddJar(world.Main, jar));
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Empty(world.Main.Jars);
    }

    [Fact]
    public void WorldRejectsJarAlreadyOwnedByExecution()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 17;

        Assert.False(world.TryAddJar(world.Resource, jar));
        Assert.Empty(world.Resource.Jars);
    }

    [Fact]
    public void WorldRejectsRemovingExecutionOwnedJarWithoutThrowing()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        Assert.True(world.TryAddJar(world.Resource, jar));
        jar.ExecutionId = 17;

        Assert.False(world.TryRemoveJar(world.Resource, jar));
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
    }

    [Fact]
    public void WorldRejectsForeignZone()
    {
        var world = CreateWorld();
        var other = CreateWorld();

        Assert.False(world.TryAddJar(other.Resource, TestData.Jar("圆")));
        Assert.False(world.TryAddLiquid(other.Resource, LiquidMark.Yang, 1));
    }

    [Fact]
    public void WorldEnforcesLiquidAcceptanceAndCapacity()
    {
        var world = CreateWorld();

        Assert.False(world.TryAddLiquid(world.Main, LiquidMark.Yin, 1));
        Assert.True(world.TryAddLiquid(world.Main, LiquidMark.Yang, 4));
        Assert.False(world.TryAddLiquid(world.Main, LiquidMark.Yang, 1));
        Assert.Equal(4, world.Main.StoredLiquidCount);
    }

    [Fact]
    public void WorldCannotRemoveReservedLiquid()
    {
        var world = CreateWorld();
        Assert.True(world.TryAddLiquid(world.Resource, LiquidMark.Yang, 2));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 17));

        Assert.False(world.TryRemoveLiquid(world.Resource, 1));
        Assert.Equal(2, world.Resource.StoredLiquidCount);
        Assert.Equal(2, world.Resource.ReservedLiquidCount);
    }

    [Fact]
    public void DirectMutationMethodsAreNotPublicApi()
    {
        Assert.Null(typeof(Zone).GetMethod("AddJar"));
        Assert.Null(typeof(Zone).GetMethod("TryAddLiquid"));
        Assert.Null(typeof(Zone).GetMethod("RemoveLiquid"));
        Assert.Null(typeof(Workbench).GetMethod("AddJar"));
        Assert.Null(typeof(Workbench).GetMethod("TryApply"));
        Assert.Null(typeof(WorkbenchOperationQueue).GetMethod("Enqueue"));
        Assert.Null(typeof(WorkbenchOperationQueue).GetMethod("TryExecuteHead"));
    }
}

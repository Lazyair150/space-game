using System;
using System.Collections.Generic;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class WorldAuthorityTests
{
    private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary());

    private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(type, counts);
    }

    [Fact]
    public void SealRejectsBootstrapButKeepsRuntimeCommandsAvailable()
    {
        var world = CreateWorld();
        Assert.True(world.BootstrapAddJar(world.Resource, TestData.Jar("圆")));
        Assert.True(world.Seal());
        Assert.True(world.IsSealed);

        var blocked = world.BootstrapAddJar(world.Resource, TestData.Jar("圆"));
        Assert.False(blocked);
        Assert.Equal(WorldCommandRejection.WorldSealed, blocked.Rejection);

        var runtimeJar = TestData.Jar("圆");
        var runtime = world.TryAddJar(world.Main, runtimeJar);
        Assert.True(runtime);
        Assert.Same(runtimeJar, Assert.Single(world.Main.Jars));
    }

    [Fact]
    public void SealedWorldStillSatisfiesInvariants()
    {
        var world = CreateWorld();
        Assert.True(world.BootstrapAddJar(world.Resource, TestData.Jar("圆")));
        Assert.True(world.Seal());

        Assert.Empty(WorldInvariants.Check(world));
    }

    [Fact]
    public void SealRejectsWorldWithAnExecutionLock()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        var result = world.Seal();

        Assert.False(result);
        Assert.Equal(WorldCommandRejection.InvariantViolation, result.Rejection);
        Assert.False(world.IsSealed);
        Assert.NotEqual(ExecutionState.Delivered, execution.State);
    }

    [Fact]
    public void ObserverCannotReenterWorldCommandAndOuterCommitCompletes()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        WorldCommandResult? reentrant = null;

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)),
            _ => reentrant ??= world.TryAddJar(world.Main, TestData.Jar("方")));

        Assert.NotNull(reentrant);
        Assert.Equal(WorldCommandRejection.ReentrantMutation, reentrant.Value.Rejection);
        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Empty(world.Main.Jars);
    }

    [Fact]
    public void ObserverCannotReenterExecutionStep()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        Execution? holder = null;
        Exception? caught = null;

        holder = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)),
            _ =>
            {
                if (holder is null)
                {
                    return;
                }

                try
                {
                    holder.Step();
                }
                catch (Exception exception)
                {
                    caught = exception;
                }
            });

        holder.Step();

        var error = Assert.IsType<InvalidOperationException>(caught);
        Assert.Contains("观察回调", error.Message, StringComparison.Ordinal);
        Assert.Equal(ExecutionState.Delivered, holder.Run());
    }

    [Fact]
    public void ExecutionCountersTrackLocalWorkOnly()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.Equal(ExecutionState.Delivered, execution.Run());

        Assert.True(execution.StepCount > 0);
        Assert.Equal(execution.Events.Count, execution.EventCount);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.Delivered);
    }
}

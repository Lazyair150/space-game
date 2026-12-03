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
    public void SealRejectsWorldWithAnOrphanLiquidReservation()
    {
        var world = CreateWorld();
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 99));

        var result = world.Seal();

        Assert.False(result);
        Assert.Equal(WorldCommandRejection.InvariantViolation, result.Rejection);
        Assert.Contains("预留", result.Message, StringComparison.Ordinal);
        Assert.False(world.IsSealed);
    }

    [Fact]
    public void RejectedLockDoesNotAdvanceExecutionId()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var versionBefore = world.Version;

        Assert.Throws<InvalidOperationException>(
            () => Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 2))));
        Assert.Equal(versionBefore, world.Version);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.Equal(1, execution.ExecutionId);
        Assert.Equal(ExecutionState.Delivered, execution.Run());
    }

    [Fact]
    public void PeekDoesNotAdvanceExecutionId()
    {
        var world = CreateWorld();

        Assert.Equal(1, world.PeekNextExecutionId());
        Assert.Equal(1, world.PeekNextExecutionId());
    }

    [Fact]
    public void FailedTransitionDoesNotCommitPeekedExecutionId()
    {
        var world = CreateWorld();

        Assert.Throws<InvalidOperationException>(() =>
            world.RunTransition(TransitionKind.ExecutionLock, executionId: null, scope =>
            {
                scope.AssignExecutionId(world.PeekNextExecutionId());
                scope.MarkChanged(world.Main);
                throw new InvalidOperationException("注入写入阶段故障。");
            }));

        Assert.Equal(1, world.PeekNextExecutionId());
        Assert.Empty(world.Main.Jars);
        Assert.Equal(0, world.ZoneVersion(world.Main));
    }

    [Fact]
    public void SuccessfulTransitionCommitsAssignedExecutionId()
    {
        var world = CreateWorld();

        var result = world.RunTransition(TransitionKind.ExecutionLock, executionId: null, scope =>
        {
            scope.AssignExecutionId(world.PeekNextExecutionId());
            return WorldCommandResult.Success();
        });

        Assert.True(result);
        Assert.Equal(2, world.PeekNextExecutionId());
    }

    [Fact]
    public void LockPublishesOneChangeForTheResourceZone()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var changes = 0;
        world.Resource.Changed += () => changes++;

        _ = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.Equal(1, changes);
    }

    [Fact]
    public void GatePublishesOneChangeForTheResourceZone()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.AddJar(TestData.Jar("方"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("方", LiquidMark.Empty, 2)));

        var changes = 0;
        world.Resource.Changed += () => changes++;

        Assert.True(execution.Step());
        Assert.Equal(1, changes);
        Assert.Equal(2, world.Main.Jars.Count);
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

    [Fact]
    public void CommittedTransitionScopeRejectsFurtherChanges()
    {
        var world = CreateWorld();
        var scope = new WorldTransitionScope(TransitionKind.Seal, executionId: null);
        scope.MarkChanged(world.Main);
        scope.Commit();

        var error = Assert.Throws<InvalidOperationException>(() => scope.MarkChanged(world.Secondary));
        Assert.Contains("提交后", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectedTransitionWithRegisteredChangeIsAProgramError()
    {
        var world = CreateWorld();

        var error = Assert.Throws<InvalidOperationException>(() =>
            world.RunTransition(TransitionKind.Seal, executionId: null, scope =>
            {
                scope.MarkChanged(world.Main);
                return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "拒绝");
            }));

        Assert.Contains("零副作用", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SealRejectsUnconsumedQueueResultEvenWhenQueueIsEmpty()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        world.Main.AddJar(jar);

        var queue = world.Main.Workbench!.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);
        var applied = queue.TryExecuteHead();
        Assert.True(applied.Executed);
        Assert.Empty(queue.Entries);
        Assert.True(queue.HasPendingResults);

        // 队列项已执行完，但结果还没被所属执行取走；此时封存仍应拒绝。
        jar.ExecutionId = null;

        var result = world.Seal();

        Assert.False(result);
        Assert.Equal(WorldCommandRejection.InvariantViolation, result.Rejection);
        Assert.Contains("结果缓存", result.Message, StringComparison.Ordinal);
    }
}

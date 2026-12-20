using System;
using System.Collections.Generic;
using System.Reflection;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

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

        var result = world.RunTransition(TransitionKind.ExecutionLock, executionId: null, scope =>
        {
            scope.AssignExecutionId(world.PeekNextExecutionId());
            scope.MarkChanged(world.Main);
            throw new InvalidOperationException("注入写入阶段故障。");
        });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        Assert.True(world.IsCommitFaulted);
        Assert.Single(world.CommitFaults);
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

        // 放闸跨两步：登记不触碰任何区，处理提交才发布一次资源区变更（ADR-0016 H3）。
        Assert.True(TestData.StepThroughGate(world, execution));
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

        // 登记不发布执行事件；放闸事件在取回结果时发布，观察者重入就发生在那里。
        TestData.StepThroughGate(world, holder);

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
        var scope = new WorldTransitionScope(
            TransitionKind.Seal,
            executionId: null,
            candidateCommitId: 1,
            ledger: new IntentLedger(world.IncarnationId, TransitionKind.Seal, "test"));
        scope.MarkChanged(world.Main);
        scope.Commit();

        var error = Assert.Throws<InvalidOperationException>(() => scope.MarkChanged(world.Secondary));
        Assert.Contains("提交后", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectedTransitionWithRegisteredChangeFaultsWorld()
    {
        var world = CreateWorld();

        var result = world.RunTransition(TransitionKind.Seal, executionId: null, scope =>
        {
            scope.MarkChanged(world.Main);
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "拒绝");
        });

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(CommitPhase.ResourceMutation, fault.Phase);
        Assert.Equal(1, fault.CommitId!.Value.Value);
        Assert.Null(world.LastCommit);

        var later = world.TryAddJar(world.Resource, TestData.Jar("圆"));
        Assert.False(later.Accepted);
        Assert.Equal(WorldCommandRejection.InvalidState, later.Rejection);
    }

    [Fact]
    public void TransitionBodyMutationExceptionConsumesCandidateCommitId()
    {
        var world = CreateWorld();

        var result = world.RunTransition(TransitionKind.Seal, executionId: null, scope =>
        {
            scope.MarkChanged(world.Main);
            throw new InvalidOperationException("injected body failure");
        });

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(CommitPhase.ResourceMutation, fault.Phase);
        Assert.Equal(1, fault.CommitId!.Value.Value);
        Assert.Null(world.LastCommit);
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

    [Fact]
    public void WorkbenchOperationPublishesOneChangeForTheWorkbenchZone()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        var source = TestData.Jar("长");
        world.Main.AddJar(source);
        var execution = Execution.Create(world, Demand(OrderType.A, ("长", LiquidMark.Yang, 1)));

        var changes = 0;
        world.Main.Changed += () => changes++;
        var target = new JarType(TestData.Shape("长"), LiquidMark.Yang);

        Assert.True(execution.Apply(source, WorkbenchOperation.Fill(), target));
        Assert.Equal(1, changes);
        Assert.Equal(target, source.Type);
    }

    [Fact]
    public void ObserverCannotReenterExecutionApply()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        var source = TestData.Jar("长");
        world.Main.AddJar(source);
        var execution = Execution.Create(world, Demand(OrderType.A, ("长", LiquidMark.Yang, 1)));
        var target = new JarType(TestData.Shape("长"), LiquidMark.Yang);
        var mainVersion = world.ZoneVersion(world.Main);
        bool? reenteredResult = null;

        var observer = new ActionCommitObserver((_, _) =>
        {
            reenteredResult = execution.Apply(source, WorkbenchOperation.Fill(), target);
        });
        world.RegisterCommitObserver(observer);

        var commit = world.RunTransition(TransitionKind.BootstrapJarAdd, executionId: null, scope =>
        {
            world.Resource.AddJar(TestData.Jar("圆"), scope);
            scope.MarkChanged(world.Resource);
            return WorldCommandResult.Success();
        });
        Assert.True(commit);
        world.UnregisterCommitObserver(observer);

        Assert.False(reenteredResult);
        Assert.Equal(new JarType(TestData.Shape("长"), LiquidMark.Empty), source.Type);
        Assert.Equal(mainVersion, world.ZoneVersion(world.Main));
        Assert.DoesNotContain(execution.Events, e => e.Kind == ExecutionEventKind.OperationApplied);
    }

    [Fact]
    public void ObserverCannotReenterExecutionRunQueuePump()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        var source = TestData.Jar("长");
        world.Main.AddJar(source);
        var execution = Execution.Create(world, Demand(OrderType.A, ("长", LiquidMark.Yang, 1)));

        while (execution.State is not (ExecutionState.WaitingBench or ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed))
        {
            TestData.StepThroughGate(world, execution);
        }

        Assert.Equal(ExecutionState.WaitingBench, execution.State);
        var queue = world.Main.Workbench!.OperationQueue;
        Assert.Single(queue.Entries);
        var mainVersion = world.ZoneVersion(world.Main);
        ExecutionState? reenteredState = null;

        var observer = new ActionCommitObserver((_, _) => reenteredState = execution.Run());
        world.RegisterCommitObserver(observer);

        var commit = world.RunTransition(TransitionKind.BootstrapJarAdd, executionId: null, scope =>
        {
            world.Resource.AddJar(TestData.Jar("圆"), scope);
            scope.MarkChanged(world.Resource);
            return WorldCommandResult.Success();
        });
        Assert.True(commit);
        world.UnregisterCommitObserver(observer);

        Assert.Equal(ExecutionState.WaitingBench, reenteredState);
        Assert.Single(queue.Entries);
        Assert.Equal(mainVersion, world.ZoneVersion(world.Main));
        Assert.Equal(new JarType(TestData.Shape("长"), LiquidMark.Empty), source.Type);

        Assert.Equal(ExecutionState.Delivered, execution.Run());
    }

    [Fact]
    public void CoreStateWriteSurfacesRemainInternal()
    {
        string[] zoneWrites =
        [
            "AddJar", "RemoveJar", "TryTransferJarTo", "TryTransferLiquidTo",
            "TryTransferReservedLiquidTo", "TryDeliverJars", "TryAddLiquid",
            "RemoveLiquid", "TryReserveLiquid", "ReleaseAllLiquidReservations",
            "TryApplyWorkbenchOperation", "NotifyChanged",
        ];
        foreach (var name in zoneWrites)
        {
            var method = typeof(Zone).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            Assert.True(method!.IsAssembly, $"Zone.{name} 必须是 internal。");
        }

        string[] workbenchWrites =
        [
            "AddJar", "RemoveJar", "RemoveJars", "TryApply", "TryAddLiquid", "RemoveLiquid",
        ];
        foreach (var name in workbenchWrites)
        {
            var method = typeof(Workbench).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            Assert.True(method!.IsAssembly, $"Workbench.{name} 必须是 internal。");
        }

        string[] queueWrites = ["Enqueue", "TryExecuteHead", "TryTakeResult", "CancelExecution"];
        foreach (var name in queueWrites)
        {
            var method = typeof(WorkbenchOperationQueue).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            Assert.True(method!.IsAssembly, $"WorkbenchOperationQueue.{name} 必须是 internal。");
        }

        var setter = typeof(Jar).GetProperty(nameof(Jar.ExecutionId))!.GetSetMethod(nonPublic: true);
        Assert.NotNull(setter);
        Assert.True(setter!.IsAssembly, "Jar.ExecutionId setter 必须是 internal。");

        Assert.Equal(
            typeof(WorldCommandResult),
            typeof(World).GetMethod(nameof(World.TryAddJar))!.ReturnType);
        Assert.Null(typeof(WorldMonitor).GetMethod("TryStart"));
    }

    [Fact]
    public void RemovedWriteSurfacesStayRemoved()
    {
        Assert.Null(typeof(Zone).GetMethod("TryAcceptJar", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(Zone).GetMethod("TryAcceptLiquid", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(Zone).GetMethod("ReleaseLiquid", BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.Null(typeof(WorkbenchOperationQueue).GetMethod("CancelAll", BindingFlags.Instance | BindingFlags.NonPublic));
    }

    private sealed class ActionCommitObserver(Action<CommitInfo, WorldResourceSnapshot?> action)
        : IWorldCommitObserver
    {
        public bool WantsSnapshot => false;

        public void OnCommitted(CommitInfo info, WorldResourceSnapshot? snapshot) => action(info, snapshot);
    }
}

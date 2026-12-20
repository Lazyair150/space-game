using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ExecutionLiquidTransferTests
{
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
    public void ReservedResourceLiquidFollowsGateAndIsConsumedByWorkbenchOperation()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var sourceJar = TestData.Jar("圆");
        world.Resource.AddJar(sourceJar);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;

        Assert.Equal(1, world.Resource.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(executionId, LiquidMark.Yang));

        Assert.Equal(ExecutionState.Delivered, execution.Run());

        var gate = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.GateOpened && item.Liquid is { Moved: > 0 });
        Assert.Equal(1, gate.Liquid!.Moved);
        Assert.Contains(gate.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Resource) &&
            change.Type == LiquidMark.Yang &&
            change.Consumed == 1 &&
            change.Remaining == 0);
        Assert.Contains(gate.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Main) &&
            change.Type == LiquidMark.Yang &&
            change.Reserved == 1 &&
            change.Remaining == 1);

        var operation = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var consumed = Assert.Single(operation.LiquidReservationChanges!);
        Assert.Same(world.Main, consumed.Zone);
        Assert.Equal(LiquidMark.Yang, consumed.Type);
        Assert.Equal(1, consumed.Consumed);
        Assert.Equal(0, consumed.Remaining);
        var consumedResult = operation.QueueResultConsumed!;
        Assert.Equal(executionId, consumedResult.ExecutionId);
        Assert.Equal(sourceJar.Id, consumedResult.JarId);
        var producedResult = operation.QueueResultProduced!;
        Assert.Equal(executionId, producedResult.ExecutionId);
        Assert.Equal(sourceJar.Id, producedResult.JarId);
        Assert.True(producedResult.Executed);
        Assert.Null(producedResult.FailureReason);
        Assert.Equal(sourceJar.Type, producedResult.After);

        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), sourceJar.Type);
        Assert.Equal(0, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.LiquidCount(LiquidMark.Yang));
        Assert.All(
            new[] { world.Resource, world.Main, world.Secondary, world.Order },
            zone => Assert.Equal(0, zone.ReservedLiquidCountFor(executionId)));
    }
    [Fact]
    public void PartialJarGateMovesWholeReservedLiquidBatchAndReleasesUnusedRemainderAtFailure()
    {
        var main = new Workbench(
            2,
            2,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var firstJar = TestData.Jar("圆");
        var secondJar = TestData.Jar("圆");
        world.Resource.AddJar(firstJar);
        world.Resource.AddJar(secondJar);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 2)));
        var executionId = execution.ExecutionId!.Value;
        Assert.Equal(2, world.Resource.ReservedLiquidCountFor(executionId, LiquidMark.Yang));

        var blocker = TestData.Jar("方");
        world.Main.AddJar(blocker);

        Assert.Equal(ExecutionState.Failed, execution.Run());

        var gate = Assert.Single(execution.Events, item =>
            item.Kind == ExecutionEventKind.GateOpened && item.Liquid is { Moved: > 0 });
        Assert.Equal(2, gate.JarTransfer!.Requested);
        Assert.Equal(1, gate.JarTransfer.Moved);
        Assert.Equal(1, gate.JarTransfer.Remaining);
        Assert.Equal(2, gate.Liquid!.Moved);
        Assert.Equal(0, gate.Liquid.Remaining);
        Assert.Contains(gate.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Resource) &&
            change.Consumed == 2 &&
            change.Remaining == 0);
        Assert.Contains(gate.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Main) &&
            change.Reserved == 2 &&
            change.Remaining == 2);

        var operation = Assert.Single(execution.Events, item =>
            item.Kind == ExecutionEventKind.OperationApplied);
        var operationReservation = Assert.Single(operation.LiquidReservationChanges!);
        Assert.Same(world.Main, operationReservation.Zone);
        Assert.Equal(1, operationReservation.Consumed);
        Assert.Equal(1, operationReservation.Remaining);

        // 第二道闸门按实际到达的载荷移动：主工作台区里只有一只已完成的 jar，
        // 它被送进订单区；缺口那只仍留在资源区（ADR-0016 D5：事件不因个体未移动而失败）。
        Assert.Contains(blocker, world.Main.Jars);
        Assert.Contains(firstJar, world.Order.Jars);
        Assert.Contains(secondJar, world.Resource.Jars);
        Assert.Equal(LiquidMark.Yang, firstJar.Type.Liquid);
        Assert.Equal(1, world.Main.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(executionId));
        Assert.Equal(0, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Resource.ReservedLiquidCountFor(executionId));
        Assert.Same(firstJar, Assert.Single(world.Order.Jars));
        var failedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Failed);
        Assert.Contains(failedEvent.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Main) &&
            change.Type == LiquidMark.Yang &&
            change.Released == 1 &&
            change.Remaining == 0);
        var lockedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Locked);
        Assert.Equal(10, lockedEvent.SchemaVersion);
        Assert.Equal(2, lockedEvent.JarLockChanges!.Count);
        Assert.All(lockedEvent.JarLockChanges, change =>
        {
            Assert.Null(change.PreviousExecutionId);
            Assert.Equal(executionId, change.ExecutionId);
        });

        // The terminal event records the actual post-Gate locations at which locks were released.
        Assert.Equal(2, failedEvent.JarLockChanges!.Count);
        Assert.Contains(failedEvent.JarLockChanges, change =>
            ReferenceEquals(change.Jar, firstJar) &&
            change.Zone == world.Order.Name &&
            change.PreviousExecutionId == executionId &&
            change.ExecutionId is null);
        Assert.Contains(failedEvent.JarLockChanges, change =>
            ReferenceEquals(change.Jar, secondJar) &&
            change.Zone == world.Resource.Name &&
            change.PreviousExecutionId == executionId &&
            change.ExecutionId is null);
    }


    [Fact]
    public void AbortRecordsIdentityOfEachCancelledWorkbenchQueueEntry()
    {
        var main = new Workbench(
            4,
            4,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var sourceJar = TestData.Jar("圆");
        world.Resource.AddJar(sourceJar);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;

        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.False(execution.Step());
        var queue = world.Main.Workbench!.OperationQueue;
        var queued = Assert.Single(queue.Entries);
        Assert.Same(sourceJar, queued.Jar);

        Assert.Equal(ExecutionState.Aborted, execution.Abort("取消尚未执行的工作台队列项。"));

        var aborted = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Aborted);
        var cancellation = Assert.Single(aborted.QueueCancellationChanges!);
        Assert.Equal(1, cancellation.CancelledEntries);
        Assert.Equal(0, cancellation.DiscardedResults);
        var cancelled = Assert.Single(cancellation.CancelledItems!);
        Assert.Equal(executionId, cancelled.ExecutionId);
        Assert.Equal(sourceJar.Id, cancelled.JarId);
        Assert.Equal(queued.Operation, cancelled.Operation);
        Assert.Empty(queue.Entries);
    }

    [Fact]
    public void AbortRecordsPendingWorkbenchResultEvenWhenNoQueueEntryRemains()
    {
        var main = new Workbench(
            4,
            4,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var sourceJar = TestData.Jar("圆");
        world.Resource.AddJar(sourceJar);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;

        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.WaitingBench, execution.State);

        var queue = world.Main.Workbench!.OperationQueue;
        Assert.Equal(1, queue.Count);
        WorkbenchHeadResult? applied = null;
        var production = world.RunTransition(
            TransitionKind.QueueExecute,
            executionId,
            scope =>
            {
                applied = queue.TryExecuteHead(scope);
                Assert.True(applied.Executed);
                return WorldCommandResult.Success();
            });
        Assert.True(production.Accepted);
        var appliedResult = applied ?? throw new InvalidOperationException("QueueExecute did not produce a result.");
        var producedCommitId = world.LastCommit!.Identity.CommitId.Value;
        Assert.Equal(1, queue.PendingResultCountForExecution(executionId));
        Assert.Equal(0, queue.Count);

        Assert.Equal(ExecutionState.Aborted, execution.Abort("取消尚未消费的工作台结果。"));

        var aborted = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Aborted);
        var cancellation = Assert.Single(aborted.QueueCancellationChanges!);
        Assert.Equal(world.Main.Name, cancellation.Zone);
        Assert.Equal(0, cancellation.CancelledEntries);
        Assert.Equal(1, cancellation.DiscardedResults);
        var discarded = Assert.Single(cancellation.DiscardedResultItems!);
        Assert.Equal(executionId, discarded.ExecutionId);
        Assert.Equal(sourceJar.Id, discarded.JarId);
        Assert.Equal(appliedResult.Entry!.Operation, discarded.Operation);
        Assert.True(discarded.Executed);
        Assert.Null(discarded.FailureReason);
        Assert.Equal(producedCommitId, discarded.ProducedCommitId);
        Assert.Equal(0, queue.PendingResultCountForExecution(executionId));
    }

}

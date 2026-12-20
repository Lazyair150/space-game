using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ExecutionTests
{
    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(type, counts);
    }


    private static void AssertQueueResultLifecycle(
        Execution execution,
        int expectedProduced,
        int expectedConsumed,
        int expectedDiscarded,
        int expectedPending)
    {
        var events = execution.Events;
        var produced = events
            .Where(item => item.QueueResultProduced is not null)
            .Select(item => item.QueueResultProduced!)
            .ToArray();
        var consumed = events
            .Where(item => item.QueueResultConsumed is not null)
            .Select(item => item.QueueResultConsumed!)
            .ToArray();
        var discarded = events
            .SelectMany(item => item.QueueCancellationChanges ?? [])
            .SelectMany(change => change.DiscardedResultItems ?? [])
            .ToArray();

        Assert.Equal(expectedConsumed, consumed.Length);
        Assert.Equal(expectedDiscarded, discarded.Length);
        // A result produced by an independently committed QueueExecute can first become
        // visible to this Execution through its terminal discard record (Abort). Count
        // that identity as observed production without fabricating QueueResultProduced.
        Assert.Equal(expectedProduced, expectedConsumed + expectedDiscarded + expectedPending);

        var producedIdentities = produced
            .Select(item => (item.ExecutionId, item.JarId, item.Operation));
        var discardedIdentities = discarded
            .Select(item => (item.ExecutionId, item.JarId, item.Operation));
        var identities = producedIdentities.Concat(discardedIdentities).ToArray();
        Assert.Equal(expectedProduced, identities.Distinct().Count());

        foreach (var identity in identities)
        {
            var consumedCount = consumed.Count(candidate =>
                candidate.ExecutionId == identity.ExecutionId &&
                candidate.JarId == identity.JarId &&
                candidate.Operation == identity.Operation);
            var discardedCount = discarded.Count(candidate =>
                candidate.ExecutionId == identity.ExecutionId &&
                candidate.JarId == identity.JarId &&
                candidate.Operation == identity.Operation);
            var dispositionCount = consumedCount + discardedCount;

            Assert.InRange(dispositionCount, 0, 1);
            Assert.Equal(expectedPending > 0 ? 0 : 1, dispositionCount);
        }
    }

    private sealed class ThrowingGateParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["GateOpened"];
        public bool ThrowOnGate { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (ThrowOnGate && facts.Any(fact => fact is GateOpenedFact))
                throw new InvalidOperationException("注入放闸提交参与者故障。");
        }
    }

    private sealed class ThrowingExecutionLockParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (facts.Any(fact => fact is ExecutionBoundFact))
                throw new InvalidOperationException("注入执行锁定提交参与者故障。");
        }
    }

    private sealed class ThrowingDeliveryParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } =
        [
            "ExecutionDelivered",
            "AttemptSucceeded",
            "OrderFulfilled",
        ];

        public bool ThrowOnDelivery { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (ThrowOnDelivery && facts.Any(fact => fact is ExecutionDeliveredFact))
                throw new InvalidOperationException("注入交付提交参与者故障。");
        }
    }

    private sealed class ThrowingWorkbenchApplyParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["WorkbenchOperationApplied"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (facts.Any(fact => fact is WorkbenchOperationAppliedFact))
                throw new InvalidOperationException("注入工作台 Apply 提交参与者故障。");
        }
    }

    private sealed class ThrowingQueueResultConsumeParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["QueueResultConsumed"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (facts.Any(fact => fact is QueueResultConsumedFact))
                throw new InvalidOperationException("注入工作台结果消费提交参与者故障。");
        }
    }

    [Fact]
    public void QueueExecuteCommitFaultRecordsProducedResultWithoutConsumption()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.RegisterCommitParticipant(new ThrowingWorkbenchApplyParticipant());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;

        Assert.Equal(ExecutionState.Faulted, execution.Run());
        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.QueueExecute, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Contains("QueueResultProduced", fault.FactKinds!);

        var terminal = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        var produced = terminal.QueueResultProduced!;
        Assert.Equal(executionId, produced.ExecutionId);
        Assert.Equal(source.Id, produced.JarId);
        Assert.True(produced.Executed);
        Assert.Equal(1, produced.ReservedLiquidConsumed);
        Assert.True(produced.CommitId.HasValue);
        Assert.Equal(fault.CommitId!.Value.Value, produced.CommitId.Value);
        Assert.Null(terminal.QueueResultConsumed);

        var queue = world.Main.Workbench!.OperationQueue;
        Assert.Equal(0, queue.Count);
        Assert.Equal(1, queue.PendingResultCountForExecution(executionId));
        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), source.Type);
    }

    [Fact]
    public void PendingResultLifecycleMatrixHasExactlyOneTerminalDispositionPerIdentity()
    {
        // Normal success / Delivered: one produced identity is consumed exactly once.
        var successWorld = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var successJar = TestData.Jar("圆");
        successWorld.Resource.AddJar(successJar);
        Assert.True(successWorld.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var success = Execution.Create(successWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.Equal(ExecutionState.Delivered, success.Run());
        var applied = Assert.Single(success.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var successProduced = Assert.IsType<QueueResultProduction>(applied.QueueResultProduced);
        var successConsumed = Assert.IsType<QueueResultConsumption>(applied.QueueResultConsumed);
        Assert.Equal(successProduced.ExecutionId, successConsumed.ExecutionId);
        Assert.Equal(successProduced.JarId, successConsumed.JarId);
        Assert.Equal(successProduced.Operation, successConsumed.Operation);
        Assert.True(successProduced.CommitId < successConsumed.CommitId);
        Assert.DoesNotContain(success.Events, item => item.QueueCancellationChanges is { Count: > 0 });
        Assert.Equal(0, successWorld.Main.Workbench!.OperationQueue.Count);
        Assert.Equal(0, successWorld.Main.Workbench.OperationQueue.PendingResultCount);
        AssertQueueResultLifecycle(success, expectedProduced: 1, expectedConsumed: 1, expectedDiscarded: 0, expectedPending: 0);

        // Normal rejection: the rejected result is still produced once, then consumed once;
        // it must not be represented as an applied workbench operation.
        var rejectWorld = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var rejectJar = TestData.Jar("圆");
        rejectWorld.Resource.AddJar(rejectJar);
        Assert.True(rejectWorld.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var rejected = Execution.Create(rejectWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(TestData.StepThroughGate(rejectWorld, rejected));
        Assert.False(rejected.Step());
        rejectJar.ExecutionId = null;
        var rejectQueue = rejectWorld.Main.Workbench!.OperationQueue;
        var rejectTransition = rejectWorld.RunTransition(
            TransitionKind.QueueExecute,
            rejected.ExecutionId,
            scope =>
            {
                var result = rejectQueue.TryExecuteHead(scope);
                Assert.False(result.Executed);
                return WorldCommandResult.Success();
            });
        Assert.True(rejectTransition.Accepted);
        Assert.True(rejected.Step());
        var skipped = Assert.Single(rejected.Events, item => item.Kind == ExecutionEventKind.ActionSkipped);
        var rejectedProduced = Assert.IsType<QueueResultProduction>(skipped.QueueResultProduced);
        var rejectedConsumed = Assert.IsType<QueueResultConsumption>(skipped.QueueResultConsumed);
        Assert.False(rejectedProduced.Executed);
        Assert.False(string.IsNullOrWhiteSpace(rejectedProduced.FailureReason));
        Assert.Equal(rejectedProduced.JarId, rejectedConsumed.JarId);
        Assert.Equal(rejectedProduced.Operation, rejectedConsumed.Operation);
        Assert.True(rejectedProduced.CommitId < rejectedConsumed.CommitId);
        Assert.DoesNotContain(rejected.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        Assert.Equal(0, rejectQueue.PendingResultCount);
        AssertQueueResultLifecycle(rejected, expectedProduced: 1, expectedConsumed: 1, expectedDiscarded: 0, expectedPending: 0);

        // Abort after QueueExecute but before result consumption: exactly one discard,
        // preserving the original production CommitId, and no fabricated consumption.
        var abortWorld = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var abortJar = TestData.Jar("圆");
        abortWorld.Resource.AddJar(abortJar);
        Assert.True(abortWorld.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var aborted = Execution.Create(abortWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(TestData.StepThroughGate(abortWorld, aborted));
        Assert.False(aborted.Step());
        var abortQueue = abortWorld.Main.Workbench!.OperationQueue;
        var produce = abortWorld.RunTransition(
            TransitionKind.QueueExecute,
            aborted.ExecutionId,
            scope =>
            {
                Assert.True(abortQueue.TryExecuteHead(scope).Executed);
                return WorldCommandResult.Success();
            });
        Assert.True(produce.Accepted);
        var abortProducedCommitId = abortWorld.LastCommit!.Identity.CommitId.Value;
        Assert.Equal(1, abortQueue.PendingResultCountForExecution(aborted.ExecutionId!.Value));
        Assert.Equal(ExecutionState.Aborted, aborted.Abort("lifecycle matrix abort"));
        var abortedEvent = Assert.Single(aborted.Events, item => item.Kind == ExecutionEventKind.Aborted);
        var abortChange = Assert.Single(abortedEvent.QueueCancellationChanges!);
        var discarded = Assert.Single(abortChange.DiscardedResultItems!);
        Assert.Equal(aborted.ExecutionId, discarded.ExecutionId);
        Assert.Equal(abortJar.Id, discarded.JarId);
        Assert.Equal(abortProducedCommitId, discarded.ProducedCommitId);
        Assert.Equal(0, abortQueue.PendingResultCountForExecution(aborted.ExecutionId.Value));
        Assert.Null(abortedEvent.QueueResultConsumed);
        AssertQueueResultLifecycle(aborted, expectedProduced: 1, expectedConsumed: 0, expectedDiscarded: 1, expectedPending: 0);

        // QueueExecute Apply fault: production happened, but the result remains pending;
        // the fault event must not invent a consume or discard.
        var executeFaultWorld = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        executeFaultWorld.RegisterCommitParticipant(new ThrowingWorkbenchApplyParticipant());
        var executeFaultJar = TestData.Jar("圆");
        executeFaultWorld.Resource.AddJar(executeFaultJar);
        Assert.True(executeFaultWorld.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var executeFaulted = Execution.Create(executeFaultWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.Equal(ExecutionState.Faulted, executeFaulted.Run());
        var executeFaultEvent = Assert.Single(executeFaulted.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.NotNull(executeFaultEvent.QueueResultProduced);
        Assert.Null(executeFaultEvent.QueueResultConsumed);
        Assert.Empty(executeFaultEvent.QueueCancellationChanges ?? []);
        Assert.Equal(1, executeFaultWorld.Main.Workbench!.OperationQueue.PendingResultCountForExecution(
            executeFaulted.ExecutionId!.Value));
        AssertQueueResultLifecycle(executeFaulted, expectedProduced: 1, expectedConsumed: 0, expectedDiscarded: 0, expectedPending: 1);

        // QueueResultConsume Apply fault: the result was already removed by Apply;
        // both production and actual consumption are reported exactly once.
        var consumeFaultWorld = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        consumeFaultWorld.RegisterCommitParticipant(new ThrowingQueueResultConsumeParticipant());
        var consumeFaultJar = TestData.Jar("圆");
        consumeFaultWorld.Resource.AddJar(consumeFaultJar);
        Assert.True(consumeFaultWorld.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var consumeFaulted = Execution.Create(consumeFaultWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.Equal(ExecutionState.Faulted, consumeFaulted.Run());
        var consumeFaultEvent = Assert.Single(consumeFaulted.Events, item => item.Kind == ExecutionEventKind.Faulted);
        var consumeFaultProduced = Assert.IsType<QueueResultProduction>(consumeFaultEvent.QueueResultProduced);
        var consumeFaultConsumed = Assert.IsType<QueueResultConsumption>(consumeFaultEvent.QueueResultConsumed);
        Assert.Equal(consumeFaultProduced.JarId, consumeFaultConsumed.JarId);
        Assert.Equal(consumeFaultProduced.Operation, consumeFaultConsumed.Operation);
        Assert.True(consumeFaultProduced.CommitId < consumeFaultConsumed.CommitId);
        Assert.Equal(0, consumeFaultWorld.Main.Workbench!.OperationQueue.PendingResultCountForExecution(
            consumeFaulted.ExecutionId!.Value));
        AssertQueueResultLifecycle(consumeFaulted, expectedProduced: 1, expectedConsumed: 1, expectedDiscarded: 0, expectedPending: 0);

        // Failed after a result was produced and consumed: the same identity must not
        // be consumed twice or reclassified as discarded during final delivery rejection.
        var failedAfterResultWorld = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var failedAfterResultJar = TestData.Jar("圆");
        failedAfterResultWorld.Resource.AddJar(failedAfterResultJar);
        Assert.True(failedAfterResultWorld.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var failedAfterResult = Execution.Create(
            failedAfterResultWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(TestData.StepThroughGate(failedAfterResultWorld, failedAfterResult));
        Assert.False(failedAfterResult.Step());
        var failedAfterResultQueue = failedAfterResultWorld.Main.Workbench!.OperationQueue;
        var queuedHead = Assert.IsType<WorkbenchQueueEntry>(failedAfterResultQueue.Head);
        var failedProduction = failedAfterResultWorld.RunTransition(
            TransitionKind.QueueExecute,
            failedAfterResult.ExecutionId,
            scope =>
            {
                Assert.True(failedAfterResultQueue.TryExecuteHead(scope).Executed);
                return WorldCommandResult.Success();
            });
        Assert.True(failedProduction.Accepted);
        queuedHead.Jar.Type = TestData.Jar("圆").Type;
        Assert.True(failedAfterResult.Step());
        var failedApplied = Assert.Single(
            failedAfterResult.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var failedProduced = Assert.IsType<QueueResultProduction>(failedApplied.QueueResultProduced);
        var failedConsumed = Assert.IsType<QueueResultConsumption>(failedApplied.QueueResultConsumed);
        Assert.Equal(failedProduced.JarId, failedConsumed.JarId);
        Assert.Equal(failedProduced.Operation, failedConsumed.Operation);
        Assert.True(failedProduced.CommitId < failedConsumed.CommitId);
        Assert.Equal(ExecutionState.Failed, failedAfterResult.Run());
        var failedAfterResultEvent = Assert.Single(
            failedAfterResult.Events, item => item.Kind == ExecutionEventKind.Failed);
        Assert.True(failedAfterResultEvent.CommitId.HasValue);
        Assert.DoesNotContain(failedAfterResult.Events, item =>
            item.QueueCancellationChanges?.Any(change => change.DiscardedResults > 0) == true);
        Assert.Equal(0, failedAfterResultQueue.Count);
        Assert.Equal(0, failedAfterResultQueue.PendingResultCount);
        AssertQueueResultLifecycle(failedAfterResult, expectedProduced: 1, expectedConsumed: 1, expectedDiscarded: 0, expectedPending: 0);

        // Failed before a workbench result exists: terminal cleanup must not fabricate
        // any Produced / Consumed / Discarded lifecycle item.
        var failedMain = new Workbench(
            1, 7, new[] { TestData.Shape("圆") }, Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang }, LiquidMark.Yang, 1);
        var failedWorld = new World(failedMain, TestData.Secondary());
        var failedJar = TestData.Jar("圆");
        failedWorld.Resource.AddJar(failedJar);
        var failedExecution = Execution.Create(failedWorld, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        failedWorld.Main.AddJar(TestData.Jar("方", LiquidMark.Yang));
        Assert.Equal(ExecutionState.Failed, failedExecution.Run());
        Assert.DoesNotContain(failedExecution.Events, item =>
            item.QueueResultProduced is not null || item.QueueResultConsumed is not null ||
            item.QueueCancellationChanges?.Any(change => change.DiscardedResults > 0) == true);
        Assert.Equal(0, failedWorld.Main.Workbench!.OperationQueue.Count);
        Assert.Equal(0, failedWorld.Main.Workbench.OperationQueue.PendingResultCount);
        AssertQueueResultLifecycle(failedExecution, expectedProduced: 0, expectedConsumed: 0, expectedDiscarded: 0, expectedPending: 0);
    }

    [Fact]
    public void RejectedQueueExecutionPublishesProducedResultWithoutAppliedFact()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;
        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.False(execution.Step());

        // Simulate the locked Jar becoming invalid before the workbench's queue-head recheck.
        source.ExecutionId = null;
        var queue = world.Main.Workbench!.OperationQueue;
        var transition = world.RunTransition(
            TransitionKind.QueueExecute,
            executionId,
            scope =>
            {
                var result = queue.TryExecuteHead(scope);
                Assert.False(result.Executed);
                return WorldCommandResult.Success();
            });
        Assert.True(transition.Accepted);

        var producedFact = Assert.IsType<QueueResultProducedFact>(
            Assert.Single(world.LastCommit!.Facts, fact => fact is QueueResultProducedFact));
        Assert.Equal(executionId, producedFact.ExecutionId);
        Assert.Equal(source.Id, producedFact.JarId);
        Assert.False(producedFact.Executed);
        Assert.False(string.IsNullOrWhiteSpace(producedFact.FailureReason));
        Assert.DoesNotContain(world.LastCommit.Facts, fact => fact is WorkbenchOperationAppliedFact);
        Assert.Equal(1, queue.PendingResultCountForExecution(executionId));

        Assert.True(execution.Step());
        var skipped = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.ActionSkipped);
        Assert.False(skipped.QueueResultProduced!.Executed);
        Assert.Equal(source.Id, skipped.QueueResultProduced.JarId);
        Assert.True(skipped.QueueResultProduced.CommitId.HasValue);
        Assert.True(skipped.QueueResultConsumed!.CommitId.HasValue);
        Assert.True(skipped.QueueResultProduced.CommitId.Value < skipped.QueueResultConsumed.CommitId.Value);
        Assert.Equal(source.Id, skipped.QueueResultConsumed.JarId);
        Assert.Equal(0, queue.PendingResultCountForExecution(executionId));
        Assert.Equal(ExecutionState.Aborted, execution.Abort("清理测试中失效的队列项。"));
    }

    [Fact]
    public void PendingResultRetainsProductionCommitIdAfterCommitHistoryEviction()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;
        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.False(execution.Step());

        var queue = world.Main.Workbench!.OperationQueue;
        var productionTransition = world.RunTransition(
            TransitionKind.QueueExecute,
            executionId,
            scope =>
            {
                var result = queue.TryExecuteHead(scope);
                Assert.True(result.Executed);
                return WorldCommandResult.Success();
            });
        Assert.True(productionTransition.Accepted);
        var productionCommitId = world.LastCommit!.Identity.CommitId.Value;
        Assert.Contains(world.LastCommit.Facts, fact => fact is QueueResultProducedFact);

        // 超过 World 的 256 条提交历史保留上限；PendingResult 自己必须继续携带产生提交身份。
        for (var index = 0; index < 300; index++)
        {
            Assert.True(world.TryAddLiquid(world.Resource, LiquidMark.Yin, 1).Accepted);
            Assert.True(world.TryRemoveLiquid(world.Resource, LiquidMark.Yin, 1).Accepted);
        }
        Assert.DoesNotContain(world.CommitEnvelopes, commit => commit.Identity.CommitId.Value == productionCommitId);
        Assert.Equal(1, queue.PendingResultCountForExecution(executionId));

        Assert.True(execution.Step());
        var applied = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        Assert.Equal(productionCommitId, applied.QueueResultProduced!.CommitId);
        Assert.True(applied.QueueResultConsumed!.CommitId.HasValue);
        Assert.True(productionCommitId < applied.QueueResultConsumed.CommitId.Value);
        Assert.Equal(0, queue.PendingResultCountForExecution(executionId));
    }

    [Fact]
    public void OperationWaitingProjectsEnqueuedQueueEntryAndWorldCommitId()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.False(execution.Step());

        var waiting = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.OperationWaiting);
        var enqueued = Assert.IsType<QueueEntryEnqueue>(waiting.QueueEntryEnqueued);
        var commit = Assert.IsType<CommitEnvelope>(world.LastCommit);
        var fact = Assert.IsType<QueueEnqueuedFact>(
            Assert.Single(commit.Facts, item => item is QueueEnqueuedFact));

        Assert.Equal(execution.ExecutionId, enqueued.ExecutionId);
        Assert.Equal(source.Id, enqueued.JarId);
        Assert.Equal(fact.Operation, enqueued.Operation);
        Assert.Equal(fact.Position, enqueued.Position);
        Assert.Equal(commit.Identity.CommitId.Value, waiting.CommitId);
        Assert.Equal(TransitionKind.QueueEnqueue, commit.Kind);
    }

    [Fact]
    public void InterleavedExecutionsUseWorldCommitIdInsteadOfLocalEventSequence()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());
        var firstJar = TestData.Jar("圆");
        var secondJar = TestData.Jar("圆");
        world.Resource.AddJar(firstJar);
        world.Resource.AddJar(secondJar);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));

        var first = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(TestData.StepThroughGate(world, first));
        var second = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(TestData.StepThroughGate(world, second));
        var worldVersionBeforeQueueOnlyCommits = world.Version;
        Assert.False(first.Step());
        Assert.False(second.Step());
        Assert.Equal(worldVersionBeforeQueueOnlyCommits, world.Version);

        var firstWaiting = Assert.Single(first.Events, item => item.Kind == ExecutionEventKind.OperationWaiting);
        var secondWaiting = Assert.Single(second.Events, item => item.Kind == ExecutionEventKind.OperationWaiting);
        Assert.Equal(firstWaiting.Sequence, secondWaiting.Sequence);
        Assert.NotNull(firstWaiting.CommitId);
        Assert.NotNull(secondWaiting.CommitId);
        Assert.NotEqual(firstWaiting.CommitId, secondWaiting.CommitId);
        Assert.True(firstWaiting.CommitId < secondWaiting.CommitId);

        var enqueueCommits = world.CommitEnvelopes
            .Where(commit => commit.Kind == TransitionKind.QueueEnqueue)
            .OrderBy(commit => commit.Identity.CommitId.Value)
            .ToArray();
        Assert.Equal(2, enqueueCommits.Length);
        Assert.Equal(firstWaiting.CommitId, enqueueCommits[0].Identity.CommitId.Value);
        Assert.Equal(secondWaiting.CommitId, enqueueCommits[1].Identity.CommitId.Value);

        var queue = world.Main.Workbench!.OperationQueue;
        foreach (var execution in new[] { first, second })
        {
            var execute = world.RunTransition(
                TransitionKind.QueueExecute,
                execution.ExecutionId,
                scope =>
                {
                    var result = queue.TryExecuteHead(scope);
                    Assert.True(result.Executed);
                    Assert.Equal(execution.ExecutionId, result.Entry!.ExecutionId);
                    return WorldCommandResult.Success();
                });
            Assert.True(execute.Accepted);
        }

        Assert.True(first.Step());
        Assert.True(second.Step());
        var firstApplied = Assert.Single(first.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var secondApplied = Assert.Single(second.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var firstProduced = Assert.IsType<QueueResultProduction>(firstApplied.QueueResultProduced);
        var secondProduced = Assert.IsType<QueueResultProduction>(secondApplied.QueueResultProduced);
        var firstConsumed = Assert.IsType<QueueResultConsumption>(firstApplied.QueueResultConsumed);
        var secondConsumed = Assert.IsType<QueueResultConsumption>(secondApplied.QueueResultConsumed);
        Assert.True(firstProduced.CommitId < firstConsumed.CommitId);
        Assert.True(secondProduced.CommitId < secondConsumed.CommitId);
        Assert.True(firstProduced.CommitId < secondProduced.CommitId);
        Assert.True(firstConsumed.CommitId < secondConsumed.CommitId);
        Assert.Equal(first.ExecutionId, firstProduced.ExecutionId);
        Assert.Equal(second.ExecutionId, secondProduced.ExecutionId);
        Assert.Equal(firstProduced.JarId, firstConsumed.JarId);
        Assert.Equal(secondProduced.JarId, secondConsumed.JarId);
        Assert.Equal(firstApplied.Sequence, secondApplied.Sequence);
    }

    [Fact]
    public void QueueResultConsumeCommitFaultRecordsResultProducedAndActuallyRemoved()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.RegisterCommitParticipant(new ThrowingQueueResultConsumeParticipant());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;

        Assert.Equal(ExecutionState.Faulted, execution.Run());
        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.QueueResultConsume, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Contains("QueueResultConsumed", fault.FactKinds!);

        var terminal = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        var produced = terminal.QueueResultProduced!;
        Assert.Equal(executionId, produced.ExecutionId);
        Assert.Equal(source.Id, produced.JarId);
        Assert.True(produced.Executed);
        Assert.Null(produced.FailureReason);
        Assert.Equal(1, produced.ReservedLiquidConsumed);
        Assert.True(produced.CommitId.HasValue);
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(executionId));

        var consumed = terminal.QueueResultConsumed!;
        Assert.Equal(executionId, consumed.ExecutionId);
        Assert.Equal(source.Id, consumed.JarId);
        Assert.Equal(WorkbenchOperation.Fill(), consumed.Operation);
        Assert.True(consumed.CommitId.HasValue);
        Assert.True(produced.CommitId.Value < consumed.CommitId.Value);
        Assert.Equal(fault.CommitId!.Value.Value, consumed.CommitId.Value);

        var queue = world.Main.Workbench!.OperationQueue;
        Assert.Equal(0, queue.Count);
        Assert.Equal(0, queue.PendingResultCountForExecution(executionId));
        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), source.Type);
    }

    [Fact]
    public void ExecutionLockCommitFaultRecordKeepsAllocatedExecutionIdAndResourceEvidence()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var participant = new ThrowingExecutionLockParticipant();
        world.RegisterCommitParticipant(participant);
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1))));

        Assert.Contains("提交", exception.Message);
        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.ExecutionLock, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.NotNull(source.ExecutionId);
        Assert.Equal(source.ExecutionId, fault.ExecutionId);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.Contains("资源区", fault.ChangedZones);
        Assert.Contains("主工作台区", fault.ChangedZones);
        Assert.Contains("ExecutionBound", fault.FactKinds!);
    }

    [Fact]
    public void GateCommitFaultPreservesExecutionIdentityAndExposesUnpublishedResourceMutation()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var participant = new ThrowingGateParticipant();
        world.RegisterCommitParticipant(participant);
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));
        var executionId = execution.ExecutionId;

        // 放闸现在分三步（ADR-0016 H3）：登记 → 世界处理 → 取回结果。
        // 登记只是排队，不移动任何个体，因此故障必须注入到"处理"这一次提交。
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Gate, execution.State);
        Assert.Same(source, Assert.Single(world.Resource.Jars));

        var versionBeforeGate = world.Version;
        participant.ThrowOnGate = true;
        Assert.NotNull(world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain));

        Assert.True(world.IsCommitFaulted);
        Assert.True(world.HasExecutionDependency(execution.ExecutionId!.Value),
            "CommitFaulted 执行保留依赖证据，故障 World 不再执行普通注销写入。");
        Assert.Equal(versionBeforeGate, world.Version);
        Assert.DoesNotContain(world.Resource.Jars, jar => ReferenceEquals(jar, source));
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, source));
        Assert.Equal(executionId, source.ExecutionId);

        // 世界已故障：取回提交必然被拒绝，执行仍必须读到已发生的移动并进入故障终态。
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Faulted, execution.State);

        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.GateOpened, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Equal(executionId, fault.ExecutionId);
        Assert.Contains("注入放闸提交参与者故障", fault.Message);
        Assert.Contains(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
    }

    [Fact]
    public void DeliveryCommitFaultMarksExecutionFaultedWithoutEmittingDelivered()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        var participant = new ThrowingDeliveryParticipant();
        world.RegisterCommitParticipant(participant);

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));
        participant.ThrowOnDelivery = true;

        Assert.Equal(ExecutionState.Faulted, execution.Run());
        Assert.True(world.IsCommitFaulted);
        var faulted = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.Equal(world.CommitFaults.Single().CommitId!.Value.Value, faulted.CommitId);
        Assert.Contains(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.Delivered);
    }

    [Fact]
    public void DeliveryCommitFaultRetainsReservationReleaseAlreadyApplied()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        var participant = new ThrowingDeliveryParticipant();
        world.RegisterCommitParticipant(participant);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;
        Assert.Equal(1, world.Main.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId));
        Assert.Equal(2, world.Main.ReservedLiquidCountFor(executionId, LiquidMark.Yang));

        participant.ThrowOnDelivery = true;
        Assert.Equal(ExecutionState.Faulted, execution.Run());

        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.ExecutionDeliver, fault.Kind);
        Assert.Equal(executionId, fault.ExecutionId);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Contains("ExecutionDelivered", fault.FactKinds!);
        Assert.Null(source.ExecutionId);
        Assert.Equal(1, execution.DeliveredJars);
        Assert.DoesNotContain(source, world.Resource.Jars);
        Assert.DoesNotContain(source, world.Main.Jars);
        Assert.DoesNotContain(source, world.Secondary.Jars);
        Assert.DoesNotContain(source, world.Order.Jars);
        Assert.Equal(1, world.Main.StoredLiquidCount);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.All(new[] { world.Resource, world.Main, world.Secondary, world.Order },
            zone => Assert.Equal(0, zone.ReservedLiquidCountFor(executionId)));
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.Delivered);
        var faulted = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.Contains(faulted.StepChecks!, check => check.Code == "DeliveryJarCount" && check.Passed);
        Assert.Contains(faulted.StepChecks!, check => check.Code == "DeliveryDemandMatches" && check.Passed);
        Assert.Contains(faulted.StepChecks!, check => check.Code == "OrderZoneAcceptsDelivery" && check.Passed);
        var released = Assert.Single(faulted.LiquidReservationChanges!);
        Assert.Same(world.Main, released.Zone);
        Assert.Equal(LiquidMark.Yang, released.Type);
        Assert.Equal(0, released.Reserved);
        Assert.Equal(0, released.Consumed);
        Assert.Equal(1, released.Released);
        Assert.Equal(0, released.Remaining);
    }

    [Fact]
    public void GateLiquidTransferCommitFaultPreservesMovedReservation()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        var firstSource = TestData.Jar("圆");
        var secondSource = TestData.Jar("圆");
        world.Resource.AddJar(firstSource);
        world.Resource.AddJar(secondSource);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));
        var participant = new ThrowingGateParticipant();
        world.RegisterCommitParticipant(participant);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 2)));
        var executionId = execution.ExecutionId!.Value;
        Assert.Equal(2, world.Resource.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(executionId, LiquidMark.Yang));

        // 登记只是排队；故障注入到"世界处理队首"这一次提交（ADR-0016 H3）。
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Gate, execution.State);
        var versionBeforeGate = world.Version;

        participant.ThrowOnGate = true;
        Assert.NotNull(world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain));

        Assert.True(world.IsCommitFaulted);
        Assert.Equal(versionBeforeGate, world.Version);
        Assert.Equal(executionId, Assert.Single(world.CommitFaults).ExecutionId);
        Assert.DoesNotContain(world.Resource.Jars, jar => ReferenceEquals(jar, firstSource));
        Assert.DoesNotContain(world.Resource.Jars, jar => ReferenceEquals(jar, secondSource));
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, firstSource));
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, secondSource));
        Assert.Equal(0, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(2, world.Main.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Resource.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.Equal(2, world.Main.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.Equal(0, world.Secondary.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.Equal(0, world.Order.ReservedLiquidCountFor(executionId, LiquidMark.Yang));

        // 世界已故障：执行仍必须读到已发生的移动，发布放闸事件后进入故障终态。
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Faulted, execution.State);

        var gateEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.GateOpened);
        Assert.Equal(2, gateEvent.Liquid!.Moved);
        Assert.Equal(2, gateEvent.JarTransfer!.Moved);
        Assert.Equal(2, gateEvent.LiquidReservationChanges!.Count);
        Assert.Contains(gateEvent.LiquidReservationChanges, change =>
            ReferenceEquals(change.Zone, world.Resource) &&
            change.Type == LiquidMark.Yang &&
            change.Reserved == 0 &&
            change.Consumed == 2 &&
            change.Released == 0 &&
            change.Remaining == 0);
        Assert.Contains(gateEvent.LiquidReservationChanges, change =>
            ReferenceEquals(change.Zone, world.Main) &&
            change.Type == LiquidMark.Yang &&
            change.Reserved == 2 &&
            change.Consumed == 0 &&
            change.Released == 0 &&
            change.Remaining == 2);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.GateOpened, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Equal(executionId, fault.ExecutionId);
        Assert.Equal(fault.CommitId!.Value.Value, gateEvent.CommitId);
        var faultedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.Equal(fault.CommitId!.Value.Value, faultedEvent.CommitId);
        Assert.Contains("GateOpened", fault.FactKinds!);
    }

    [Fact]
    public void UserExampleDelivers()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var produced = TestData.Jar("方");
        var passed = TestData.Jar("三角");
        world.Main.AddJar(produced);
        world.Secondary.AddJar(passed);

        var execution = Execution.Create(
            world,
            Demand(OrderType.B, ("长", LiquidMark.Empty, 1), ("三角", LiquidMark.Empty, 1)));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(2, execution.LockedJars.Count);
        Assert.All(execution.LockedJars, jar => Assert.NotNull(jar.ExecutionId));

        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Equal(2, execution.DeliveredJars);
        Assert.Empty(world.Order.Jars);
        Assert.Equal(new JarType(TestData.Shape("长"), LiquidMark.Empty), produced.Type);
        Assert.Equal(new JarType(TestData.Shape("三角"), LiquidMark.Empty), passed.Type);
        Assert.Null(produced.ExecutionId);
        Assert.Null(passed.ExecutionId);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.GateOpened);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.OperationApplied);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.Delivered);
        Assert.False(world.HasExecutionDependency(execution.ExecutionId!.Value),
            "Delivered 执行应注销 World Execution Dependency。");
    }

    [Fact]
    public void OccupiedJarCanOnlyBeRemovedByItsExecution()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.NotNull(source.ExecutionId);
        Assert.Throws<InvalidOperationException>(() => world.Resource.RemoveJar(source));

        execution.Abort("测试占用释放。");
        Assert.Null(source.ExecutionId);
        Assert.True(world.Resource.RemoveJar(source));
    }

    [Fact]
    public void FailedExecutionReleasesJarLocksAndLiquidReservations()
    {
        var main = new Workbench(
            1,
            7,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        var blocker = TestData.Jar("方", LiquidMark.Yang);
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        world.Main.AddJar(blocker);
        Assert.Equal(ExecutionState.Failed, execution.Run());
        Assert.Null(source.ExecutionId);
        Assert.Single(world.Resource.Jars);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Resource.ReservedLiquidCount);
        Assert.Equal(0, world.Secondary.ReservedLiquidCount);
        Assert.Equal(0, world.Order.ReservedLiquidCount);
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, blocker));
        var failedEvent = Assert.Single(execution.Events, e => e.Kind == ExecutionEventKind.Failed);
        Assert.True(failedEvent.CommitId.HasValue);
        Assert.Equal(TransitionKind.ExecutionAbort, world.CommitEnvelopes[^1].Kind);
        Assert.Equal(world.CommitEnvelopes[^1].Identity.CommitId.Value, failedEvent.CommitId.Value);
        Assert.Contains(failedEvent.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Main) &&
            change.Type == LiquidMark.Yang &&
            change.Released == 1 &&
            change.Remaining == 0);
        Assert.DoesNotContain(execution.Events, e => e.Kind == ExecutionEventKind.Aborted);
        Assert.Equal(0, world.Main.Workbench!.OperationQueue.Count);
        Assert.Equal(0, world.Main.Workbench.OperationQueue.PendingResultCount);
        Assert.Equal(0, world.Secondary.Workbench!.OperationQueue.Count);
        Assert.Equal(0, world.Secondary.Workbench.OperationQueue.PendingResultCount);
        Assert.False(world.HasExecutionDependency(execution.ExecutionId!.Value),
            "Failed 执行应注销 World Execution Dependency。");
    }

    [Fact]
    public void PartialGateTransferIsRecordedAndOnlyFinalDeliveryRejectsTheOrder()
    {
        var main = TestData.MainWorkbench(jarCapacity: 3);
        var world = new World(main, TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.AddJar(TestData.Jar("方"));
        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 2));
        var execution = Execution.Create(world, demand);

        // 执行开始后，外部占用目的区两个槽位；本次放闸只能接收一只 Jar。
        world.Main.AddJar(TestData.Jar("圆"));
        world.Main.AddJar(TestData.Jar("圆"));

        Assert.Equal(ExecutionState.Failed, execution.Run());
        var partial = Assert.Single(execution.Events, item =>
            item.Kind == ExecutionEventKind.GateOpened && item.StepStatus == "Partial");
        Assert.Equal(2, partial.JarTransfer!.Requested);
        Assert.Equal(1, partial.JarTransfer.Moved);
        Assert.Equal(1, partial.JarTransfer.Remaining);
        Assert.DoesNotContain(execution.Events.TakeWhile(item => item != partial),
            item => item.Kind == ExecutionEventKind.Failed);
        var finalVerdict = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Failed);
        Assert.StartsWith("最终验收未通过", finalVerdict.Description, StringComparison.Ordinal);
        Assert.Contains(finalVerdict.StepChecks!, check => check.Code == "DeliveryJarCount" && !check.Passed);
        Assert.Single(world.Resource.Jars);
        Assert.Single(world.Main.Jars.Concat(world.Order.Jars),
            jar => jar.Type == TestData.Jar("方").Type);
    }

    [Fact]
    public void CrossExecutionCanReuseReturnedJar()
    {
        var main = new Workbench(
            1,
            7,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var blocker = TestData.Jar("方", LiquidMark.Yang);
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);

        var first = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));
        world.Main.AddJar(blocker);
        Assert.Equal(ExecutionState.Failed, first.Run());

        world.Main.RemoveJar(blocker);
        var second = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));
        Assert.Equal(ExecutionState.Locked, second.State);
        Assert.Equal(ExecutionState.Delivered, second.Run());
        Assert.Equal(1, second.DeliveredJars);
        Assert.Null(source.ExecutionId);
    }

    [Fact]
    public void EachJarOperatedOnce()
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

        Assert.True(execution.Apply(source, WorkbenchOperation.Fill(), target));
        Assert.False(execution.Apply(source, WorkbenchOperation.Fill(), target));
        Assert.Equal(ExecutionState.Ready, execution.State);
        Assert.Contains(
            execution.Events,
            e => e.Kind == ExecutionEventKind.ActionSkipped && e.Description.Contains("已被操作"));
    }

    [Fact]
    public void ThrowingObserverCannotInterruptLockOperationOrDelivery()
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
        var jar = TestData.Jar("长");
        world.Main.AddJar(jar);

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("长", LiquidMark.Yang, 1)),
            _ => throw new InvalidOperationException("observer failure"));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.Equal(ExecutionState.Delivered, execution.Run());

        Assert.Null(jar.ExecutionId);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Equal(execution.Events.Count, execution.ObserverErrors.Count);
        Assert.All(execution.ObserverErrors, error => Assert.Equal("observer failure", error.Message));
        Assert.Throws<System.NotSupportedException>(
            () => ((System.Collections.Generic.IList<ExecutionEvent>)execution.Events).Clear());
        Assert.Throws<System.NotSupportedException>(
            () => ((System.Collections.Generic.IList<Exception>)execution.ObserverErrors).Clear());
        Assert.Throws<System.NotSupportedException>(
            () => ((System.Collections.Generic.IList<Jar>)execution.LockedJars).Clear());
        var deliveredEvent = execution.Events.Single(e => e.Kind == ExecutionEventKind.Delivered);
        Assert.Throws<System.NotSupportedException>(
            () => ((System.Collections.Generic.IList<Jar>)deliveredEvent.Jars!).Clear());
    }

    [Fact]
    public void ThrowingObserverCannotInterruptSkippedActionRecording()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("方");
        world.Resource.AddJar(jar);

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("方", LiquidMark.Empty, 1)),
            _ => throw new InvalidOperationException("observer failure"));

        Assert.False(execution.Apply(
            jar,
            WorkbenchOperation.Fill(),
            new JarType(TestData.Shape("方"), LiquidMark.Yang)));

        Assert.Equal(ExecutionState.Ready, execution.State);
        Assert.Equal(execution.ExecutionId, jar.ExecutionId);
        Assert.Equal(execution.Events.Count, execution.ObserverErrors.Count);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.ActionSkipped);
        Assert.DoesNotContain(execution.Events, e => e.Kind == ExecutionEventKind.Failed);
    }

    [Fact]
    public void DeliveryDoesNotPartiallyDeliverWhenOneJarLosesOwnership()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var first = TestData.Jar("方");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        var execution = Execution.Create(world, Demand(OrderType.A, ("方", LiquidMark.Empty, 2)));
        for (var attempt = 0; attempt < 8 && world.Order.Jars.Count < 2; attempt++)
        {
            Assert.True(TestData.StepThroughGate(world, execution));
        }

        Assert.Equal(2, world.Order.Jars.Count);
        var stolen = world.Order.Jars[0];
        stolen.ExecutionId = 999;

        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Failed, execution.State);
        Assert.Equal(0, execution.DeliveredJars);
        Assert.Equal(2, world.Order.Jars.Count);
        Assert.Contains(stolen, world.Order.Jars);
        Assert.Equal(999, stolen.ExecutionId);
        Assert.All(world.Order.Jars.Where(jar => !ReferenceEquals(jar, stolen)),
            jar => Assert.Null(jar.ExecutionId));
    }

    [Fact]
    public void AbortReleasesMultipleLiquidTypesFromOneOrdinaryZone()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yin, 2));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 3));

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));
        var executionId = execution.ExecutionId!.Value;
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yin, 1, executionId));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 2, executionId));
        Assert.Equal(3, world.Resource.ReservedLiquidCount);

        Assert.Equal(ExecutionState.Aborted, execution.Abort("验证多液性预留统一释放。"));

        Assert.Equal(0, world.Resource.ReservedLiquidCount);
        Assert.Equal(2, world.Resource.AvailableLiquidCountFor(LiquidMark.Yin));
        Assert.Equal(3, world.Resource.AvailableLiquidCountFor(LiquidMark.Yang));
        var abortedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Aborted);
        Assert.True(abortedEvent.CommitId.HasValue);
        Assert.Equal(world.CommitEnvelopes[^1].Identity.CommitId.Value, abortedEvent.CommitId.Value);
        var changes = abortedEvent.LiquidReservationChanges!;
        Assert.Equal(2, changes.Count);
        Assert.Contains(changes, change =>
            ReferenceEquals(change.Zone, world.Resource) &&
            change.Type == LiquidMark.Yin && change.Released == 1 && change.Remaining == 0);
        Assert.Contains(changes, change =>
            ReferenceEquals(change.Zone, world.Resource) &&
            change.Type == LiquidMark.Yang && change.Released == 2 && change.Remaining == 0);
    }

    [Fact]
    public void AbortReleasesReservationsEvenWhenLockedJarIsMissingFromEveryZone()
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
        var jar = TestData.Jar("长");
        world.Main.AddJar(jar);
        Assert.True(world.Seal().Accepted);

        var execution = Execution.Create(world, Demand(OrderType.A, ("长", LiquidMark.Yang, 1)));
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.True(world.Main.RemoveJar(jar, execution.ExecutionId));

        Assert.Equal(ExecutionState.Aborted, execution.Abort("测试：锁定 Jar 已从世界移除。"));
        Assert.False(world.HasExecutionDependency(execution.ExecutionId!.Value),
            "Aborted 执行应注销 World Execution Dependency。");
        Assert.Null(jar.ExecutionId);
        Assert.Empty(execution.LockedJars);
        Assert.Equal(0, world.Resource.ReservedLiquidCount);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted, "终态执行应注销对工作台槽位的依赖。");
        Assert.Equal(0, world.Secondary.ReservedLiquidCount);
        Assert.Equal(0, world.Order.ReservedLiquidCount);

        var aborted = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Aborted);
        var released = Assert.Single(aborted.LiquidReservationChanges!);
        Assert.Same(world.Main, released.Zone);
        Assert.Equal(LiquidMark.Yang, released.Type);
        Assert.Equal(1, released.Released);
        Assert.Equal(0, released.Remaining);

        var eventCount = execution.Events.Count;
        Assert.Equal(ExecutionState.Aborted, execution.Abort("重复终止不得再次清理。"));
        Assert.Equal(eventCount, execution.Events.Count);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
    }

    [Fact]
    public void ARouteDeliversPassJar()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("方");
        world.Resource.AddJar(jar);

        var execution = Execution.Create(world, Demand(OrderType.A, ("方", LiquidMark.Empty, 1)));

        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Equal(1, execution.DeliveredJars);
        Assert.Empty(world.Resource.Jars);
        Assert.Empty(world.Order.Jars);
        Assert.Equal(new JarType(TestData.Shape("方"), LiquidMark.Empty), jar.Type);
    }

    [Fact]
    public void HelperIsDrainedAndStaysInMain()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var source = TestData.Jar("长");
        var helper = TestData.Jar("方", LiquidMark.Yang);
        world.Main.AddJar(source);
        world.Main.AddJar(helper);

        var execution = Execution.Create(world, Demand(OrderType.A, ("长", LiquidMark.Yang, 1)));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Equal(1, execution.DeliveredJars);
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, helper));
        Assert.DoesNotContain(world.Main.Jars, jar => ReferenceEquals(jar, source));
        Assert.Equal(LiquidMark.Empty, helper.Type.Liquid);
        Assert.Null(helper.ExecutionId);
        Assert.Equal(
            2,
            execution.Events.Count(e => e.Kind == ExecutionEventKind.OperationApplied));
    }

    [Fact]
    public void DrainedHelperDoesNotPassMainToSecondaryGate()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var source = TestData.Jar("长");
        var helper = TestData.Jar("方", LiquidMark.Yang);
        world.Main.AddJar(source);
        world.Main.AddJar(helper);

        var execution = Execution.Create(world, Demand(OrderType.B, ("长", LiquidMark.Yang, 1)));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Equal(1, execution.DeliveredJars);
        Assert.Contains(world.Main.Jars, jar => ReferenceEquals(jar, helper));
        Assert.Null(helper.ExecutionId);
        Assert.DoesNotContain(world.Main.Jars, jar => ReferenceEquals(jar, source));
    }

    [Fact]
    public void MultiLiquidResourceZoneCanStartAndDeliverSelectedLiquid()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yin, 3));

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Equal(1, execution.DeliveredJars);
    }

    [Fact]
    public void SharedStoredLiquidDeliversBothTargets()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("圆"), TestData.Shape("方") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            1);
        var world = new World(main, TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.TryAddLiquid(LiquidMark.Yang, 1);

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1), ("方", LiquidMark.Yang, 1)));

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Equal(ExecutionState.Delivered, execution.Run());
        Assert.Equal(2, execution.DeliveredJars);

        var locked = execution.Events.First(e => e.Kind == ExecutionEventKind.Locked);
        Assert.Equal(2, locked.Jars!.Count);

        var operated = execution.Events.First(e => e.Kind == ExecutionEventKind.OperationApplied);
        var change = Assert.Single(operated.JarChanges!);
        Assert.Equal(LiquidMark.Empty, change.Before.Liquid);
        Assert.Equal(LiquidMark.Yang, change.After.Liquid);

        var gateWithLiquid = execution.Events.First(e => e.LiquidCount > 0);
        Assert.NotEmpty(gateWithLiquid.JarMoves!);
        Assert.NotNull(gateWithLiquid.Liquid);
        Assert.Equal(1, gateWithLiquid.Liquid!.Moved);

        var delivered = execution.Events.First(e => e.Kind == ExecutionEventKind.Delivered);
        Assert.Equal(2, delivered.Jars!.Count);
    }
}

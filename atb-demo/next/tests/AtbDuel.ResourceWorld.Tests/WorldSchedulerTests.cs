using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorldSchedulerTests
{
    private sealed class ToggleExecutionBoundFaultParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"];
        public bool ThrowOnApply { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (ThrowOnApply && facts.Any(fact => fact is ExecutionBoundFact))
                throw new InvalidOperationException("注入外部提交故障，模拟等待期间 World 已故障。");
        }
    }

    private sealed class ToggleQueueCancelledFaultParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["QueueCancelled"];
        public bool ThrowOnApply { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (ThrowOnApply && facts.Any(fact => fact is QueueCancelledFact))
                throw new InvalidOperationException("注入执行取消提交故障。");
        }
    }

    private sealed class ToggleQueueResultConsumedFaultParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["QueueResultConsumed"];
        public bool ThrowOnApply { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (ThrowOnApply && facts.Any(fact => fact is QueueResultConsumedFact))
                throw new InvalidOperationException("注入工作台结果消费提交故障。");
        }
    }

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

    private static World TwoWaysWorld()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方", LiquidMark.Yang));
        return world;
    }

    private static OrderDemand LongDemand() =>
        Demand(OrderType.B, ("长", LiquidMark.Empty, 1));

    private static OrderDemand CircleDemand() =>
        Demand(OrderType.A, ("圆", LiquidMark.Empty, 1));

    /// <summary>
    /// 两个执行实例都从资源区取一只满罐、在主台改形，且不需要工作台存量液。
    /// 两只源 jar 一开始就在资源区；B 的计划可能把另一只无关 jar 也列进闸门载荷，
    /// 执行器只锁需求/操作源，无关 jar 必须保持自由。
    /// </summary>
    private static (World World, WorldScheduler Scheduler, Execution Long, Execution Circle) StartBoth()
    {
        var world = TwoWaysWorld();
        var triangle = TestData.Jar("三角", LiquidMark.Yang);
        var unrelated = TestData.Jar("圆", LiquidMark.Yin);
        world.Resource.AddJar(triangle);
        world.Resource.AddJar(unrelated);
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(LongDemand(), out var longExecution));
        Assert.Null(unrelated.ExecutionId);
        Assert.True(scheduler.TryStart(CircleDemand(), out var circleExecution));

        return (world, scheduler, longExecution!, circleExecution!);
    }

    [Fact]
    public void WaitingExecutionBecomesFaultedWhenWorldWasFaultedByAnotherCommit()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var participant = new ToggleExecutionBoundFaultParticipant();
        world.RegisterCommitParticipant(participant);
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)),
            out var execution));
        for (var attempt = 0; attempt < 8 && execution!.State != ExecutionState.WaitingBench; attempt++)
            TestData.StepThroughGate(world, execution);
        Assert.Equal(ExecutionState.WaitingBench, execution!.State);

        var executionId = execution.ExecutionId!.Value;
        participant.ThrowOnApply = true;
        var injected = world.RunTransition(
            TransitionKind.ExecutionAbort,
            executionId,
            scope =>
            {
                scope.MarkChanged(world.Main);
                scope.AddFact(new ExecutionBoundFact(executionId, execution.LockedJars.Count));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, injected.Rejection);
        Assert.True(world.IsCommitFaulted);

        scheduler.Tick();

        Assert.Equal(ExecutionState.Faulted, execution.State);
        Assert.Contains(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
    }

    [Fact]
    public void QueueResultConsumeCommitFaultMarksExecutionFaultedAndPreservesFaultedWorldEvidence()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var participant = new ToggleQueueResultConsumedFaultParticipant();
        world.RegisterCommitParticipant(participant);
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)),
            out var execution));
        for (var attempt = 0; attempt < 8 && execution!.State != ExecutionState.WaitingBench; attempt++)
            TestData.StepThroughGate(world, execution);

        Assert.Equal(ExecutionState.WaitingBench, execution!.State);
        var executionId = execution.ExecutionId!.Value;
        var pumped = world.RunTransition(
            TransitionKind.QueueExecute,
            executionId,
            scope =>
            {
                world.ExecuteWorkbenchQueueHead(world.Main, scope);
                return WorldCommandResult.Success();
            });
        Assert.True(pumped.Accepted);
        Assert.True(world.Main.Workbench!.OperationQueue.HasPendingResultForExecution(executionId));

        participant.ThrowOnApply = true;
        Assert.False(execution.Step());

        Assert.Equal(ExecutionState.Faulted, execution.State);
        Assert.True(world.IsCommitFaulted);
        Assert.False(world.Main.Workbench.OperationQueue.HasPendingResultForExecution(executionId));
        Assert.Equal(executionId, execution.LockedJars.Single().ExecutionId);
        Assert.True(world.Main.Workbench.OperationQueue.Count == 0);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.QueueResultConsume, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Equal(executionId, fault.ExecutionId);
        Assert.Contains("注入工作台结果消费提交故障", fault.Message);
        var faultedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        var jarChange = Assert.Single(faultedEvent.JarChanges!);
        Assert.Same(jar, jarChange.Jar);
        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Empty), jarChange.Before);
        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), jarChange.After);
        var liquidChange = Assert.Single(faultedEvent.LiquidReservationChanges!);
        Assert.Equal(LiquidMark.Yang, liquidChange.Type);
        Assert.Equal(1, liquidChange.Consumed);
        Assert.Equal(0, liquidChange.Released);

    }

    [Fact]
    public void AbortCommitFaultRetainsAppliedCleanupButMarksExecutionFaulted()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var participant = new ToggleQueueCancelledFaultParticipant();
        world.RegisterCommitParticipant(participant);
        world.Resource.AddJar(TestData.Jar("圆"));
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)),
            out var execution));
        for (var attempt = 0; attempt < 8 && execution!.State != ExecutionState.WaitingBench; attempt++)
            TestData.StepThroughGate(world, execution);

        Assert.Equal(ExecutionState.WaitingBench, execution!.State);
        var executionId = execution.ExecutionId!.Value;
        Assert.NotEmpty(world.Main.Workbench!.OperationQueue.Entries);
        Assert.True(world.Main.ReservedLiquidCount > 0);
        var lockedJar = Assert.Single(execution.LockedJars);

        participant.ThrowOnApply = true;
        Assert.Equal(ExecutionState.Faulted, execution.Abort("注入取消提交故障。"));

        Assert.True(world.IsCommitFaulted);
        Assert.Empty(world.Main.Workbench.OperationQueue.Entries);
        Assert.Equal(0, world.Main.Workbench.OperationQueue.PendingResultCount);
        Assert.Null(lockedJar.ExecutionId);
        Assert.Empty(execution.LockedJars);
        Assert.Equal(0, new[] { world.Resource, world.Main, world.Secondary, world.Order }
            .Sum(zone => zone.ReservedLiquidCount));
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.ExecutionAbort, fault.Kind);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Equal(executionId, fault.ExecutionId);
        Assert.Contains("注入执行取消提交故障", fault.Message);
        var faultedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.Aborted);
        var released = Assert.Single(faultedEvent.LiquidReservationChanges!);
        Assert.Same(world.Main, released.Zone);
        Assert.Equal(LiquidMark.Yang, released.Type);
        Assert.Equal(1, released.Released);
        Assert.Equal(0, released.Remaining);
    }

    [Fact]
    public void TwoOrdersShareMainWorkbenchWithoutBlocking()
    {
        var (world, scheduler, longExecution, circleExecution) = StartBoth();

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, longExecution.State);
        Assert.Equal(ExecutionState.Delivered, circleExecution.State);
        Assert.Contains(scheduler.Trace, step => step.After == ExecutionState.WaitingBench);
        Assert.Empty(world.Main.Workbench!.OperationQueue.Entries);
        Assert.Empty(world.Secondary.Workbench!.OperationQueue.Entries);
    }


    [Fact]
    public void InterleavedExecutionsKeepSameZoneLiquidReservationsIsolated()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        var scheduler = new WorldScheduler(world);

        var circleDemand = Demand(OrderType.A, ("圆", LiquidMark.Yang, 1));
        var squareDemand = Demand(OrderType.A, ("方", LiquidMark.Yang, 1));

        Assert.True(scheduler.TryStart(circleDemand, out var circle));
        Assert.True(scheduler.TryStart(squareDemand, out var square));
        var circleId = circle!.ExecutionId!.Value;
        var squareId = square!.ExecutionId!.Value;

        Assert.Equal(1, world.Main.ReservedLiquidCountFor(circleId, LiquidMark.Yang));
        Assert.Equal(1, world.Main.ReservedLiquidCountFor(squareId, LiquidMark.Yang));
        Assert.Equal(2, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Main.AvailableLiquidCountFor(LiquidMark.Yang));

        // 先推进队列中先入队的执行，确认其消费不会动到后一个执行的预留。
        for (var attempt = 0; attempt < 12 &&
             !circle.Events.Any(item => item.Kind == ExecutionEventKind.OperationApplied); attempt++)
        {
            scheduler.Tick();
        }

        var circleOperation = Assert.Single(circle.Events,
            item => item.Kind == ExecutionEventKind.OperationApplied);
        var circleReservation = Assert.Single(circleOperation.LiquidReservationChanges!);
        Assert.Same(world.Main, circleReservation.Zone);
        Assert.Equal(1, circleReservation.Consumed);
        Assert.Equal(0, circleReservation.Remaining);
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(circleId, LiquidMark.Yang));

        // 即使第一个执行已消费工作台液体，第二个执行仍拥有自己的独立预留。
        Assert.Equal(1, world.Main.ReservedLiquidCountFor(squareId, LiquidMark.Yang));
        Assert.Equal(0, world.Main.AvailableLiquidCountFor(LiquidMark.Yang));
        Assert.Equal(1, world.Main.LiquidCount(LiquidMark.Yang));

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, circle.State);
        Assert.Equal(ExecutionState.Delivered, square.State);
        var squareOperation = Assert.Single(square.Events,
            item => item.Kind == ExecutionEventKind.OperationApplied);
        var squareReservation = Assert.Single(squareOperation.LiquidReservationChanges!);
        Assert.Same(world.Main, squareReservation.Zone);
        Assert.Equal(1, squareReservation.Consumed);
        Assert.Equal(0, squareReservation.Remaining);
        Assert.Equal(0, world.Main.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Main.AvailableLiquidCountFor(LiquidMark.Yang));
    }

    [Fact]
    public void TwoOrdersDoNotShareReservedStoredLiquid()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        var scheduler = new WorldScheduler(world);
        var circle = Demand(OrderType.A, ("圆", LiquidMark.Yang, 1));
        var square = Demand(OrderType.A, ("方", LiquidMark.Yang, 1));

        Assert.True(scheduler.TryStart(circle, out var first));
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.False(scheduler.TryStart(square, out _));

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, first!.State);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
    }

    [Fact]
    public void ReservedLaterGateLiquidCannotBeTakenByAnotherOrder()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.AddJar(TestData.Jar("方"));
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(LongDemand(), out var longExecution));
        Assert.Equal(1, world.Main.ReservedLiquidCount);
        Assert.False(scheduler.TryStart(Demand(OrderType.A, ("方", LiquidMark.Yang, 1)), out _));

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, longExecution!.State);
    }

    [Fact]
    public void LaterGateLiquidReservationIsReleasedAfterDelivery()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方"));
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(LongDemand(), out var longExecution));
        Assert.Equal(1, world.Main.ReservedLiquidCount);

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, longExecution!.State);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Equal(0, world.Secondary.ReservedLiquidCount);
    }

    [Fact]
    public void FailedExecutionCancelsItsQueuedOperationAndOtherKeepsGoing()
    {
        var (world, scheduler, longExecution, circleExecution) = StartBoth();

        for (var i = 0; i < 20 && circleExecution.State != ExecutionState.WaitingBench; i++)
        {
            scheduler.Tick();
        }

        Assert.Equal(ExecutionState.WaitingBench, circleExecution.State);
        var source = circleExecution.LockedJars.First();

        // 外部世界把这只 jar 释放掉；队列队首复核时会发现“不属该执行”，
        // 所属执行实例自己进入失败路线并取消自己的队列项。
        source.ExecutionId = null;

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Failed, circleExecution.State);
        Assert.Equal(ExecutionState.Delivered, longExecution.State);
        Assert.DoesNotContain(
            world.Main.Workbench!.OperationQueue.Entries,
            entry => entry.ExecutionId == circleExecution.ExecutionId);
    }

    [Fact]
    public void SameStartOrderProducesSameTrace()
    {
        static List<(int ExecutionId, ExecutionState Before, ExecutionState After, bool Advanced)> RunOnce()
        {
            var (_, scheduler, _, _) = StartBoth();
            scheduler.RunUntilIdle();

            return scheduler.Trace
                .Select(step => (step.ExecutionId, step.Before, step.After, step.Advanced))
                .ToList();
        }

        Assert.Equal(RunOnce(), RunOnce());
    }


    [Fact]
    public void BlockedDetectsWaitingExecutionWhoseQueueEntryWasLost()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        var jar = TestData.Jar("方");
        world.Main.AddJar(jar);
        var scheduler = new WorldScheduler(world);
        var demand = Demand(OrderType.A, ("方", LiquidMark.Yang, 1));

        Assert.True(scheduler.TryStart(demand, out var execution));
        for (var attempt = 0; attempt < 10 && execution!.State != ExecutionState.WaitingBench; attempt++)
            TestData.StepThroughGate(world, execution);
        Assert.Equal(ExecutionState.WaitingBench, execution!.State);

        var pendingZone = execution.PendingWorkbenchZone!;
        var queue = pendingZone.Workbench!.OperationQueue;
        queue.CancelExecution(execution.ExecutionId!.Value);

        var tick = scheduler.Tick();

        Assert.True(tick.Blocked);
        Assert.Contains(tick.BlockReasons, reason => reason.Contains("没有它的待处理项或结果"));
    }

    [Fact]
    public void TickCountsExecutionsThatEnterWorkbenchWaitThisRound()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(Demand(OrderType.A, ("方", LiquidMark.Yang, 1)), out var execution));

        SchedulerTick? waitingTick = null;
        for (var attempt = 0; attempt < 10 && execution!.State != ExecutionState.WaitingBench; attempt++)
            waitingTick = scheduler.Tick();

        Assert.Equal(ExecutionState.WaitingBench, execution!.State);
        Assert.NotNull(waitingTick);
        Assert.Equal(1, waitingTick!.Waiting);
    }

    [Fact]
    public void SchedulerStartsTheRulePathSelectedByMonitor()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var order = LongDemand();
        world.Secondary.AddJar(TestData.Jar("长"));
        var monitor = new AtbDuel.ResourceWorld.Core.Solving.Monitor(world, new[] { order });
        monitor.RunTick();
        var selectedPath = monitor.Readout(order).SelectedPath;

        Assert.NotNull(selectedPath);
        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(order, selectedPath!, out var execution));

        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, execution!.State);
    }

    [Fact]
    public void InfeasibleOrderIsNotStarted()
    {
        var scheduler = new WorldScheduler(new World(TestData.MainWorkbench(), TestData.Secondary()));

        Assert.False(scheduler.TryStart(
            Demand(OrderType.B, ("长", LiquidMark.Yin, 1)),
            out var execution));
        Assert.Null(execution);
        Assert.Equal(0, scheduler.ActiveCount);
    }

    private sealed class ToggleWorkbenchOperationFaultParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["WorkbenchOperationApplied"];
        public bool ThrowOnApply { get; set; }
        public IReadOnlyList<ICommitFact> AppliedFacts { get; private set; } = Array.Empty<ICommitFact>();

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            AppliedFacts = facts.Where(fact => fact.Kind == "WorkbenchOperationApplied").ToArray();
            if (ThrowOnApply && AppliedFacts.Count > 0)
                throw new InvalidOperationException("注入工作台操作已应用后的提交故障。");
        }
    }

    private static (World World, WorldScheduler Scheduler, ToggleWorkbenchOperationFaultParticipant Participant, Jar Jar, Execution Execution)
        StartCircleOperation()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var participant = new ToggleWorkbenchOperationFaultParticipant();
        world.RegisterCommitParticipant(participant);
        var jar = TestData.Jar("方");
        world.Resource.AddJar(jar);
        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(CircleDemand(), out var execution));
        Assert.NotNull(execution);
        // 放闸跨两步：登记 → 世界处理 → 取回结果（ADR-0016 H3）。
        Assert.True(TestData.StepThroughGate(world, execution!)); // Gate：把锁定 Jar 送入主工作台区。
        Assert.Same(jar, Assert.Single(world.Main.Jars));
        Assert.Equal(ExecutionState.Ready, execution.State);
        return (world, scheduler, participant, jar, execution);
    }


    [Fact]
    public void WorkbenchOperationFactRecordsActualAppliedIdentityAndTypes()
    {
        var (world, _, participant, jar, execution) = StartCircleOperation();
        var before = jar.Type;
        var target = new JarType(TestData.Shape("圆"), LiquidMark.Empty);

        Assert.True(execution.Apply(
            jar,
            WorkbenchOperation.Reshape(TestData.Shape("圆")),
            target));

        var fact = Assert.IsType<WorkbenchOperationAppliedFact>(Assert.Single(participant.AppliedFacts));
        Assert.Equal(execution.ExecutionId, fact.ExecutionId);
        Assert.Equal(world.Main.Workbench!.Id, fact.WorkbenchId);
        Assert.Equal(jar.Id, fact.JarId);
        Assert.Equal(WorkbenchOperation.Reshape(TestData.Shape("圆")), fact.Operation);
        Assert.Equal(before, fact.Before);
        Assert.Equal(target, fact.After);
        Assert.Equal(1, fact.ReservedLiquidConsumed);
    }

    [Fact]
    public void RejectedWorkbenchOperationDoesNotPublishAppliedFactOrMutateResources()
    {
        var (world, _, participant, jar, execution) = StartCircleOperation();
        var before = jar.Type;
        var liquidBefore = world.Main.Workbench!.StoredLiquidCount;
        var versionBefore = world.Version;

        Assert.False(execution.Apply(
            jar,
            WorkbenchOperation.Drain(),
            new JarType(before.TypeId, LiquidMark.Empty)));

        Assert.Empty(participant.AppliedFacts);
        Assert.Equal(before, jar.Type);
        Assert.Equal(liquidBefore, world.Main.Workbench.StoredLiquidCount);
        Assert.Equal(versionBefore, world.Version);
        Assert.False(world.IsCommitFaulted);
    }

    [Fact]
    public void ManualWorkbenchApplyCommitFaultRetainsAppliedOperationAndFaultEvidence()
    {
        var (world, _, participant, jar, execution) = StartCircleOperation();
        var target = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        participant.ThrowOnApply = true;

        var applied = execution.Apply(
            jar,
            WorkbenchOperation.Reshape(TestData.Shape("圆")),
            target);

        Assert.False(applied);
        Assert.Equal(ExecutionState.Faulted, execution.State);
        Assert.True(world.IsCommitFaulted);
        Assert.Equal(target, jar.Type);
        Assert.Equal(1, world.Main.Workbench!.StoredLiquidCount);
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(execution.ExecutionId!.Value));
        var faultedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var jarChange = Assert.Single(faultedEvent.JarChanges!);
        Assert.Same(jar, jarChange.Jar);
        Assert.Equal(new JarType(TestData.Shape("方"), LiquidMark.Empty), jarChange.Before);
        Assert.Equal(target, jarChange.After);

        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.WorkbenchOperation, fault.Kind);
        Assert.Equal(execution.ExecutionId, fault.ExecutionId);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Contains("WorkbenchOperationApplied", fault.FactKinds!);
    }

    [Fact]
    public void QueueExecuteCommitFaultRetainsAppliedOperationAndPendingResult()
    {
        var (world, scheduler, participant, jar, execution) = StartCircleOperation();
        Assert.False(execution.Step()); // 入队，等待工作台队首执行。
        Assert.Equal(ExecutionState.WaitingBench, execution.State);
        Assert.Single(world.Main.Workbench!.OperationQueue.Entries);
        participant.ThrowOnApply = true;

        scheduler.Tick();

        var target = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        Assert.Equal(ExecutionState.Faulted, execution.State);
        Assert.True(world.IsCommitFaulted);
        Assert.Equal(target, jar.Type);
        Assert.Equal(1, world.Main.Workbench.StoredLiquidCount);
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(execution.ExecutionId!.Value));
        Assert.Empty(world.Main.Workbench.OperationQueue.Entries);
        Assert.Equal(1, world.Main.Workbench.OperationQueue.PendingResultCount);
        var faultedEvent = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Faulted);
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var jarChange = Assert.Single(faultedEvent.JarChanges!);
        Assert.Same(jar, jarChange.Jar);
        Assert.Equal(new JarType(TestData.Shape("方"), LiquidMark.Empty), jarChange.Before);
        Assert.Equal(target, jarChange.After);

        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.QueueExecute, fault.Kind);
        Assert.Equal(execution.ExecutionId, fault.ExecutionId);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.Contains("WorkbenchOperationApplied", fault.FactKinds!);
    }

}

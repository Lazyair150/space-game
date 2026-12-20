using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// C 阶段 Phase 1 提交契约：提交身份、提交信封、事实集合、故障门与 Gate 截断语义。
/// </summary>
public sealed class CommitContractTests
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
    public void EnvelopeIdentifiesCommittedTransition()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var demand = Demand(OrderType.A, ("圆", LiquidMark.Empty, 1));

        var execution = Execution.Create(world, demand);

        var envelope = Assert.IsType<CommitEnvelope>(world.LastCommit);
        Assert.Equal(TransitionKind.ExecutionLock, envelope.Kind);
        Assert.Equal(execution.ExecutionId, envelope.ExecutionId);
        Assert.Equal(world.IncarnationId, envelope.Identity.IncarnationId);
        Assert.Equal(1, envelope.Identity.CommitId.Value);
        Assert.Equal("execution:lock", envelope.Identity.LogicalActionId);
        Assert.Contains(envelope.Facts, fact => fact is ExecutionBoundFact bound && bound.ExecutionId == execution.ExecutionId);
        var changed = Assert.Single(envelope.ChangedZones);
        Assert.Equal(world.ZoneVersion(world.Resource), changed.ZoneVersion);
    }

    [Fact]
    public void RejectedTransitionDoesNotProduceCommitIdentity()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        var duplicate = world.TryAddJar(world.Main, jar);

        Assert.False(duplicate);
        Assert.Null(world.LastCommit);
        Assert.Empty(world.CommitEnvelopes);

        // 单区命令走 Execute，不产生提交信封；成功提交由转移产生。
        var sealedWorld = world.Seal();

        Assert.True(sealedWorld);
        Assert.Equal(1, world.LastCommit!.Identity.CommitId.Value);
    }

    [Fact]
    public void ObserverSeesCommitIdentityAndFacts()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var observer = new ProbeObserver(wantsSnapshot: false);
        world.RegisterCommitObserver(observer);

        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.NotNull(observer.Commit);
        Assert.NotNull(observer.Commit!.Identity);
        Assert.Equal(observer.Commit.Identity!.Value.IncarnationId, world.IncarnationId);
        Assert.NotNull(observer.Commit.Context);
        Assert.Equal(CommitPhase.Notify, observer.Commit.Context!.Phase);
        Assert.Equal(observer.Commit.Identity!.Value.CommitId, observer.Commit.Context.CommitId);
        Assert.Contains(observer.Commit.Facts!, fact => fact is ExecutionBoundFact bound && bound.ExecutionId == execution.ExecutionId);
        Assert.Null(observer.Snapshot);
    }

    [Fact]
    public void FaultedTransitionRejectsLaterOrdinaryCommands()
    {
        var world = CreateWorld();

        var faulted = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                throw new InvalidOperationException("boom");
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, faulted.Rejection);
        Assert.True(world.IsCommitFaulted);
        Assert.Single(world.CommitFaults);

        var later = world.TryAddJar(world.Main, TestData.Jar("方"));
        Assert.Equal(WorldCommandRejection.InvalidState, later.Rejection);

        var scheduler = new WorldScheduler(world);
        Assert.False(scheduler.TryStart(Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)), out _));
    }

    [Fact]
    public void FaultRecordIdentifiesFailedPhase()
    {
        var world = CreateWorld();

        var result = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                throw new InvalidOperationException("boom");
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(CommitPhase.ResourceMutation, fault.Phase);
        Assert.Equal(TransitionKind.JarAdd, fault.FaultSite.Kind);
        Assert.Equal(CommitPhase.ResourceMutation, fault.FaultSite.Phase);
        Assert.Equal("JarAdd.ResourceMutation", fault.FaultSite.Site);
        Assert.Equal("boom", fault.Message);
        Assert.Contains("资源区", fault.ChangedZones);
    }

    [Fact]
    public void DeliverPublishesThreeFactsInOneCommit()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.Equal(ExecutionState.Delivered, execution.Run());

        var envelope = Assert.IsType<CommitEnvelope>(world.LastCommit);
        Assert.Equal(TransitionKind.ExecutionDeliver, envelope.Kind);
        Assert.Equal(execution.ExecutionId, envelope.ExecutionId);
        Assert.Contains(envelope.Facts, fact => fact is ExecutionDeliveredFact delivered && delivered.ExecutionId == execution.ExecutionId);
        Assert.Contains(envelope.Facts, fact => fact is AttemptSucceededFact succeeded && succeeded.ExecutionId == execution.ExecutionId);
        Assert.Contains(envelope.Facts, fact => fact is OrderFulfilledFact fulfilled && fulfilled.ExecutionId == execution.ExecutionId);
        Assert.Equal(3, envelope.Facts.Count);
    }

    [Theory]
    [InlineData(2, 1, 1)]
    [InlineData(3, 2, 1)]
    public void GateCapacityTruncatesToFreeSlots(int capacity, int blockers, int expectedMoved)
    {
        var world = new World(TestData.MainWorkbench(jarCapacity: capacity), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 2)));
        for (var index = 0; index < blockers; index++)
        {
            world.Main.AddJar(TestData.Jar("方"));
        }

        Assert.Equal(ExecutionState.Failed, execution.Run());

        // 第一道闸门只移动放得下的那几只；随后第二道闸门按**实际到达**的载荷把它们送进订单区，
        // 缺口不会让事件失败（ADR-0016 D5），订单最终在交付验收处被裁决。
        Assert.Equal(blockers, world.Main.Jars.Count);
        Assert.Equal(2 - expectedMoved, world.Resource.Jars.Count);
        Assert.Equal(expectedMoved, world.Order.Jars.Count);
        var gate = Assert.Single(execution.Events,
            e => e.Kind == ExecutionEventKind.GateOpened && e.FromZone == "资源区");
        Assert.Contains("部分放闸", gate.Description);
        Assert.Contains("停止原因：TargetJarCapacityReached", gate.Description);
        Assert.Equal(expectedMoved, gate.JarCount);
        Assert.Contains(execution.Events, e =>
            e.Kind == ExecutionEventKind.Failed && e.Description.StartsWith("最终验收未通过", StringComparison.Ordinal));
    }

    [Fact]
    public void GateKeepsLiquidBatchWholeWhenItDoesNotFit()
    {
        var world = new World(TestData.MainWorkbench(liquidCapacity: 1, storedLiquidCount: 0), TestData.Secondary());
        Assert.True(world.BootstrapAddLiquid(world.Resource, LiquidMark.Yang, 2));
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        Assert.True(world.TryAddLiquid(world.Main, LiquidMark.Yang, 1));

        Assert.Equal(ExecutionState.Delivered, execution.Run());

        // 散装液保持整批语义：目标区放不下整批 → 一份都不移动，事件仍然发生并如实记录。
        var gate = Assert.Single(execution.Events,
            e => e.Kind == ExecutionEventKind.GateOpened && e.FromZone == "资源区");
        Assert.Equal("Partial", gate.StepStatus);
        Assert.Equal(0, gate.Liquid!.Moved);
        Assert.Equal(1, gate.Liquid.Remaining);
        Assert.Contains("停止原因：LiquidPreconditionFailed", gate.Description);
        Assert.Contains(gate.StepChecks!, check =>
            check.Code == "DeclaredLiquidCapacityReached" && !check.Passed);

        // 资源区的两份液原封不动：整批没被移动；本执行的预留在终态清理时释放。
        Assert.Equal(2, world.Resource.StoredLiquidCount);
        Assert.Equal(0, world.Resource.ReservedLiquidCountFor(execution.ExecutionId!.Value, LiquidMark.Yang));

        // 世界不因放闸少移动一份液而拒绝订单：jar 仍然进了主工作台区，
        // 工作台用它自己已有的公共液完成 Fill，订单最终照常交付。
        Assert.Equal(ExecutionState.Delivered, execution.State);
    }

    [Fact]
    public void ExpansionResultCopiesAndProtectsAllInputCollections()
    {
        var ops = new List<PrimitiveOp> { new AssignExecutionIdOp(7) };
        var candidates = new List<FactCandidate> { new("GateOpened", null) };
        var dependencies = new List<ReadDependency>
        {
            new(DependencyKind.ZoneJarCount, "Main", 2),
        };

        var expansion = new ExpansionResult(
            ops,
            candidates,
            Partial: false,
            StopReason.None,
            dependencies);

        ops.Clear();
        candidates.Clear();
        dependencies.Clear();

        Assert.Single(expansion.Ops);
        Assert.Single(expansion.Candidates);
        Assert.Single(expansion.ReadDependencies);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<PrimitiveOp>)expansion.Ops).Add(new AssignExecutionIdOp(8)));
        Assert.Throws<NotSupportedException>(() =>
            ((IList<FactCandidate>)expansion.Candidates).Clear());
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ReadDependency>)expansion.ReadDependencies).Clear());
    }

    [Fact]
    public void TransitionScopeReadOnlyViewsCannotBypassCommitGuards()
    {
        var world = CreateWorld();
        var ledger = new IntentLedger(
            world.IncarnationId,
            TransitionKind.JarAdd,
            "scope-read-only-test");
        var scope = new WorldTransitionScope(TransitionKind.JarAdd, null, 1, ledger);
        scope.MarkChanged(world.Resource);
        scope.MarkQueueChanged(world.Main.Workbench!.OperationQueue);
        scope.Commit();

        Assert.Throws<NotSupportedException>(() =>
            ((IList<Zone>)scope.ChangedZones).Add(world.Main));
        Assert.Throws<NotSupportedException>(() =>
            ((IList<WorkbenchOperationQueue>)scope.QueueChanges).Clear());
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ICommitFact>)scope.Facts).Add(new ExecutionBoundFact(1, 1)));
    }

    [Fact]
    public void IntentLedgerReadOnlyViewsDoNotExposeMutableBackingCollections()
    {
        var ledger = new IntentLedger(
            WorldIncarnationId.New(),
            TransitionKind.JarAdd,
            "ledger-read-only-test");
        ledger.Register(new BusinessIntent(
            BusinessIntentKind.GateTransfer,
            "gate",
            new[] { "GateOpened" }));
        ledger.Freeze();
        ledger.AddExpansion(new ExpansionResult(
            Array.Empty<PrimitiveOp>(),
            Array.Empty<FactCandidate>(),
            false,
            StopReason.None,
            new[] { new ReadDependency(DependencyKind.ZoneJarCount, "Main", 0) }));

        Assert.Throws<NotSupportedException>(() =>
            ((IList<BusinessIntent>)ledger.Intents).Clear());
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ExpansionResult>)ledger.Expansions).Clear());
        Assert.IsNotType<HashSet<ReadDependency>>(ledger.ReadDependencies);
    }

    [Fact]
    public void BusinessIntentExpectedFactKindsAreSnapshottedAndReadOnly()
    {
        var ledger = new IntentLedger(
            WorldIncarnationId.New(),
            TransitionKind.ExecutionLock,
            "business-intent-fact-snapshot");
        var expectedKinds = new List<string> { "ExecutionBound" };
        ledger.Register(new BusinessIntent(
            BusinessIntentKind.ExecutionLock,
            "lock",
            expectedKinds));

        expectedKinds[0] = "GateOpened";

        var registered = Assert.Single(ledger.Intents);
        Assert.Equal("ExecutionBound", Assert.Single(registered.ExpectedFactKinds));
        Assert.Throws<NotSupportedException>(() =>
            ((IList<string>)registered.ExpectedFactKinds).Add("GateOpened"));
    }

    [Fact]
    public void LedgerFreezesAndRejectsFurtherIntents()
    {
        var world = CreateWorld();

        var error = Assert.Throws<InvalidOperationException>(() =>
            world.RunTransition(TransitionKind.JarAdd, null, scope =>
            {
                var ledger = scope.Ledger;
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.GateTransfer, "first", [nameof(GateOpenedFact)]));
                ledger.Freeze();
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.Deliver, "second", [nameof(OrderFulfilledFact)]));
                return WorldCommandResult.Success();
            }));

        Assert.Contains("账本已冻结", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LedgerRejectsAfterApplied()
    {
        var world = CreateWorld();

        var error = Assert.Throws<InvalidOperationException>(() =>
            world.RunTransition(TransitionKind.JarAdd, null, scope =>
            {
                var ledger = scope.Ledger;
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.Deliver, "deliver", [nameof(OrderFulfilledFact)]));
                ledger.Freeze();
                ledger.MarkChecked();
                ledger.MarkApplying();
                ledger.MarkApplied();
                ledger.Reject(WorldCommandResult.Reject(
                    WorldCommandRejection.InvalidState, "late rejection"));
                return WorldCommandResult.Success();
            }));

        Assert.Contains("账本处于", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SuccessfulTransitionMissingExpectedBusinessFactEntersCommitFault()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");

        var result = world.RunTransition(
            TransitionKind.ExecutionLock,
            17,
            scope =>
            {
                scope.Ledger.Register(new BusinessIntent(
                    BusinessIntentKind.ExecutionLock,
                    "lock must publish ExecutionBound",
                    ["ExecutionBound"]));
                scope.Ledger.Freeze();
                scope.Ledger.MarkChecked();
                scope.Ledger.MarkApplying();
                world.Resource.AddJar(jar, scope);
                scope.Ledger.MarkApplied();
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        Assert.True(world.IsCommitFaulted);
        Assert.Contains(jar, world.Resource.Jars);
        Assert.Equal(0, world.Version);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.ExecutionLock, fault.Kind);
        Assert.Equal(CommitPhase.Validate, fault.Phase);
        Assert.Equal(17, fault.ExecutionId);
        Assert.Empty(fault.FactKinds!);
    }

    [Fact]
    public void GateOpenedFactCarriesAcceptedPrefixAndStopReason()
    {
        var world = new World(TestData.MainWorkbench(jarCapacity: 2), TestData.Secondary());
        var observer = new RecordingObserver();
        world.RegisterCommitObserver(observer);
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 2)));
        world.Main.AddJar(TestData.Jar("方"));

        Assert.Equal(ExecutionState.Failed, execution.Run());

        // 两道闸门各产生一次放闸事实；这里取资源区→主工作台区那一道（部分放闸）。
        var gateCommit = observer.Commits.First(commit =>
            commit.Facts is not null && commit.Facts.Any(fact =>
                fact is GateOpenedFact opened && opened.GateIndex == 0));
        var gateFact = Assert.Single(gateCommit.Facts!, fact => fact is GateOpenedFact) as GateOpenedFact;
        Assert.Equal(1, gateFact!.AcceptedJarCount);
        Assert.Equal(2, gateFact.RequestedJarCount);
        Assert.True(gateFact.Partial);
        Assert.Equal("TargetJarCapacityReached", gateFact.StopReason);

        // 放闸登记由通道处理提交承载：同一次提交必须同时落下通道级事实。
        Assert.Contains(gateCommit.Facts!, fact => fact is MovementProcessedFact);
    }

    [Fact]
    public void CommitDiagnosticsStayBounded()
    {
        var world = CreateWorld();
        for (var index = 0; index < 20; index++)
        {
            world.RegisterCommitObserver(new ThrowingObserver());
        }

        var recorder = new RecordingObserver();
        world.RegisterCommitObserver(recorder);

        world.RunTransition(TransitionKind.JarAdd, null, scope =>
        {
            world.Resource.AddJar(TestData.Jar("圆"), scope);
            return WorldCommandResult.Success();
        });
        world.RunTransition(TransitionKind.JarAdd, null, scope =>
        {
            world.Resource.AddJar(TestData.Jar("方"), scope);
            return WorldCommandResult.Success();
        });

        Assert.Equal(16, world.CommitObserverErrors.Count);
        Assert.Equal(2, recorder.Commits.Count);
        Assert.Equal(0, recorder.Commits[0].Diagnostics!.ObserverErrorCount);
        Assert.Equal(20, recorder.Commits[1].Diagnostics!.ObserverErrorCount);
        Assert.Equal(20, recorder.Commits[1].Diagnostics!.RecentErrors.Count + 4);
    }

    private sealed class RecordingObserver : IWorldCommitObserver
    {
        public List<CommitInfo> Commits { get; } = [];

        public Action<CommitInfo>? OnCommit { get; set; }

        public bool WantsSnapshot => false;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot)
        {
            Commits.Add(commit);
            OnCommit?.Invoke(commit);
        }
    }

    private sealed class ThrowingObserver : IWorldCommitObserver
    {
        public bool WantsSnapshot => false;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) =>
            throw new InvalidOperationException("observer boom");
    }

    [Fact]
    public void QueueHeadCheckIsReadOnlyAndApplyConsumesFrozenResult()
    {
        var world = CreateWorld();
        var jar = new Jar(new JarType(TestData.Shape("方"), LiquidMark.Empty)) { ExecutionId = 7 };
        world.Main.AddJar(jar);
        var entry = new WorkbenchQueueEntry(7, WorkbenchOperation.Fill(), jar);

        var versionBefore = world.ZoneVersion(world.Main);
        var check = world.Main.CheckWorkbenchOperation(entry);

        Assert.True(check.Accepted);
        Assert.Equal(0, check.ReservedLiquidConsumed);
        Assert.True(jar.Type.IsEmpty);
        Assert.Equal(versionBefore, world.ZoneVersion(world.Main));

        var applied = world.Main.ApplyCheckedWorkbenchOperation(entry, check.ReservedLiquidConsumed);

        Assert.True(applied.Executed);
        Assert.False(jar.Type.IsEmpty);
        Assert.Equal(versionBefore + 1, world.ZoneVersion(world.Main));
    }

    [Fact]
    public void QueueHeadCheckRejectsForeignJarWithoutSideEffects()
    {
        var world = CreateWorld();
        var jar = new Jar(new JarType(TestData.Shape("方"), LiquidMark.Empty));
        world.Main.AddJar(jar);
        var versionBefore = world.ZoneVersion(world.Main);

        var check = world.Main.CheckWorkbenchOperation(
            new WorkbenchQueueEntry(1, WorkbenchOperation.Fill(), jar));

        Assert.False(check.Accepted);
        Assert.Contains("不属执行 #1", check.Reason);
        Assert.True(jar.Type.IsEmpty);
        Assert.Equal(versionBefore, world.ZoneVersion(world.Main));
    }

    [Fact]
    public void TransferCheckRejectsFullTargetWithoutSideEffects()
    {
        var source = new Zone("源", jarCapacity: 4);
        var target = new Zone("目标", jarCapacity: 1);
        target.AddJar(TestData.Jar("方"));
        var jar = TestData.Jar("方");
        source.AddJar(jar);

        var check = source.CheckTransferJarTo(target, jar);

        Assert.False(check.Accepted);
        Assert.Contains("容量不足", check.Reason);
        Assert.Same(jar, Assert.Single(source.Jars));
        Assert.Single(target.Jars);
        Assert.DoesNotContain(jar, target.Jars);
    }

    [Fact]
    public void ReservedLiquidCheckRejectsWhenAllAvailableIsReserved()
    {
        var source = new Zone("源", liquidCapacity: 4);
        var target = new Zone("目标", liquidCapacity: 4);
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 1));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 5));

        var check = source.CheckTransferReservedLiquidTo(target, LiquidMark.Yang, executionId: 7);

        Assert.False(check.Accepted);
        Assert.Contains("已被预留", check.Reason);
        Assert.Equal(1, source.StoredLiquidCount);
        Assert.Equal(1, source.ReservedLiquidCount);
    }

    [Fact]
    public void DeliverCheckRejectsForeignOwnershipWithoutRemoving()
    {
        var zone = new Zone("订单区", jarCapacity: 4);
        var jar = TestData.Jar("方");
        jar.ExecutionId = 3;
        zone.AddJar(jar);

        var check = zone.CheckDeliverJars(new[] { jar }, executionId: 4);

        Assert.False(check.Accepted);
        Assert.Contains("不属于本执行", check.Reason);
        Assert.Same(jar, Assert.Single(zone.Jars));
        Assert.Equal(3, jar.ExecutionId);
    }

    [Fact]
    public void AddJarCheckRejectsFullZoneWithoutSideEffects()
    {
        var zone = new Zone("区", jarCapacity: 1);
        zone.AddJar(TestData.Jar("方"));
        var extra = TestData.Jar("方");

        var check = zone.CheckAddJar(extra);

        Assert.False(check.Accepted);
        Assert.Contains("不接受该 jar", check.Reason);
        Assert.Single(zone.Jars);
        Assert.Null(extra.ExecutionId);
    }

    [Fact]
    public void RemoveLiquidCheckRejectsReservedWithoutSideEffects()
    {
        var zone = new Zone("区", liquidCapacity: 4);
        Assert.True(zone.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(zone.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 9));

        var check = zone.CheckRemoveLiquid(1);

        Assert.False(check.Accepted);
        Assert.Contains("未被预留", check.Reason);
        Assert.Equal(2, zone.StoredLiquidCount);
        Assert.Equal(2, zone.ReservedLiquidCount);
    }

    [Fact]
    public void QueueVersionMovesIndependentlyFromWorldVersion()
    {
        var world = CreateWorld();
        var queue = world.Main.Workbench!.OperationQueue;
        var worldVersion = world.Version;
        var jar = TestData.Jar("方");

        queue.Enqueue(1, WorkbenchOperation.Fill(), jar);

        Assert.Equal(1, queue.Version);
        Assert.Equal(worldVersion, world.Version);
        Assert.Null(world.LastCommit);
    }

    [Fact]
    public void CommitObservationQueueVersionsCannotBeMutatedByObservers()
    {
        var world = CreateWorld();
        var observer = new RecordingObserver
        {
            OnCommit = commit =>
            {
                Assert.Throws<NotSupportedException>(() =>
                    ((IList<QueueVersionInfo>)commit.ChangedQueues!).Clear());
            },
        };
        world.RegisterCommitObserver(observer);

        var result = world.RunTransition(
            TransitionKind.QueueEnqueue,
            null,
            scope =>
            {
                var jar = TestData.Jar("方");
                var operation = WorkbenchOperation.Fill();
                world.Main.Workbench!.OperationQueue.Enqueue(1, operation, jar);
                scope.MarkQueueChanged(world.Main.Workbench.OperationQueue);
                scope.AddFact(new QueueEnqueuedFact(1, 0, jar.Id, operation));
                return WorldCommandResult.Success();
            });

        Assert.True(result.Accepted);
        Assert.Single(Assert.Single(observer.Commits).ChangedQueues!);
    }

    [Fact]
    public void QueueChangesAreCommittedWithOwnVersionAndFacts()
    {
        var world = CreateWorld();
        var observer = new RecordingObserver();
        world.RegisterCommitObserver(observer);
        var queue = world.Main.Workbench!.OperationQueue;
        var jar = TestData.Jar("方");

        var result = world.RunTransition(
            TransitionKind.QueueEnqueue,
            null,
            scope =>
            {
                var operation = WorkbenchOperation.Fill();
                queue.Enqueue(1, operation, jar);
                scope.AddFact(new QueueEnqueuedFact(1, 0, jar.Id, operation));
                return WorldCommandResult.Success();
            });

        Assert.True(result.Accepted);
        var info = Assert.Single(observer.Commits);
        var queueVersion = Assert.Single(info.ChangedQueues!);
        Assert.Equal("Main", queueVersion.Name);
        Assert.Equal(1, queueVersion.Version);
        Assert.Equal(world.Main.WorkbenchId, queueVersion.WorkbenchId);
        Assert.Contains(info.Facts!, fact => fact.Kind == "QueueEnqueued");
        Assert.Equal(1, world.Main.Workbench!.OperationQueue.Version);
    }

    [Fact]
    public void AbortRecordsPerQueueCancellation()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("方"));
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1 });
        var execution = Execution.Create(world, demand);
        var id = execution.ExecutionId!.Value;

        var queued = TestData.Jar("圆");
        queued.ExecutionId = id;
        world.Main.AddJar(queued);
        world.Main.Workbench!.OperationQueue.Enqueue(id, WorkbenchOperation.Fill(), queued);

        execution.Abort("测试中止。");

        var fact = Assert.IsType<QueueCancelledFact>(
            Assert.Single(world.LastCommit!.Facts, item => item is QueueCancelledFact));
        Assert.Equal(id, fact.ExecutionId);
        Assert.Equal(id, fact.ExecutionId);
        Assert.Single(fact.Queues);
        Assert.Equal(world.Main.Name, fact.Queues[0].Queue);
        Assert.Equal(1, fact.Queues[0].Count);
        Assert.Empty(world.Main.Workbench.OperationQueue.Entries);
    }

    [Fact]
    public void CommitContractTypesStayInternal()
    {
        var types = new[]
        {
            typeof(WorldIncarnationId),
            typeof(CommitId),
            typeof(CommitIdentity),
            typeof(CommitPhase),
            typeof(ICommitFact),
            typeof(ExecutionBoundFact),
            typeof(ExecutionDeliveredFact),
            typeof(AttemptSucceededFact),
            typeof(OrderFulfilledFact),
            typeof(CommitEnvelope),
            typeof(CommitFaultRecord),
            typeof(CommitContext),
            typeof(IntentLedger),
            typeof(BusinessIntent),
            typeof(ExpansionResult),
            typeof(PrimitiveOp),
            typeof(FaultSite),
            typeof(CommitObservationDiagnostics),
            typeof(CommitInfo),
        };

        Assert.All(types, type => Assert.False(type.IsPublic, $"{type.Name} 必须是 internal。"));

        var property = typeof(World).GetProperty(
            "IncarnationId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(property);
        Assert.True(property!.GetMethod!.IsAssembly, "World.IncarnationId 必须是 internal。");
    }

    [Fact]
    public void FaultRecordCarriesPrimitiveProgress()
    {
        var world = CreateWorld();

        var result = world.RunTransition(
            TransitionKind.WorkbenchOperation,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);

                var ledger = scope.Ledger;
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.ExecutionLock, "锁", [nameof(ExecutionBoundFact)]));
                ledger.Freeze();
                ledger.AddExpansion(new ExpansionResult(
                    [new AssignExecutionIdOp(1), new ExecutionStampOp(TestData.Jar("圆"), 1)],
                    [],
                    Partial: false,
                    StopReason.None,
                    []));
                ledger.MarkChecked();
                ledger.MarkApplying();
                ledger.MarkPrimitiveApplied();
                throw new InvalidOperationException("模拟 Apply 中途失败。");
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(1, fault.IntentCount);
        Assert.Equal(2, fault.PlannedPrimitives);
        Assert.Equal(1, fault.AppliedPrimitives);
        Assert.Equal(0, fault.FactDraftCount);
    }

    [Fact]
    public void GateMovementExpansionRecordsReadDependencies()
    {
        // 放闸不再走内联展开器：通道处理提交自己登记"计划尝试"的 primitive 与读取依赖。
        // 契约不变——世界账本仍然记录这次处理读过哪些区约束。
        var source = new Zone(
            "资源区",
            jarCapacity: 4,
            liquidCapacity: 4,
            acceptedLiquids: [LiquidMark.Yang]);
        var target = new Zone(
            "主工作台区",
            jarCapacity: 2,
            liquidCapacity: 2,
            acceptedLiquids: [LiquidMark.Yang]);
        var jar = TestData.Jar("圆");
        source.AddJar(jar);

        var registration = new MovementRegistration(
            1,
            MovementBoundary.ResourceToMain,
            MovementOrigin.ExecutionGate,
            3,
            0,
            "test:gate:read-dependencies",
            [jar],
            LiquidMark.Yang,
            1,
            2,
            2,
            new HashSet<LiquidMark> { LiquidMark.Yang });

        var dependencies = MovementChannelProcessor.ReadDependencies(source, target, registration);
        Assert.Contains(
            dependencies,
            dependency => dependency.Kind == DependencyKind.ZoneJarCount && dependency.Key == "主工作台区");
        Assert.Contains(
            dependencies,
            dependency => dependency.Kind == DependencyKind.ZoneLiquidCount && dependency.Key == "资源区");

        var ops = MovementChannelProcessor.PlannedOps(source, target, registration);
        Assert.Same(jar, Assert.Single(ops.OfType<JarTransferOp>()).Jar);
        Assert.Equal(1, Assert.Single(ops.OfType<ReservedLiquidTransferOp>()).Count);
    }

    private sealed class ProbeObserver(bool wantsSnapshot) : IWorldCommitObserver
    {
        public CommitInfo? Commit { get; private set; }

        public WorldResourceSnapshot? Snapshot { get; private set; }

        public bool WantsSnapshot => wantsSnapshot;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot)
        {
            Commit = commit;
            Snapshot = snapshot;
        }
    }
}

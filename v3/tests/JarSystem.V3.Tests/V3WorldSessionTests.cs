using JarSystem.V3.Contracts;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Runtime;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class V3WorldSessionTests
{
    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private sealed class ThrowingQueueCancellationParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["QueueCancelled"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (facts.Any(fact => fact is QueueCancelledFact))
                throw new InvalidOperationException("注入队列取消提交参与者故障。");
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

    private sealed class ThrowingQueueResultConsumedParticipant : ICommitParticipant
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
    public void WorldCreationRejectsDuplicateWorkbenchIdentityAsInvalidConfiguration()
    {
        var identity = Guid.NewGuid();
        var main = Workbench() with { Identity = identity };
        var secondary = Workbench() with { Identity = identity };

        var exception = Assert.Throws<ArgumentException>(() =>
            V3WorldSession.Create(new V3WorldOptions(
                MainWorkbench: main,
                SecondaryWorkbench: secondary)));

        Assert.Contains("身份", exception.Message);
    }

    [Fact]
    public void SessionCreatesSealedWorldAndStableFourZoneSnapshot()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));

        var snapshot = session.CaptureSnapshot();

        Assert.True(snapshot.IsSealed);
        Assert.Equal(4, snapshot.Zones.Count);
        Assert.Equal(V3Zone.Resource, snapshot.Zones[0].Zone);
        Assert.Equal(V3Zone.Main, snapshot.Zones[1].Zone);
        Assert.NotNull(snapshot.Zones[1].WorkbenchId);
        Assert.Empty(snapshot.Zones[2].Jars);
    }

    [Fact]
    public void RepeatedMultiTypeOrderPreviewsUseTheSameUnreservedInventory()
    {
        static V3WorkbenchDefinition MultiShapeWorkbench() => new(
            JarCapacity: 8,
            LiquidCapacity: 8,
            MainShapes: ["圆", "方"],
            ExtraShapes: [],
            AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
            StoredLiquidType: V3Liquid.Yin,
            StoredLiquidCount: 0);

        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: MultiShapeWorkbench(),
            SecondaryWorkbench: MultiShapeWorkbench(),
            InitialJars:
            [
                new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)),
                new V3InitialJar(V3Zone.Resource, new V3JarType("方", V3Liquid.Empty)),
            ]));

        var request = new V3OrderRequest(
            V3OrderType.B,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Empty)] = 1,
                [new V3JarType("方", V3Liquid.Empty)] = 1,
            });

        var before = session.CaptureSnapshot();
        var first = session.PreviewOrder(request);
        var second = session.PreviewOrder(request);
        var after = session.CaptureSnapshot();

        Assert.True(first.Feasible, first.Message);
        Assert.True(second.Feasible, second.Message);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Empty(after.Executions);
        Assert.Equal(
            before.Zones.Select(zone => zone.Jars.Count),
            after.Zones.Select(zone => zone.Jars.Count));
    }

    [Fact]
    public void ContinuousExternalGenerationYieldsUniqueStableIdsInSnapshots()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var ids = new List<Guid>();

        for (var i = 0; i < 8; i++)
        {
            var add = session.AddJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                new V3JarType("圆", V3Liquid.Empty),
                out var jarId);
            Assert.True(add.Accepted, add.Message);
            ids.Add(jarId.Value);
        }

        Assert.Equal(ids.Count, ids.Distinct().Count());
        var snapshot = session.CaptureSnapshot();
        var resourceJars = Assert.Single(snapshot.Zones, z => z.Zone == V3Zone.Resource).Jars;
        Assert.Equal(ids.Count, resourceJars.Count);
        Assert.All(resourceJars, jar => Assert.Contains(jar.Id.Value, ids));
        Assert.Equal(ids.Count, resourceJars.Select(jar => jar.Id.Value).Distinct().Count());

        // 再生成一只，已有 Jar 的身份不得漂移。
        session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("方", V3Liquid.Empty), out var extra);
        var after = Assert.Single(session.CaptureSnapshot().Zones, z => z.Zone == V3Zone.Resource).Jars;
        Assert.All(ids, id => Assert.Contains(after, jar => jar.Id.Value == id));
        Assert.Contains(after, jar => jar.Id.Value == extra.Value);
    }

    [Fact]
    public void PinnedIdentityReplayIsOrderStable()
    {
        var identities = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();

        Guid[] Replay()
        {
            using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
            for (var i = 0; i < identities.Length; i++)
            {
                var add = session.AddJar(
                    V3ResourceAddress.InZone(V3Zone.Resource),
                    new V3JarType("圆", V3Liquid.Empty),
                    identities[i],
                    out var jarId);
                Assert.True(add.Accepted, add.Message);
            }
            return Assert.Single(session.CaptureSnapshot().Zones, z => z.Zone == V3Zone.Resource)
                .Jars.Select(jar => jar.Id.Value).ToArray();
        }

        var first = Replay();
        var second = Replay();
        Assert.Equal(identities, first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void AddJarRuntimeIdentityCollisionIsRejectedBeforeCoreMutation()
    {
        using var session = V3WorldSession.Create();
        var identity = Guid.NewGuid();
        var jarId = new V3JarId(identity);

        var forwardIndex = GetIdentityIndex(session, "_jars");
        forwardIndex.Add(jarId, null);

        var before = session.CaptureSnapshot();
        Assert.Throws<InvalidOperationException>(() => session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            identity,
            out _));

        var after = session.CaptureSnapshot();
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Empty(Assert.Single(after.Zones, zone => zone.Zone == V3Zone.Resource).Jars);

        var reverseIndex = GetIdentityIndex(session, "_jarIds");
        Assert.Empty(reverseIndex.Keys.Cast<object>());
        Assert.True(forwardIndex.Contains(jarId));
    }

    [Fact]
    public void AddJarCapacityRejectionRollsBackPreRegisteredIdentity()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench() with { JarCapacity = 1 }));

        var first = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Main),
            new V3JarType("圆", V3Liquid.Empty),
            out var firstId);
        Assert.True(first.Accepted, first.Message);
        var before = session.CaptureSnapshot();

        var rejected = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Main),
            new V3JarType("方", V3Liquid.Empty),
            out var rejectedId);
        var after = session.CaptureSnapshot();

        Assert.False(rejected.Accepted);
        Assert.Equal(V3ErrorCode.Capacity, rejected.ErrorCode);
        Assert.Equal(default, rejectedId);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Single(Assert.Single(after.Zones, zone => zone.Zone == V3Zone.Main).Jars);

        var forward = GetIdentityIndex(session, "_jars");
        var reverse = GetIdentityIndex(session, "_jarIds");
        Assert.Single(forward.Keys.Cast<object>());
        Assert.Single(reverse.Keys.Cast<object>());
        Assert.True(forward.Contains(firstId));
        Assert.DoesNotContain(rejectedId, forward.Keys.Cast<object>().OfType<V3JarId>());
    }

    [Fact]
    public void AddJarDuplicateActiveIdentityKeepsCoreRejectionContract()
    {
        using var session = V3WorldSession.Create();
        var identity = Guid.NewGuid();

        var first = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            identity,
            out var firstId);
        Assert.True(first.Accepted, first.Message);

        var before = session.CaptureSnapshot();
        var duplicate = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("方", V3Liquid.Empty),
            identity,
            out var duplicateId);
        var after = session.CaptureSnapshot();

        Assert.False(duplicate.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, duplicate.ErrorCode);
        Assert.Equal(default, duplicateId);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Equal(firstId, Assert.Single(
            Assert.Single(after.Zones, zone => zone.Zone == V3Zone.Resource).Jars).Id);
    }

    [Fact]
    public void HostCanAddAndTransferJarByStableIds()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var workbenchId = Assert.Single(session.CaptureSnapshot().Workbenches).Id;

        var add = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out var jarId);

        Assert.True(add.Accepted, add.Message);
        Assert.NotEqual(Guid.Empty, jarId.Value);

        var transfer = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            jarId);

        Assert.True(transfer.Accepted, transfer.Message);
        var snapshot = session.CaptureSnapshot();
        Assert.Empty(snapshot.Zones.Single(zone => zone.Zone == V3Zone.Resource).Jars);
        Assert.Equal(jarId, Assert.Single(snapshot.Zones.Single(zone => zone.Zone == V3Zone.Main).Jars).Id);
    }

    [Fact]
    public void DetachedWorkbenchKeepsIdentityAndCanBeReattached()
    {
        using var session = V3WorldSession.Create();
        var workbenchId = session.CreateWorkbench(Workbench());

        Assert.True(session.AttachWorkbench(V3Zone.Main, workbenchId).Accepted);
        Assert.Equal(workbenchId, session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Main).WorkbenchId);

        Assert.True(session.DetachWorkbench(V3Zone.Main).Accepted);
        var detached = Assert.Single(session.CaptureSnapshot().Workbenches);
        Assert.Equal(workbenchId, detached.Id);
        Assert.Null(detached.InstalledAt);

        Assert.True(session.AttachWorkbench(V3Zone.Secondary, workbenchId).Accepted);
        Assert.Equal(workbenchId, session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Secondary).WorkbenchId);
    }

    [Fact]
    public void StateChangedObserverCannotReenterAndCannotBreakCommittedCommand()
    {
        using var session = V3WorldSession.Create();
        V3CommandResult nested = default;
        session.StateChanged += (_, _) =>
        {
            nested = session.AddLiquid(
                V3ResourceAddress.InZone(V3Zone.Resource),
                V3Liquid.Yang,
                1);
            throw new InvalidOperationException("observer failure");
        };

        var result = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _);

        Assert.True(result.Accepted, result.Message);
        Assert.Equal(V3ErrorCode.ReentrantMutation, nested.ErrorCode);
        Assert.Single(session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Resource).Jars);
        Assert.Single(session.ObserverErrors);
    }

    [Fact]
    public void PreviewOrderIsReadOnlyAndMatchesTheSubsequentStart()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var notifications = 0;
        session.StateChanged += (_, _) => notifications++;
        var before = session.CaptureSnapshot();
        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 });

        var preview = session.PreviewOrder(request);
        var after = session.CaptureSnapshot();

        Assert.True(preview.Feasible, preview.Message);
        Assert.Equal(V3ErrorCode.None, preview.ErrorCode);
        Assert.Equal(new[] { V3Zone.Resource, V3Zone.Main, V3Zone.Order }, preview.Route);
        Assert.Equal(1, preview.TotalJars);
        Assert.Equal(2, preview.Actions.Count(action => action.Kind == V3OrderActionKind.Gate));
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Equal(before.SchedulerTick, after.SchedulerTick);
        Assert.Empty(after.Executions);
        Assert.Equal(
            before.Zones.SelectMany(zone => zone.Jars).Select(jar => (jar.Id, jar.Type, jar.IsLocked, jar.LockedBy)),
            after.Zones.SelectMany(zone => zone.Jars).Select(jar => (jar.Id, jar.Type, jar.IsLocked, jar.LockedBy)));
        Assert.Equal(
            before.Zones.Select(zone => (zone.Zone, zone.ReservedLiquidCount, zone.AvailableLiquidCount, zone.Version)),
            after.Zones.Select(zone => (zone.Zone, zone.ReservedLiquidCount, zone.AvailableLiquidCount, zone.Version)));
        Assert.Equal(0, notifications);

        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);
        Assert.Equal(1, notifications);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.NotNull(execution);
    }

    [Fact]
    public void InfeasiblePreviewDoesNotMutateWorldAndMatchesStartRejection()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var notifications = 0;
        session.StateChanged += (_, _) => notifications++;
        var before = session.CaptureSnapshot();
        var request = new V3OrderRequest(
            V3OrderType.B,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 });

        var preview = session.PreviewOrder(request);
        var afterPreview = session.CaptureSnapshot();

        Assert.False(preview.Feasible);
        Assert.Equal(V3ErrorCode.NotFeasible, preview.ErrorCode);
        Assert.Equal(before.Version, afterPreview.Version);
        Assert.Equal(before.SessionRevision, afterPreview.SessionRevision);
        Assert.Empty(afterPreview.Executions);
        Assert.Equal(0, notifications);

        var started = session.StartOrder(request, out _);
        Assert.False(started.Accepted);
        Assert.Equal(preview.ErrorCode, started.ErrorCode);
        Assert.Equal(before.Version, session.CaptureSnapshot().Version);
        Assert.Equal(before.SessionRevision, session.CaptureSnapshot().SessionRevision);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public void PreviewRejectsInsufficientLiquidWithoutReservingAnything()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: new V3WorkbenchDefinition(
                JarCapacity: 8,
                LiquidCapacity: 8,
                MainShapes: ["圆"],
                ExtraShapes: ["方"],
                AcceptedLiquids: [V3Liquid.Yin],
                StoredLiquidType: V3Liquid.Yin,
                StoredLiquidCount: 0),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Yin)] = 1 });
        var before = session.CaptureSnapshot();

        var preview = session.PreviewOrder(request);
        var after = session.CaptureSnapshot();

        Assert.False(preview.Feasible);
        Assert.Equal(V3ErrorCode.NotFeasible, preview.ErrorCode);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Equal(
            before.Zones.Select(zone => zone.ReservedLiquidCount),
            after.Zones.Select(zone => zone.ReservedLiquidCount));
        Assert.Empty(after.Executions);
    }

    [Fact]
    public void SessionCanStartAndAdvanceAnOrderWithoutExposingCoreObjects()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));

        var started = session.StartOrder(
            new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out var handle);

        Assert.True(started.Accepted, started.Message);
        var run = session.RunUntilIdle(32);
        Assert.True(run.Ticks > 0);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.NotNull(execution);
        Assert.Equal(V3ExecutionState.Delivered, execution!.State);
        Assert.Equal(1, execution.DeliveredJars);
    }

    [Fact]
    public void ExecutionEventProjectionPreservesActualNonZeroLiquidGateTransfer()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: new V3WorkbenchDefinition(
                JarCapacity: 8,
                LiquidCapacity: 8,
                MainShapes: ["圆"],
                ExtraShapes: ["方"],
                AcceptedLiquids: [V3Liquid.Yin],
                StoredLiquidType: V3Liquid.Yin,
                StoredLiquidCount: 0),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));

        var supplied = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yin,
            1);
        Assert.True(supplied.Accepted, supplied.Message);

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Yin)] = 1 });
        var preview = session.PreviewOrder(request);
        Assert.True(preview.Feasible, preview.Message);

        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);
        session.RunUntilIdle(32);

        var gate = Assert.Single(
            session.GetExecutionEvents(handle),
            item => item.Kind == "GateOpened" &&
                    item.LiquidMove is { Moved: > 0 });

        Assert.Equal(V3Liquid.Yin, gate.LiquidMove!.Type);
        Assert.Equal(1, gate.LiquidMove.Moved);
        Assert.Equal(0, gate.LiquidMove.Remaining);
        Assert.Equal(gate.LiquidCount, gate.LiquidMove.Moved);
        Assert.Equal(gate.JarCount, gate.JarTransfer!.Moved);

        var events = session.GetExecutionEvents(handle);
        var locked = Assert.Single(events, item => item.Kind == "Locked");
        Assert.All(events, item => Assert.Equal(events[0].ActionCount, item.ActionCount));
        Assert.Equal(0, locked.ActionIndex);
        Assert.Contains("闸门", gate.ActionDescription, StringComparison.Ordinal);
        Assert.Equal("Succeeded", gate.StepStatus);
        Assert.NotEmpty(gate.StepChecks!);
        Assert.All(gate.StepChecks!, check => Assert.True(check.Passed, check.FailureReason));
        var waiting = Assert.Single(events, item => item.Kind == "OperationWaiting");
        Assert.Equal("Waiting", waiting.StepStatus);
        Assert.True(waiting.CanRetry);
        Assert.Contains(waiting.StepChecks!, check => check.Code == "WorkbenchResultReady" && !check.Passed);
        var enqueued = Assert.IsType<V3ExecutionQueueEntryEnqueue>(waiting.QueueEntryEnqueued);
        Assert.Equal(waiting.ExecutionId, enqueued.ExecutionId);
        Assert.True(waiting.CommitId.HasValue);
        var enqueueCommit = Assert.Single(session.GetCommits(waiting.CommitId.Value - 1, 8),
            commit => commit.CommitId == waiting.CommitId.Value);
        Assert.Equal("QueueEnqueue", enqueueCommit.Transition);
        Assert.Equal(waiting.ExecutionId, enqueueCommit.ExecutionId);
        Assert.Contains("QueueEnqueued", enqueueCommit.Facts);
        Assert.Equal(session.CaptureSnapshot().Id, waiting.WorldId);
        var operationApplied = Assert.Single(events, item => item.Kind == "OperationApplied");
        Assert.Equal(waiting.WorldId, operationApplied.WorldId);
        Assert.Equal("Succeeded", operationApplied.StepStatus);
        Assert.All(operationApplied.StepChecks!, check => Assert.True(check.Passed, check.FailureReason));
        var produced = Assert.IsType<V3ExecutionQueueResultProduction>(operationApplied.QueueResultProduced);
        var consumedResult = Assert.IsType<V3ExecutionQueueResultConsumption>(operationApplied.QueueResultConsumed);
        Assert.True(produced.Executed);
        Assert.Null(produced.FailureReason);
        Assert.Equal(enqueued.ExecutionId, produced.ExecutionId);
        Assert.Equal(enqueued.JarId, produced.JarId);
        Assert.Equal(enqueued.Operation, produced.Operation);
        Assert.Equal(produced.ExecutionId, consumedResult.ExecutionId);
        Assert.Equal(produced.JarId, consumedResult.JarId);
        Assert.Equal(produced.Operation, consumedResult.Operation);
        Assert.True(produced.CommitId.HasValue);
        Assert.True(consumedResult.CommitId.HasValue);
        Assert.True(produced.CommitId < consumedResult.CommitId);
        var productionCommit = Assert.Single(
            session.GetCommits(produced.CommitId.Value - 1, 8),
            commit => commit.CommitId == produced.CommitId.Value);
        Assert.Equal("QueueExecute", productionCommit.Transition);
        Assert.Equal(enqueued.ExecutionId, productionCommit.ExecutionId);
        Assert.Contains("QueueResultProduced", productionCommit.Facts);
        var consumptionCommit = Assert.Single(
            session.GetCommits(consumedResult.CommitId.Value - 1, 8),
            commit => commit.CommitId == consumedResult.CommitId.Value);
        Assert.Equal("QueueResultConsume", consumptionCommit.Transition);
        Assert.Equal(enqueued.ExecutionId, consumptionCommit.ExecutionId);
        Assert.Contains("QueueResultConsumed", consumptionCommit.Facts);
        var deliveredCursor = Assert.Single(events, item => item.Kind == "Delivered");
        Assert.Equal(deliveredCursor.ActionCount, deliveredCursor.ActionIndex);
        Assert.Equal("完成", deliveredCursor.ActionDescription);
        Assert.Equal("Succeeded", deliveredCursor.StepStatus);
        Assert.All(deliveredCursor.StepChecks!, check => Assert.True(check.Passed, check.FailureReason));
        var initialReservation = Assert.Single(locked.LiquidReservationChanges!);
        Assert.Equal(V3Zone.Resource, initialReservation.Zone);
        Assert.Equal(V3Liquid.Yin, initialReservation.Type);
        Assert.Equal(1, initialReservation.Reserved);
        Assert.Equal(0, initialReservation.Consumed);
        Assert.Equal(0, initialReservation.Released);
        Assert.Equal(1, initialReservation.Remaining);

        var gateReservationChanges = gate.LiquidReservationChanges!;
        Assert.Contains(gateReservationChanges, change =>
            change.Zone == V3Zone.Resource && change.Consumed == 1);
        Assert.Contains(gateReservationChanges, change =>
            change.Zone == V3Zone.Main && change.Reserved == 1);

        var operation = Assert.Single(events, item =>
            item.Kind == "OperationApplied" && item.LiquidReservationChanges is { Count: > 0 });
        var consumed = Assert.Single(operation.LiquidReservationChanges!);
        Assert.Equal(V3Zone.Main, consumed.Zone);
        Assert.Equal(V3Liquid.Yin, consumed.Type);
        Assert.Equal(1, consumed.Consumed);
        Assert.Equal(0, consumed.Remaining);

        var delivered = Assert.Single(events, item => item.Kind == "Delivered");
        Assert.Null(delivered.LiquidReservationChanges);
    }

    [Fact]
    public void AbortedExecutionRecordsReleaseOfUnusedLiquidReservation()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: new V3WorkbenchDefinition(
                JarCapacity: 8,
                LiquidCapacity: 8,
                MainShapes: ["圆"],
                ExtraShapes: ["方"],
                AcceptedLiquids: [V3Liquid.Yin],
                StoredLiquidType: V3Liquid.Yin,
                StoredLiquidCount: 0),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        Assert.True(session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 1).Accepted);
        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Yin)] = 1 });
        Assert.True(session.PreviewOrder(request).Feasible);

        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);
        Assert.True(session.AbortExecution(handle, "test cancellation").Accepted);

        var events = session.GetExecutionEvents(handle);
        var locked = Assert.Single(events, item => item.Kind == "Locked");
        Assert.Equal(1, Assert.Single(locked.LiquidReservationChanges!).Reserved);
        var aborted = Assert.Single(events, item => item.Kind == "Aborted");
        var released = Assert.Single(aborted.LiquidReservationChanges!);
        Assert.Equal(V3Zone.Resource, released.Zone);
        Assert.Equal(V3Liquid.Yin, released.Type);
        Assert.Equal(1, released.Released);
        Assert.Equal(0, released.Remaining);
        var snapshot = session.CaptureSnapshot();
        Assert.All(snapshot.Zones, zone => Assert.Equal(0, (zone.Reservations ?? Array.Empty<V3Reservation>())
            .Where(reservation => reservation.ExecutionId == aborted.ExecutionId)
            .Sum(reservation => reservation.Count)));
        Assert.All(snapshot.Workbenches, bench =>
        {
            Assert.Equal(0, bench.QueueCount);
            Assert.Equal(0, bench.PendingResultCount);
        });
    }

    [Fact]
    public void SessionRejectsCallsFromNonOwnerThread()
    {
        using var session = V3WorldSession.Create();
        var result = default(V3CommandResult);
        var thread = new Thread(() => result = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yin,
            1));
        thread.Start();
        thread.Join();

        Assert.Equal(V3ErrorCode.WrongThread, result.ErrorCode);
        Assert.Equal(0, session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Resource).StoredLiquidCount);
    }


    [Fact]
    public void ExistingWorkbenchOwnershipConflictMapsToRuleRejected()
    {
        using var session = V3WorldSession.Create();
        var workbenchId = session.CreateWorkbench(Workbench());

        Assert.True(session.AttachWorkbench(V3Zone.Main, workbenchId).Accepted);

        var result = session.AttachWorkbench(V3Zone.Secondary, workbenchId);

        Assert.False(result.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, result.ErrorCode);
        Assert.Equal("WorkbenchAlreadyOwned", result.DetailCode);
        var snapshot = session.CaptureSnapshot();
        Assert.Equal(workbenchId, snapshot.Zones.Single(zone => zone.Zone == V3Zone.Main).WorkbenchId);
        Assert.Null(snapshot.Zones.Single(zone => zone.Zone == V3Zone.Secondary).WorkbenchId);
    }

    [Fact]
    public void UnknownWorkbenchHandleMapsToNotFound()
    {
        using var session = V3WorldSession.Create();

        var result = session.AttachWorkbench(V3Zone.Main, V3WorkbenchId.New());

        Assert.False(result.Accepted);
        Assert.Equal(V3ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public void HostCanAbortExecutionAndReleaseWorkbenchForDetach()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));

        var started = session.StartOrder(
            new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out var handle);
        Assert.True(started.Accepted, started.Message);

        var aborted = session.AbortExecution(handle, "host cancelled");

        Assert.True(aborted.Accepted, aborted.Message);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.Equal(V3ExecutionState.Aborted, execution!.State);
        Assert.True(session.DetachWorkbench(V3Zone.Main).Accepted);
    }

    [Fact]
    public void AbortRejectsUnknownAndTerminalExecutionHandles()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));

        var missing = session.AbortExecution(V3ExecutionHandle.New(), "cancel");
        Assert.Equal(V3ErrorCode.NotFound, missing.ErrorCode);

        var started = session.StartOrder(
            new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out var handle);
        Assert.True(started.Accepted, started.Message);
        session.RunUntilIdle(32);

        var terminal = session.AbortExecution(handle, "too late");

        Assert.False(terminal.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, terminal.ErrorCode);
        Assert.Equal("ExecutionTerminal", terminal.DetailCode);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.Equal(V3ExecutionState.Delivered, execution!.State);
    }



    [Fact]
    public void StartOrderCommitFaultIsNotMisreportedAsInfeasible()
    {
        using var session = V3WorldSession.CreateWithCoreConfiguration(
            new V3WorldOptions(
                MainWorkbench: Workbench() with { StoredLiquidCount = 1 },
                InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]),
            world => world.RegisterCommitParticipant(new ThrowingExecutionLockParticipant()));

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Yin)] = 1
            });

        var started = session.StartOrder(request, out _);

        Assert.False(started.Accepted);
        Assert.Equal(V3ErrorCode.WorldFaulted, started.ErrorCode);
        Assert.Contains("ExecutionLock.Apply", started.Message);
        Assert.Contains("注入执行锁定提交参与者故障", started.Message);
        var snapshot = session.CaptureSnapshot();
        Assert.True(snapshot.IsFaulted);
        Assert.Empty(snapshot.Executions);

        var resource = snapshot.Zones.Single(zone => zone.Zone == V3Zone.Resource);
        var lockedJar = Assert.Single(resource.Jars);
        Assert.True(lockedJar.IsLocked);
        Assert.NotNull(lockedJar.LockedExecutionId);

        var main = snapshot.Zones.Single(zone => zone.Zone == V3Zone.Main);
        Assert.Equal(1, main.ReservedLiquidCount);
        var reservation = Assert.Single(main.Reservations!);
        Assert.Equal(lockedJar.LockedExecutionId, reservation.ExecutionId);
        Assert.Equal(1, reservation.Count);
    }



    [Fact]
    public void CommitFaultedSessionCanBeDisposedWithoutCompensatingTheFaultedWorld()
    {
        using var session = V3WorldSession.CreateWithCoreConfiguration(
            new V3WorldOptions(
                MainWorkbench: Workbench() with { StoredLiquidCount = 1 },
                InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]),
            world => world.RegisterCommitParticipant(new ThrowingExecutionLockParticipant()));

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Yin)] = 1
            });
        var started = session.StartOrder(request, out _);
        Assert.Equal(V3ErrorCode.WorldFaulted, started.ErrorCode);

        var faultedSnapshot = session.CaptureSnapshot();
        Assert.True(faultedSnapshot.IsFaulted);
        Assert.True(Assert.Single(faultedSnapshot.Zones.Single(zone => zone.Zone == V3Zone.Resource).Jars).IsLocked);
        Assert.Equal(1, faultedSnapshot.Zones.Single(zone => zone.Zone == V3Zone.Main).ReservedLiquidCount);

        session.Dispose();

        Assert.True(session.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => session.CaptureSnapshot());
    }

    [Fact]
    public void QueueResultConsumeCommitFaultMarksWaitingExecutionFaulted()
    {
        using var session = V3WorldSession.CreateWithCoreConfiguration(
            new V3WorldOptions(
                MainWorkbench: Workbench(),
                InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]),
            world => world.RegisterCommitParticipant(new ThrowingQueueResultConsumedParticipant()));

        var liquidAdded = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Main),
            V3Liquid.Yin,
            1);
        Assert.True(liquidAdded.Accepted, liquidAdded.Message);

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Yin)] = 1
            });
        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);

        var queued = false;
        for (var tick = 0; tick < 8; tick++)
        {
            queued = session.CaptureSnapshot().Workbenches.Single().QueueCount > 0;
            if (queued) break;
            session.AdvanceTick();
        }
        Assert.True(queued, "执行应先将 Fill 操作提交到工作台队列。");

        session.AdvanceTick();

        Assert.True(session.CaptureSnapshot().IsFaulted);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.Equal(V3ExecutionState.Faulted, execution!.State);
        Assert.Contains(session.GetExecutionEvents(handle), item => item.Kind == "Faulted");
    }

    [Fact]
    public void AbortCommitFaultIsReportedAsWorldFaultedInsteadOfSuccess()
    {
        using var session = V3WorldSession.CreateWithCoreConfiguration(
            new V3WorldOptions(
                MainWorkbench: Workbench(),
                InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]),
            world => world.RegisterCommitParticipant(new ThrowingQueueCancellationParticipant()));

        var liquidAdded = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Main),
            V3Liquid.Yin,
            1);
        Assert.True(liquidAdded.Accepted, liquidAdded.Message);

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Yin)] = 1
            });
        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);

        var queued = false;
        for (var tick = 0; tick < 8; tick++)
        {
            queued = session.CaptureSnapshot().Workbenches.Single().QueueCount > 0;
            if (queued) break;
            session.AdvanceTick();
        }
        Assert.True(queued, "执行应先将 Fill 操作提交到工作台队列。");

        var beforeAbort = session.CaptureSnapshot();
        var mainBeforeAbort = beforeAbort.Zones.Single(zone => zone.Zone == V3Zone.Main);
        Assert.Equal(1, mainBeforeAbort.StoredLiquidCount);
        Assert.Equal(1, mainBeforeAbort.ReservedLiquidCount);

        var aborted = session.AbortExecution(handle, "faulted abort");

        Assert.False(aborted.Accepted);
        Assert.Equal(V3ErrorCode.WorldFaulted, aborted.ErrorCode);
        Assert.True(session.CaptureSnapshot().IsFaulted);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.Equal(V3ExecutionState.Faulted, execution!.State);
        var faultedEvent = Assert.Single(session.GetExecutionEvents(handle), item => item.Kind == "Faulted");
        var queueCancellation = Assert.Single(faultedEvent.QueueCancellationChanges!);
        Assert.Equal("主工作台区", queueCancellation.Zone);
        Assert.Equal(1, queueCancellation.CancelledEntries);
        Assert.Equal(0, queueCancellation.DiscardedResults);

        var releasedReservation = Assert.Single(faultedEvent.LiquidReservationChanges!);
        Assert.Equal(V3Zone.Main, releasedReservation.Zone);
        Assert.Equal(V3Liquid.Yin, releasedReservation.Type);
        Assert.Equal(0, releasedReservation.Reserved);
        Assert.Equal(0, releasedReservation.Consumed);
        Assert.Equal(1, releasedReservation.Released);
        Assert.Equal(0, releasedReservation.Remaining);

        var faultedSnapshot = session.CaptureSnapshot();
        var mainAfterAbort = faultedSnapshot.Zones.Single(zone => zone.Zone == V3Zone.Main);
        Assert.Equal(1, mainAfterAbort.StoredLiquidCount);
        Assert.Equal(0, mainAfterAbort.ReservedLiquidCount);
        Assert.Empty(mainAfterAbort.Reservations!);
        Assert.All(faultedSnapshot.Zones, zone => Assert.Equal(0, zone.ReservedLiquidCount));
        Assert.Equal(0, faultedSnapshot.Workbenches.Single().QueueCount);
    }

    [Fact]
    public void AbortRejectsBlankReason()
    {
        using var session = V3WorldSession.Create();

        var result = session.AbortExecution(V3ExecutionHandle.New(), " ");

        Assert.Equal(V3ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public void RuntimeOnlyWorkbenchCreationAdvancesSessionRevisionWithoutWorldCommit()
    {
        using var session = V3WorldSession.Create();
        var before = session.CaptureSnapshot();

        var id = session.CreateWorkbench(Workbench());
        var after = session.CaptureSnapshot();

        Assert.NotEqual(Guid.Empty, id.Value);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision + 1, after.SessionRevision);
        Assert.Single(after.Workbenches);
    }

    [Fact]
    public void StateChangedCarriesMonotonicSessionRevision()
    {
        using var session = V3WorldSession.Create();
        var observed = new List<V3StateChangedEventArgs>();
        session.StateChanged += (_, args) => observed.Add(args);

        var add = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _);
        Assert.True(add.Accepted, add.Message);
        session.AdvanceTick();

        Assert.Equal(2, observed.Count);
        Assert.Equal(1, observed[0].SessionRevision);
        Assert.Equal(2, observed[1].SessionRevision);
        Assert.Equal(session.CaptureSnapshot().SessionRevision, observed[^1].SessionRevision);
        Assert.Equal(observed[0].WorldId, observed[1].WorldId);
    }

    [Fact]
    public void StateChangedCoversSuccessfulHostMutationsAndSkipsRejectedCommands()
    {
        using var session = V3WorldSession.Create();
        var observed = new List<V3StateChangedEventArgs>();
        session.StateChanged += (_, args) => observed.Add(args);

        var workbenchId = session.CreateWorkbench(Workbench());
        Assert.True(session.AttachWorkbench(V3Zone.Main, workbenchId).Accepted);

        var add = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out var jarId);
        Assert.True(add.Accepted, add.Message);
        Assert.True(session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            jarId).Accepted);

        Assert.True(session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 1).Accepted);
        Assert.True(session.TransferLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            V3Liquid.Yin).Accepted);
        Assert.True(session.RemoveLiquid(V3ResourceAddress.InWorkbench(workbenchId), 1).Accepted);

        Assert.True(session.TransferJar(
            V3ResourceAddress.InWorkbench(workbenchId),
            V3ResourceAddress.InZone(V3Zone.Resource),
            jarId).Accepted);
        Assert.True(session.RemoveJar(V3ResourceAddress.InZone(V3Zone.Resource), jarId).Accepted);

        Assert.True(session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _).Accepted);
        var started = session.StartOrder(
            new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out var executionHandle);
        Assert.True(started.Accepted, started.Message);
        Assert.True(session.AbortExecution(executionHandle, "host cancelled").Accepted);
        Assert.True(session.DetachWorkbench(V3Zone.Main).Accepted);

        session.AdvanceTick();
        session.AdvanceTicks(2);
        session.RunUntilIdle(32);

        var countBeforeRejectedCommands = observed.Count;
        Assert.Equal(V3ErrorCode.NotFound,
            session.RemoveJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarId(Guid.NewGuid())).ErrorCode);
        Assert.Equal(V3ErrorCode.InvalidArgument,
            session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Empty, 1).ErrorCode);
        Assert.Equal(countBeforeRejectedCommands, observed.Count);

        var expectedReasons = new[]
        {
            "workbench-created",
            "workbench-attached",
            "jar-added",
            "jar-transferred",
            "liquid-added",
            "liquid-transferred",
            "liquid-removed",
            "jar-transferred",
            "jar-removed",
            "jar-added",
            "order-started",
            "execution-aborted",
            "workbench-detached",
            "scheduler-tick",
            "scheduler-tick",
            "scheduler-tick",
            "scheduler-run",
        };
        Assert.Equal(expectedReasons, observed.Select(item => item.Reason));
        Assert.Equal(
            Enumerable.Range(1, expectedReasons.Length).Select(value => (long)value),
            observed.Select(item => item.SessionRevision));
        Assert.Equal(session.CaptureSnapshot().SessionRevision, observed[^1].SessionRevision);
    }

    [Fact]
    public void ExecutionHandleRegistryRollsBackWhenReverseIdentityIsAlreadyRegistered()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 });
        Assert.True(session.StartOrder(request, out var existingHandle).Accepted);

        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var identityField = typeof(V3WorldSession).GetField("_identities", flags);
        Assert.NotNull(identityField);
        var registry = Assert.IsType<V3SessionIdentityRegistry>(identityField!.GetValue(session));
        var executionsField = typeof(V3SessionIdentityRegistry).GetField("_executions", flags);
        var handlesField = typeof(V3SessionIdentityRegistry).GetField("_executionHandles", flags);
        Assert.NotNull(executionsField);
        Assert.NotNull(handlesField);
        var executions = Assert.IsAssignableFrom<System.Collections.IDictionary>(executionsField!.GetValue(registry));
        var handles = Assert.IsAssignableFrom<System.Collections.IDictionary>(handlesField!.GetValue(registry));
        var execution = Assert.IsAssignableFrom<JarSystem.V3.Core.Solving.Execution>(executions[existingHandle]);
        var duplicateHandle = V3ExecutionHandle.New();

        Assert.Throws<ArgumentException>(() => registry.RegisterExecution(duplicateHandle, execution));

        Assert.False(executions.Contains(duplicateHandle));
        Assert.Equal(existingHandle, handles[execution]);
    }

    [Fact]
    public void RemovingJarInvalidatesItsSessionHandle()
    {
        using var session = V3WorldSession.Create();

        var added = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out var removedId);
        Assert.True(added.Accepted, added.Message);

        var removed = session.RemoveJar(V3ResourceAddress.InZone(V3Zone.Resource), removedId);
        Assert.True(removed.Accepted, removed.Message);
        Assert.Empty(session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Resource).Jars);

        var reverseIndex = GetIdentityIndex(session, "_jarIds");
        Assert.Empty(reverseIndex.Keys.Cast<object>());

        var repeatedRemove = session.RemoveJar(V3ResourceAddress.InZone(V3Zone.Resource), removedId);
        Assert.Equal(V3ErrorCode.NotFound, repeatedRemove.ErrorCode);

        var addedAgain = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out var newId);
        Assert.True(addedAgain.Accepted, addedAgain.Message);
        Assert.NotEqual(removedId, newId);
    }


    [Fact]
    public void ReadingExecutionHistoryDoesNotReRegisterRemovedJarIdentity()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Empty)] = 1
            });

        var preview = session.PreviewOrder(request);
        Assert.True(preview.Feasible, preview.Message);
        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, $"StartOrder failed: {started.Message}; preview: {preview.Message}");
        Assert.True(session.AbortExecution(handle, "history projection test").Accepted);

        var beforeRemoval = session.GetExecutionEvents(handle);
        var lockedEvent = Assert.Single(beforeRemoval, item => item.Kind == "Locked");
        var trackedJar = Assert.Single(lockedEvent.Jars!);
        var zone = session.CaptureSnapshot().Zones.Single(item =>
            item.Jars.Any(jar => jar.Id == trackedJar.Id)).Zone;
        Assert.True(session.RemoveJar(V3ResourceAddress.InZone(zone), trackedJar.Id).Accepted);

        var reverseIndex = GetIdentityIndex(session, "_jarIds");
        var activeIndex = GetIdentityIndex(session, "_jars");
        Assert.Empty(reverseIndex.Keys.Cast<object>());
        Assert.Empty(activeIndex.Keys.Cast<object>());

        var historicalEvents = session.GetExecutionEvents(handle);
        var historicalLockedJar = Assert.Single(
            Assert.Single(historicalEvents, item => item.Kind == "Locked").Jars!);

        Assert.Equal(trackedJar.Id, historicalLockedJar.Id);
        Assert.Empty(reverseIndex.Keys.Cast<object>());
        Assert.Empty(activeIndex.Keys.Cast<object>());
    }

    [Fact]
    public void InvalidLiquidEnumIsRejectedAsInvalidArgumentByAddAndTransfer()
    {
        using var session = V3WorldSession.Create();
        var before = session.CaptureSnapshot();
        var invalid = (V3Liquid)999;

        var add = session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), invalid, 1);
        var transfer = session.TransferLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InZone(V3Zone.Resource),
            invalid);

        Assert.Equal(V3ErrorCode.InvalidArgument, add.ErrorCode);
        Assert.Equal(V3ErrorCode.InvalidArgument, transfer.ErrorCode);
        var after = session.CaptureSnapshot();
        var beforeResource = before.Zones.Single(zone => zone.Zone == V3Zone.Resource);
        var afterResource = after.Zones.Single(zone => zone.Zone == V3Zone.Resource);
        Assert.Equal(beforeResource.StoredLiquidType, afterResource.StoredLiquidType);
        Assert.Equal(beforeResource.StoredLiquidCount, afterResource.StoredLiquidCount);
        Assert.Equal(beforeResource.LiquidStocks, afterResource.LiquidStocks);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
    }

    [Fact]
    public void DisposedSessionRejectsFurtherCommands()
    {
        var session = V3WorldSession.Create();
        session.Dispose();

        var result = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yin,
            1);

        Assert.Equal(V3ErrorCode.Disposed, result.ErrorCode);
    }


    [Fact]
    public void DeliveryRemovesJarFromActiveIdentityIndexesButKeepsHistoryProjection()
    {
        var identity = Guid.NewGuid();
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars:
            [
                new V3InitialJar(
                    V3Zone.Resource,
                    new V3JarType("圆", V3Liquid.Empty),
                    identity),
            ]));

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Empty)] = 1
            });
        var started = session.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);
        session.RunUntilIdle(32);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.Equal(V3ExecutionState.Delivered, execution!.State);
        var deliveredSnapshot = session.CaptureSnapshot();
        Assert.All(deliveredSnapshot.Workbenches, bench =>
        {
            Assert.Equal(0, bench.QueueCount);
            Assert.Equal(0, bench.PendingResultCount);
        });

        var delivered = Assert.Single(
            session.GetExecutionEvents(handle),
            item => item.Kind == "Delivered");
        var deliveredJar = Assert.Single(delivered.DeliveredJars!);
        Assert.Equal(new V3JarId(identity), deliveredJar.Id);

        var activeIndex = GetIdentityIndex(session, "_jars");
        var reverseIndex = GetIdentityIndex(session, "_jarIds");
        Assert.False(activeIndex.Contains(new V3JarId(identity)));
        Assert.DoesNotContain(new V3JarId(identity), reverseIndex.Values.Cast<V3JarId>());

        var added = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out var newId);
        Assert.True(added.Accepted, added.Message);
        Assert.NotEqual(new V3JarId(identity), newId);
    }

    [Fact]
    public void ExecutionEventProjectionPreservesJarIdentityAcrossLockMoveAndDelivery()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));

        var started = session.StartOrder(
            new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out var handle);
        Assert.True(started.Accepted, started.Message);
        session.RunUntilIdle(32);

        var events = session.GetExecutionEvents(handle);
        var locked = Assert.Single(events, item => item.Kind == "Locked");
        var moved = Assert.Single(events, item => item.JarMoves is { Count: > 0 } && item.FromZone == "资源区");
        var delivered = Assert.Single(events, item => item.Kind == "Delivered");
        var gate = Assert.Single(events, item => item.Kind == "GateOpened" && item.FromZone == "资源区");

        var lockedJar = Assert.Single(locked.Jars!);
        var lockChange = Assert.Single(locked.JarLockChanges!);
        Assert.Equal(lockedJar.Id, lockChange.Id);
        Assert.Equal("资源区", lockChange.Zone);
        Assert.Null(lockChange.PreviousExecutionId);
        Assert.Equal(locked.ExecutionId, lockChange.ExecutionId);
        var move = Assert.Single(moved.JarMoves!);
        var deliveredJar = Assert.Single(delivered.DeliveredJars!);
        var deliveredLockChange = Assert.Single(delivered.JarLockChanges!);
        Assert.True(locked.CommitId.HasValue);
        Assert.True(gate.CommitId.HasValue);
        Assert.True(delivered.CommitId.HasValue);
        Assert.True(locked.CommitId < gate.CommitId);
        Assert.True(gate.CommitId < delivered.CommitId);
        Assert.Equal(session.CaptureSnapshot().Id, locked.WorldId);
        Assert.Equal(locked.WorldId, gate.WorldId);
        Assert.Equal(gate.WorldId, delivered.WorldId);
        Assert.Equal(deliveredJar.Id, deliveredLockChange.Id);
        Assert.Equal("订单区", deliveredLockChange.Zone);
        Assert.Equal(locked.ExecutionId, deliveredLockChange.PreviousExecutionId);
        Assert.Null(deliveredLockChange.ExecutionId);

        Assert.Equal(lockedJar.Id, move.Id);
        Assert.Equal(move.Id, deliveredJar.Id);
        Assert.Equal("资源区", move.FromZone);
        Assert.Equal("主工作台区", move.ToZone);
        Assert.Equal(0, move.SourceIndex);
        Assert.Equal(0, move.TargetIndex);
        Assert.Equal("圆", lockedJar.Shape);
        Assert.Equal(V3Liquid.Empty, deliveredJar.Liquid);

        Assert.NotNull(gate.LiquidMove);
        Assert.Equal(gate.LiquidCount, gate.LiquidMove!.Moved);
        Assert.Equal(0, gate.LiquidMove.Remaining);
        Assert.Equal(gate.JarCount, gate.JarTransfer!.Moved);
        Assert.Equal(1, gate.JarTransfer.Requested);
        Assert.Equal(0, gate.JarTransfer.Remaining);
    }

    private static System.Collections.IDictionary GetIdentityIndex(V3WorldSession session, string fieldName)
    {
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var identityField = typeof(V3WorldSession).GetField("_identities", flags);
        Assert.NotNull(identityField);
        var registry = identityField!.GetValue(session);
        Assert.NotNull(registry);
        var indexField = registry!.GetType().GetField(fieldName, flags);
        Assert.NotNull(indexField);
        return Assert.IsAssignableFrom<System.Collections.IDictionary>(indexField!.GetValue(registry));
    }
}

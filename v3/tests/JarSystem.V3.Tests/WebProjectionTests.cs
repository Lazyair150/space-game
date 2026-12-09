using JarSystem.V3.Contracts;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Runtime;
using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// The browser host is an adapter over V3 Runtime, not a second Core projection.
/// These tests assert the Runtime boundary and the owner-thread dispatch contract.
/// </summary>
public sealed class WebProjectionTests
{

    private sealed class ToggleExecutionLockFaultParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (facts.Any(fact => fact is ExecutionBoundFact))
                throw new InvalidOperationException("注入 Dispatcher 故障世界替换测试。");
        }
    }


    private sealed class CorruptJarTypeOnExecutionLockParticipant : ICommitParticipant
    {
        private readonly World _world;

        public CorruptJarTypeOnExecutionLockParticipant(World world) => _world = world;

        public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (!facts.Any(fact => fact is ExecutionBoundFact))
                return;

            var jar = _world.Resource.Jars.Single();
            jar.Type = new JarType(new JarTypeId(999), jar.Type.Liquid);
        }
    }

    private static V3WorldOptions FaultedWorldOptions() => new(
        MainWorkbench: new V3WorkbenchDefinition(
            JarCapacity: 8,
            LiquidCapacity: 8,
            MainShapes: ["圆"],
            ExtraShapes: [],
            AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
            StoredLiquidType: V3Liquid.Yin,
            StoredLiquidCount: 1),
        InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]);

    [Fact]
    public void HostSnapshotExposesFixedTopologyAndWorkbenchIdentitySeparately()
    {
        using var host = new V3SessionDispatcher();
        var snapshot = host.Invoke(session => session.CaptureSnapshot());

        Assert.Equal(4, snapshot.Zones.Count);
        Assert.Equal(2, snapshot.Workbenches.Count);
        Assert.Contains(snapshot.Workbenches, workbench => workbench.InstalledAt == V3Zone.Main);
        Assert.Contains(snapshot.Workbenches, workbench => workbench.InstalledAt == V3Zone.Secondary);
        Assert.Equal(snapshot.Version, host.Invoke(session => session.CaptureSnapshot().Version));
    }

    [Fact]
    public async Task ConcurrentHttpStyleCallsAreSerializedOnTheSessionOwnerThread()
    {
        using var host = new V3SessionDispatcher();

        var reads = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(
            () => host.Invoke(session => session.CaptureSnapshot().Id))));

        Assert.All(reads, id => Assert.Equal(reads[0], id));
    }

    [Fact]
    public void DispatcherDisposeFromOwnerThreadFailsFastInsteadOfDeadlocking()
    {
        using var host = new V3SessionDispatcher();

        var exception = host.Invoke(_ => Record.Exception(host.Dispose));

        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public async Task ConcurrentInvokeAndDisposeNeverRaceQueueCompletion()
    {
        var host = new V3SessionDispatcher();
        using var start = new ManualResetEventSlim(false);
        var calls = Enumerable.Range(0, 48).Select(_ => Task.Run(() =>
        {
            start.Wait();
            try
            {
                host.Invoke(session => session.CaptureSnapshot().Id);
                return (Exception?)null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        })).ToArray();
        var disposals = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            start.Wait();
            host.Dispose();
            var ownerThread = (Thread)typeof(V3SessionDispatcher)
                .GetField("_ownerThread", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(host)!;
            Assert.False(ownerThread.IsAlive);
        })).ToArray();

        start.Set();
        var cancellationToken = TestContext.Current.CancellationToken;
        await Task.WhenAll(disposals).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        var outcomes = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        Assert.All(outcomes, exception =>
        {
            if (exception is not null)
                Assert.IsType<ObjectDisposedException>(exception);
        });
        host.Dispose();
    }

    [Fact]
    public void ExecutionObservationCapturesWorldAndEventsInsideOneOwnerThreadCall()
    {
        using var host = new V3SessionDispatcher();

        var observation = host.Invoke(session =>
        {
            var added = session.AddJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                new V3JarType("圆", V3Liquid.Empty),
                out var jarId);
            Assert.True(added.Accepted, added.Message);

            var started = session.StartOrder(
                new V3OrderRequest(
                    V3OrderType.A,
                    new Dictionary<V3JarType, int>
                    {
                        [new V3JarType("圆", V3Liquid.Empty)] = 1
                    }),
                out var handle);
            Assert.True(started.Accepted, started.Message);

            var world = session.CaptureSnapshot();
            var events = session.GetExecutionEvents(handle);
            return (world, handle, jarId, events);
        });

        Assert.Contains(observation.world.Executions, item => item.Handle == observation.handle);
        var jar = Assert.Single(
            observation.world.Zones.SelectMany(zone => zone.Jars),
            item => item.Id == observation.jarId);
        Assert.Equal(observation.handle, jar.LockedBy);
        Assert.Contains(observation.events, item =>
            item.Kind == "Locked" && item.Jars?.Any(participant => participant.Id == observation.jarId) == true);
    }

    [Fact]
    public void FailedWorldRecreationKeepsThePublishedSessionAndSupplyPair()
    {
        using var host = new V3SessionDispatcher();
        var before = host.InvokeSupply((session, supply) =>
            (WorldId: session.CaptureSnapshot().Id, Supply: supply));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            host.RecreateWorld(new V3WorldOptions(InitialResourceLiquidCount: -1)));

        var after = host.InvokeSupply((session, supply) =>
            (WorldId: session.CaptureSnapshot().Id, Supply: supply));

        Assert.Equal(before.WorldId, after.WorldId);
        Assert.Same(before.Supply, after.Supply);
    }

    [Fact]
    public void FailedWorldRecreationAfterPartialBootstrapKeepsPublishedSessionAndSupplyPair()
    {
        using var host = new V3SessionDispatcher();
        var before = host.InvokeSupply((session, supply) =>
            (Snapshot: session.CaptureSnapshot(), Supply: supply));

        var invalidCandidate = new V3WorldOptions(
            InitialResourceLiquidType: V3Liquid.Yang,
            InitialResourceLiquidCount: 2,
            InitialJars:
            [
                new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)),
                new V3InitialJar(V3Zone.Resource, new V3JarType("未注册形状", V3Liquid.Empty)),
            ]);

        Assert.Throws<ArgumentException>(() => host.RecreateWorld(invalidCandidate));

        var after = host.InvokeSupply((session, supply) =>
            (Snapshot: session.CaptureSnapshot(), Supply: supply));
        Assert.Equal(before.Snapshot.Id, after.Snapshot.Id);
        Assert.Equal(before.Snapshot.Version, after.Snapshot.Version);
        Assert.Equal(before.Snapshot.SessionRevision, after.Snapshot.SessionRevision);
        Assert.Same(before.Supply, after.Supply);
        Assert.Equal(
            before.Snapshot.Zones.Select(zone =>
                (zone.Zone, zone.Version, zone.StoredLiquidType, zone.StoredLiquidCount, zone.ReservedLiquidCount, JarCount: zone.Jars.Count)),
            after.Snapshot.Zones.Select(zone =>
                (zone.Zone, zone.Version, zone.StoredLiquidType, zone.StoredLiquidCount, zone.ReservedLiquidCount, JarCount: zone.Jars.Count)));
    }

    [Fact]
    public void RecreateWorldDuringStateChangedIsRejectedBeforePublishingReplacement()
    {
        using var host = new V3SessionDispatcher();
        var before = host.InvokeSupply((session, supply) =>
            (WorldId: session.CaptureSnapshot().Id, Supply: supply));
        Exception? reentryFailure = null;

        host.Invoke(session =>
        {
            session.StateChanged += (_, _) =>
                reentryFailure = Record.Exception(() => host.RecreateWorld(new V3WorldOptions()));

            var changed = session.AddLiquid(
                V3ResourceAddress.InZone(V3Zone.Resource),
                V3Liquid.Yang,
                1);
            Assert.True(changed.Accepted, changed.Message);
            return true;
        });

        Assert.IsType<InvalidOperationException>(reentryFailure);
        var after = host.InvokeSupply((session, supply) =>
            (WorldId: session.CaptureSnapshot().Id, Supply: supply));
        Assert.Equal(before.WorldId, after.WorldId);
        Assert.Same(before.Supply, after.Supply);
    }


    [Fact]
    public void RecreateWorldReplacesFaultedSessionAndDisposesItWithoutCompensation()
    {
        var options = FaultedWorldOptions();
        var participant = new ToggleExecutionLockFaultParticipant();
        V3WorldSession Factory(V3WorldOptions configured) =>
            V3WorldSession.CreateWithCoreConfiguration(
                configured,
                world => world.RegisterCommitParticipant(participant));

        using var host = new V3SessionDispatcher(options, Factory);
        var before = host.InvokeSupply((session, supply) =>
        {
            var started = session.StartOrder(
                new V3OrderRequest(
                    V3OrderType.A,
                    new Dictionary<V3JarType, int>
                    {
                        [new V3JarType("圆", V3Liquid.Yin)] = 1
                    }),
                out _);
            Assert.Equal(V3ErrorCode.WorldFaulted, started.ErrorCode);

            var snapshot = session.CaptureSnapshot();
            Assert.True(snapshot.IsFaulted);
            var lockedJar = Assert.Single(snapshot.Zones
                .Single(zone => zone.Zone == V3Zone.Resource).Jars);
            Assert.True(lockedJar.IsLocked);
            Assert.Equal(1, snapshot.Zones.Single(zone => zone.Zone == V3Zone.Main).ReservedLiquidCount);
            return (Session: session, Supply: supply, Snapshot: snapshot);
        });

        var recreated = Assert.IsType<V3WorldSnapshot>(host.RecreateWorld(options));
        var after = host.InvokeSupply((session, supply) =>
            (Session: session, Supply: supply, Snapshot: session.CaptureSnapshot()));

        Assert.True(before.Session.IsDisposed);
        Assert.NotSame(before.Session, after.Session);
        Assert.NotSame(before.Supply, after.Supply);
        Assert.NotEqual(before.Snapshot.Id, after.Snapshot.Id);
        Assert.Equal(recreated.Id, after.Snapshot.Id);
        Assert.False(after.Snapshot.IsFaulted);
        Assert.Empty(after.Snapshot.Executions);

        // The diagnostic snapshot captured before disposal still describes the old,
        // faulted World; replacement does not attempt to repair or replay that World.
        Assert.True(before.Snapshot.IsFaulted);
        Assert.True(Assert.Single(before.Snapshot.Zones
            .Single(zone => zone.Zone == V3Zone.Resource).Jars).IsLocked);
        Assert.Equal(1, before.Snapshot.Zones.Single(zone => zone.Zone == V3Zone.Main).ReservedLiquidCount);
    }


    [Fact]
    public void RuntimeCommitProjectionFailureStillPublishesCommitRecordAndFaultsSession()
    {
        World? coreWorld = null;
        var options = new V3WorldOptions(
            MainWorkbench: new V3WorkbenchDefinition(
                JarCapacity: 8,
                LiquidCapacity: 8,
                MainShapes: ["圆"],
                ExtraShapes: [],
                AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
                StoredLiquidType: V3Liquid.Yin,
                StoredLiquidCount: 1),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]);
        using var session = V3WorldSession.CreateWithCoreConfiguration(options, world =>
        {
            coreWorld = world;
            world.RegisterCommitParticipant(new CorruptJarTypeOnExecutionLockParticipant(world));
        });

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 });
        var started = session.StartOrder(request, out _);

        Assert.True(started.Accepted, started.Message);
        Assert.NotNull(coreWorld);
        Assert.Empty(coreWorld.CommitObserverErrors);
        var expectedCommitId = coreWorld.LastCommit!.Identity.CommitId.Value;

        var commit = Assert.Single(session.GetCommits());
        Assert.Equal("ExecutionLock", commit.Transition);
        Assert.Equal(expectedCommitId, commit.CommitId);
        Assert.True(commit.SnapshotCaptureFailed);
        Assert.Null(commit.Zones);
        Assert.Equal(expectedCommitId, session.LastCommitId);
        Assert.Contains(session.ObserverErrors,
            error => error.Contains($"Commit {expectedCommitId}", StringComparison.Ordinal));

        var laterWrite = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _);
        Assert.Equal(V3ErrorCode.WorldFaulted, laterWrite.ErrorCode);
    }

    [Fact]
    public void ResourceMutationUsesRuntimeAndProducesCommitObservation()
    {
        using var host = new V3SessionDispatcher();
        var identity = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var outcome = host.Invoke(session =>
        {
            var result = session.AddJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                new V3JarType("圆", V3Liquid.Empty),
                identity,
                out var jarId);
            return (result, jarId, snapshot: session.CaptureSnapshot(), commits: session.GetCommits());
        });

        Assert.True(outcome.result.Accepted);
        Assert.Equal(identity, outcome.jarId.Value);
        var jar = Assert.Single(outcome.snapshot.Zones
            .Single(zone => zone.Zone == V3Zone.Resource)
            .Jars);
        Assert.Equal(outcome.jarId, jar.Id);
        Assert.Contains(outcome.commits, commit => commit.CommitId > 0);
    }

    [Fact]
    public void OrderPreviewIsReadOnlyAndCarriesWorldAndSessionVersions()
    {
        using var host = new V3SessionDispatcher();

        var outcome = host.Invoke(session =>
        {
            var before = session.CaptureSnapshot();
            var preview = session.PreviewOrder(new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int>
                {
                    [new V3JarType("圆", V3Liquid.Empty)] = 1
                }));
            var after = session.CaptureSnapshot();
            return (before, preview, after);
        });

        Assert.Equal(outcome.before.Version, outcome.after.Version);
        Assert.Equal(outcome.before.SessionRevision, outcome.after.SessionRevision);
        Assert.Equal(outcome.after.Version, outcome.preview.WorldVersion);
        Assert.Equal(outcome.after.SessionRevision, outcome.preview.SessionRevision);
    }
}

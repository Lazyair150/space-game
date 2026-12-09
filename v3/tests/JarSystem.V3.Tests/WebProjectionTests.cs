using JarSystem.V3.Contracts;
using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// The browser host is an adapter over V3 Runtime, not a second Core projection.
/// These tests assert the Runtime boundary and the owner-thread dispatch contract.
/// </summary>
public sealed class WebProjectionTests
{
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

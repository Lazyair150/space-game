using System;
using System.Collections.Generic;
using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorldCommitObservationTests
{
    private sealed class ProbeObserver : IWorldCommitObserver
    {
        private readonly bool _wantsSnapshot;
        private readonly Action<CommitInfo, WorldResourceSnapshot?>? _onCommitted;

        public ProbeObserver(
            bool wantsSnapshot = true,
            Action<CommitInfo, WorldResourceSnapshot?>? onCommitted = null)
        {
            _wantsSnapshot = wantsSnapshot;
            _onCommitted = onCommitted;
        }

        public int Calls { get; private set; }

        public CommitInfo? LastCommit { get; private set; }

        public WorldResourceSnapshot? LastSnapshot { get; private set; }

        public bool WantsSnapshot => _wantsSnapshot;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot)
        {
            Calls++;
            LastCommit = commit;
            LastSnapshot = snapshot;
            _onCommitted?.Invoke(commit, snapshot);
        }
    }

    private sealed class ThrowingWantsSnapshotObserver : IWorldCommitObserver
    {
        public int Calls { get; private set; }

        public bool WantsSnapshot => throw new InvalidOperationException("wants");

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) => Calls++;
    }

    private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary());

    private static WorldCommandResult AddToResource(World world, Jar jar) =>
        world.RunTransition(TransitionKind.JarAdd, null, scope =>
        {
            world.Resource.AddJar(jar, scope);
            return WorldCommandResult.Success();
        });

    [Fact]
    public void ObserverSeesCommittedVersionAndChangedZonesAfterPublish()
    {
        var world = CreateWorld();
        var observer = new ProbeObserver();
        world.RegisterCommitObserver(observer);

        var result = AddToResource(world, TestData.Jar("圆"));

        Assert.True(result);
        Assert.Equal(1, observer.Calls);
        Assert.NotNull(observer.LastCommit);
        Assert.Equal(TransitionKind.JarAdd, observer.LastCommit!.Kind);
        Assert.Equal(world.Version, observer.LastCommit.WorldVersion);
        Assert.Equal(0, Assert.Single(observer.LastCommit.ChangedZones).ZoneIndex);
        Assert.Equal(world.ZoneVersion(world.Resource), observer.LastCommit.ChangedZones[0].ZoneVersion);
        Assert.NotNull(observer.LastSnapshot);
        Assert.Equal(world.Version, observer.LastSnapshot!.WorldVersion);
        Assert.Equal(world.ZoneVersion(world.Resource), observer.LastSnapshot.Zones[0].ZoneVersion);
        Assert.Single(observer.LastSnapshot.Zones[0].Jars);
    }

    [Fact]
    public void SnapshotAndChangedZoneCarryWorkbenchIdentityAndGeneration()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var world = new World(main, TestData.Secondary());
        var jar = TestData.Jar("圆");
        Assert.True(world.BootstrapAddJar(world.Resource, jar).Accepted);
        Assert.True(world.Seal().Accepted);
        var observer = new ProbeObserver();
        world.RegisterCommitObserver(observer);

        var result = world.TryTransferJar(
            ResourceRef.FromZone(world.Resource),
            ResourceRef.FromWorkbench(main.Id),
            jar);

        Assert.True(result.Accepted);
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));
        var changedMain = Assert.Single(observer.LastCommit!.ChangedZones, zone => zone.ZoneIndex == 1);
        Assert.Equal(main.Id, changedMain.WorkbenchId);
        Assert.Equal(world.Main.Generation, changedMain.SlotGeneration);
        Assert.Equal(main.Id, observer.LastSnapshot!.Zones[1].Workbench!.WorkbenchId);
    }

    [Fact]
    public void DetachedZoneObservationReportsEmptySlotWhileFactRetainsDetachedIdentity()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        Assert.True(world.Seal().Accepted);
        var main = world.Main.Workbench!;
        var observer = new ProbeObserver();
        world.RegisterCommitObserver(observer);

        var result = world.TryDetachWorkbench(world.Main);

        Assert.True(result.Accepted);
        var changed = Assert.Single(observer.LastCommit!.ChangedZones);
        Assert.Equal(1, changed.ZoneIndex);
        Assert.Null(changed.WorkbenchId);
        Assert.Equal(world.Main.Generation, changed.SlotGeneration);
        var fact = Assert.IsType<WorkbenchDetachedFact>(
            Assert.Single(observer.LastCommit.Facts!, item => item is WorkbenchDetachedFact));
        Assert.Equal(main.Id, fact.WorkbenchId);
        Assert.Null(observer.LastSnapshot!.Zones[1].Workbench);
    }

    [Fact]
    public void RejectedTransitionDoesNotNotifyObservers()
    {
        var world = CreateWorld();
        var observer = new ProbeObserver();
        world.RegisterCommitObserver(observer);

        var result = world.RunTransition(TransitionKind.JarAdd, null, _ =>
            WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "拒绝"));

        Assert.False(result);
        Assert.Equal(0, observer.Calls);
        Assert.Equal(0, world.Version);
    }

    [Fact]
    public void ObserverExceptionIsIsolatedAndLaterObserversStillRun()
    {
        var world = CreateWorld();
        var throwing = new ProbeObserver(onCommitted: (_, _) => throw new InvalidOperationException("boom"));
        var after = new ProbeObserver();
        world.RegisterCommitObserver(throwing);
        world.RegisterCommitObserver(after);

        var result = AddToResource(world, TestData.Jar("圆"));

        Assert.True(result);
        Assert.Equal(1, throwing.Calls);
        Assert.Equal(1, after.Calls);
        Assert.Contains(world.CommitObserverErrors, error => error.Contains("boom", StringComparison.Ordinal));
    }

    [Fact]
    public void ObserverWhoseWantsSnapshotThrowsIsSkippedAndRecorded()
    {
        var world = CreateWorld();
        var observer = new ThrowingWantsSnapshotObserver();
        world.RegisterCommitObserver(observer);

        Assert.True(AddToResource(world, TestData.Jar("圆")));

        Assert.Equal(0, observer.Calls);
        Assert.Contains(world.CommitObserverErrors, error => error.Contains("wants", StringComparison.Ordinal));
    }

    [Fact]
    public void ObserverCannotReenterWorldOrMutateSnapshot()
    {
        var world = CreateWorld();
        ProbeObserver? observer = null;
        observer = new ProbeObserver(onCommitted: (_, snapshot) =>
        {
            var reentrant = world.TryAddJar(world.Main, TestData.Jar("方"));
            Assert.False(reentrant);
            Assert.Equal(WorldCommandRejection.ReentrantMutation, reentrant.Rejection);

            var zones = Assert.IsAssignableFrom<IList<ZoneResourceSnapshot>>(snapshot!.Zones);
            Assert.Throws<NotSupportedException>(() => zones.Clear());

            var resource = snapshot.Zones[0];
            Assert.Throws<NotSupportedException>(
                () => Assert.IsAssignableFrom<IList<JarResourceSnapshot>>(resource.Jars).Clear());
            Assert.Throws<NotSupportedException>(
                () => Assert.IsAssignableFrom<IList<LiquidReservationSnapshot>>(resource.LiquidReservations).Clear());
            Assert.Throws<NotSupportedException>(
                () => Assert.IsAssignableFrom<IList<LiquidMark>>(resource.AcceptedLiquids).Clear());

            var main = snapshot.Zones[1];
            var workbench = Assert.IsType<WorkbenchResourceSnapshot>(main.Workbench);
            Assert.Throws<NotSupportedException>(
                () => Assert.IsAssignableFrom<IList<ShapeId>>(workbench.MainShapes).Clear());
            Assert.Throws<NotSupportedException>(
                () => Assert.IsAssignableFrom<IList<WorkbenchQueueEntrySnapshot>>(workbench.Queue).Clear());
        });
        world.RegisterCommitObserver(observer);

        var result = AddToResource(world, TestData.Jar("圆"));

        Assert.True(result);
        Assert.Single(world.Resource.Jars);
        Assert.Empty(world.Main.Jars);
    }

    [Fact]
    public void ObserverCannotUseInternalVersionOrExecutionIdMutators()
    {
        var world = CreateWorld();
        var failures = new List<string>();
        world.RegisterCommitObserver(new ProbeObserver(onCommitted: (_, _) =>
        {
            try
            {
                world.Touch(world.Main);
            }
            catch (InvalidOperationException exception)
            {
                failures.Add(exception.Message);
            }

            try
            {
                world.CommitExecutionId(1);
            }
            catch (InvalidOperationException exception)
            {
                failures.Add(exception.Message);
            }
        }));

        Assert.True(AddToResource(world, TestData.Jar("圆")));
        Assert.Contains(failures, message => message.Contains("修改世界版本", StringComparison.Ordinal));
        Assert.Contains(failures, message => message.Contains("提交执行编号", StringComparison.Ordinal));
        Assert.Equal(1, world.Version);
    }

    [Fact]
    public void ObserverCanOptOutOfSnapshot()
    {
        var world = CreateWorld();
        var observer = new ProbeObserver(wantsSnapshot: false);
        world.RegisterCommitObserver(observer);

        Assert.True(AddToResource(world, TestData.Jar("圆")));

        Assert.Equal(1, observer.Calls);
        Assert.Null(observer.LastSnapshot);
    }

    [Fact]
    public void ObserverRegisteredDuringNotificationStartsNextCommit()
    {
        var world = CreateWorld();
        var late = new ProbeObserver();
        var first = new ProbeObserver(onCommitted: (_, _) => world.RegisterCommitObserver(late));
        world.RegisterCommitObserver(first);

        Assert.True(AddToResource(world, TestData.Jar("圆")));
        Assert.Equal(1, first.Calls);
        Assert.Equal(0, late.Calls);

        Assert.True(AddToResource(world, TestData.Jar("方")));
        Assert.Equal(2, first.Calls);
        Assert.Equal(1, late.Calls);
    }

    [Fact]
    public void UnregisterStopsNotifications()
    {
        var world = CreateWorld();
        var observer = new ProbeObserver();
        world.RegisterCommitObserver(observer);
        Assert.True(world.UnregisterCommitObserver(observer));

        Assert.True(AddToResource(world, TestData.Jar("圆")));

        Assert.Equal(0, observer.Calls);
    }

    [Fact]
    public void SnapshotIncludesWorkbenchQueueAndReservationLedger()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        Assert.True(world.BootstrapAddJar(world.Main, jar));
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));
        world.Main.Workbench!.OperationQueue.Enqueue(7, WorkbenchOperation.Fill(), jar);

        var snapshot = world.CaptureResourceSnapshot();

        var main = snapshot.Zones[1];
        Assert.NotNull(main.Workbench);
        Assert.Equal(world.Main.WorkbenchId, main.Workbench.WorkbenchId);
        Assert.Equal(1, main.ReservedLiquidCount);
        Assert.Equal(1, main.AvailableLiquidCount);
        Assert.Equal(7, Assert.Single(main.LiquidReservations).ExecutionId);
        Assert.Equal(1, Assert.Single(main.LiquidReservations).Count);
        Assert.Single(main.Workbench!.Queue);
        Assert.Equal(0, main.Workbench.PendingResultCount);
    }
}

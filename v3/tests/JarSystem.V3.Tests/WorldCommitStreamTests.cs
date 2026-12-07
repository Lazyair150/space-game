using JarSystem.V3.Core.Domain;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class WorldCommitStreamTests
{
    [Fact]
    public void PublicObserverReceivesOneImmutablePostCommitSnapshotPerSuccessfulCommit()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Seal());
        var records = new List<WorldCommitRecord>();
        using var subscription = world.ObserveCommits(records.Add);

        Assert.True(world.TryAddJar(world.Resource, TestData.Jar("圆")));
        Assert.True(world.TryAddJar(world.Resource, TestData.Jar("方")));

        Assert.Equal(2, records.Count);
        Assert.True(records[0].CommitId < records[1].CommitId);
        Assert.Equal("JarAdd", records[0].Transition);
        Assert.Equal(world.Version, records[1].WorldVersion);
        Assert.Collection(records[0].Snapshot!.Zones[0].Jars, _ => { });
        Assert.Collection(records[1].Snapshot!.Zones[0].Jars, _ => { }, _ => { });
        Assert.Equal(0, Assert.Single(records[0].ChangedZones).ZoneIndex);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<JarResourceSnapshot>)records[1].Snapshot!.Zones[0].Jars).Clear());
    }

    [Fact]
    public void ResourceCommandsAndTransfersArePublishedAsOrderedWorldCommits()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Seal());
        var records = new List<WorldCommitRecord>();
        using var subscription = world.ObserveCommits(records.Add);
        var jar = TestData.Jar("圆");

        Assert.True(world.TryAddJar(world.Resource, jar));
        Assert.True(world.TryAddLiquid(world.Resource, LiquidMark.Yang, 2));
        Assert.True(world.TryTransferJar(world.Resource, world.Main, jar));
        Assert.True(world.TryTransferLiquid(world.Resource, world.Main, LiquidMark.Yang));

        Assert.Collection(records, _ => { }, _ => { }, _ => { }, _ => { });
        Assert.Equal(
            new[] { "JarAdd", "LiquidAdd", "JarTransfer", "LiquidTransfer" },
            records.Select(record => record.Transition).ToArray());
        Assert.Equal(2, records[1].Snapshot!.Zones[0].StoredLiquidCount);
        Assert.Empty(records[2].Snapshot!.Zones[0].Jars);
        Assert.Single(records[2].Snapshot!.Zones[1].Jars);
        Assert.Equal(1, records[3].Snapshot!.Zones[0].StoredLiquidCount);
        Assert.Equal(3, records[3].Snapshot!.Zones[1].StoredLiquidCount);
        Assert.Equal(2, records[2].ChangedZones.Count);
        Assert.Equal(2, records[3].ChangedZones.Count);
    }

    [Fact]
    public void PublicObserverCannotWriteWorldAndDisposalStopsFutureNotifications()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Seal());
        var calls = 0;
        WorldCommandResult reentrant = default;
        var subscription = world.ObserveCommits(_ =>
        {
            calls++;
            reentrant = world.TryAddJar(world.Resource, TestData.Jar("长"));
        });

        Assert.True(world.TryAddJar(world.Resource, TestData.Jar("圆")));
        Assert.False(reentrant);
        Assert.Equal(WorldCommandRejection.ReentrantMutation, reentrant.Rejection);
        Assert.Equal(1, calls);

        subscription.Dispose();
        Assert.True(world.TryAddJar(world.Resource, TestData.Jar("方")));
        Assert.Equal(1, calls);
        Assert.Equal(2, world.Resource.Jars.Count);
    }
}

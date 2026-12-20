using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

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
        // 宿主跨区命令只登记；实际移动由后续通道处理提交表达（ADR-0016 H4）。
        Assert.True(world.TryTransferJar(world.Resource, world.Main, jar));
        Assert.True(world.TryTransferLiquid(world.Resource, world.Main, LiquidMark.Yang));
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));

        Assert.Collection(records, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { });
        Assert.Equal(
            new[]
            {
                "JarAdd", "LiquidAdd", "MovementRegistered", "MovementRegistered",
                "MovementProcessed", "MovementProcessed",
            },
            records.Select(record => record.Transition).ToArray());
        Assert.Equal(2, records[1].Snapshot!.Zones[0].StoredLiquidCount);
        Assert.Empty(records[4].Snapshot!.Zones[0].Jars);
        Assert.Single(records[4].Snapshot!.Zones[1].Jars);
        Assert.Equal(1, records[5].Snapshot!.Zones[0].StoredLiquidCount);
        Assert.Equal(3, records[5].Snapshot!.Zones[1].StoredLiquidCount);
        Assert.Equal(2, records[4].ChangedZones.Count);
        Assert.Equal(2, records[5].ChangedZones.Count);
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

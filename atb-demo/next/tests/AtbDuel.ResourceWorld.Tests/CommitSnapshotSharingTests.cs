using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0018 提交快照结构共享：未变化区的快照对象在提交缓冲中复用，
/// 但每条历史记录仍是不可变的点-时视图，不随后续提交变化。
/// </summary>
public sealed class CommitSnapshotSharingTests
{
    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8, LiquidCapacity: 8, MainShapes: ["圆"], ExtraShapes: ["方"],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang], StoredLiquidType: V3Liquid.Yin, StoredLiquidCount: 0);

    [Fact]
    public void UnchangedZonesAndWorkbenchesShareProjectionInstancesAcrossCommits()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out _).Accepted);
        Assert.True(session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 1).Accepted);

        var commits = session.GetCommits(0, 256);
        var jarAdd = commits.Single(item => item.Transition == "JarAdd");
        var liquidAdd = commits.Single(item => item.Transition == "LiquidAdd");

        foreach (var zone in new[] { V3Zone.Main, V3Zone.Secondary, V3Zone.Order })
        {
            Assert.Same(
                jarAdd.Zones!.Single(item => item.Zone == zone),
                liquidAdd.Zones!.Single(item => item.Zone == zone));
        }
        Assert.NotSame(
            jarAdd.Zones!.Single(item => item.Zone == V3Zone.Resource),
            liquidAdd.Zones!.Single(item => item.Zone == V3Zone.Resource));

        var mainJarAdd = jarAdd.Workbenches!.Single(item => item.InstalledAt == V3Zone.Main);
        var mainLiquidAdd = liquidAdd.Workbenches!.Single(item => item.InstalledAt == V3Zone.Main);
        Assert.Same(mainJarAdd, mainLiquidAdd);
    }

    [Fact]
    public void SharedSnapshotsRemainPointInTimeAfterLaterCommits()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out _).Accepted);
        var first = session.GetCommits(0, 256).Single(item => item.Transition == "JarAdd");
        var firstResource = first.Zones!.Single(item => item.Zone == V3Zone.Resource);

        Assert.Single(firstResource.Jars);
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("方", V3Liquid.Empty), out _).Accepted);
        var second = session.GetCommits(0, 256).Last(item => item.Transition == "JarAdd");
        var secondResource = second.Zones!.Single(item => item.Zone == V3Zone.Resource);

        Assert.Single(firstResource.Jars);
        Assert.Equal(2, secondResource.Jars.Count);
        Assert.NotSame(firstResource, secondResource);
        var firstJar = firstResource.Jars[0];
        var sameJarInSecond = secondResource.Jars.Single(item => item.Id == firstJar.Id);
        Assert.Same(firstJar, sameJarInSecond);
        Assert.Same(
            first.Zones!.Single(item => item.Zone == V3Zone.Order),
            second.Zones!.Single(item => item.Zone == V3Zone.Order));
    }

    [Fact]
    public void QueueChangesProduceNewWorkbenchSnapshotWithoutStaleQueue()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: new V3WorkbenchDefinition(8, 8, ["圆"], ["方"], [V3Liquid.Yin, V3Liquid.Yang], V3Liquid.Yin, 2),
            SecondaryWorkbench: new V3WorkbenchDefinition(4, 4, ["方"], [], [V3Liquid.Yin], V3Liquid.Yin, 0),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int>
            {
                [new V3JarType("圆", V3Liquid.Yin)] = 1
            }),
            out _).Accepted);
        session.RunUntilIdle(32);

        var commits = session.GetCommits(0, 256);
        var enqueued = commits.Single(item => item.Transition == "QueueEnqueue");
        var executed = commits.Single(item => item.Transition == "QueueExecute");
        var consumed = commits.Single(item => item.Transition == "QueueResultConsume");

        var enqueuedMain = enqueued.Workbenches!.Single(item => item.InstalledAt == V3Zone.Main);
        var executedMain = executed.Workbenches!.Single(item => item.InstalledAt == V3Zone.Main);
        var consumedMain = consumed.Workbenches!.Single(item => item.InstalledAt == V3Zone.Main);

        Assert.Equal(1, enqueuedMain.QueueCount);
        Assert.Equal(0, executedMain.QueueCount);
        Assert.Equal(1, executedMain.PendingResultCount);
        Assert.Equal(0, consumedMain.PendingResultCount);
        Assert.NotSame(enqueuedMain, executedMain);
        Assert.NotSame(executedMain, consumedMain);
    }

    [Fact]
    public void CoreResourceSnapshotCacheReusesUnchangedZonesAndTracksQueueVersion()
    {
        var main = new Workbench(
            4, 4, [TestData.Shape("圆")], Array.Empty<ShapeId>(),
            [LiquidMark.Yin], LiquidMark.Yin, storedLiquidCount: 0);
        var world = new World(main, TestData.Secondary());
        var jar = TestData.Jar("圆");
        world.Main.AddJar(jar);
        var before = world.CaptureResourceSnapshot();

        world.Main.Workbench!.OperationQueue.Enqueue(1, WorkbenchOperation.Fill(), jar);
        var afterQueue = world.CaptureResourceSnapshot();

        Assert.NotSame(before.Zones[1], afterQueue.Zones[1]);
        Assert.Same(before.Zones[0], afterQueue.Zones[0]);
        Assert.Same(before.Zones[2], afterQueue.Zones[2]);
        Assert.Same(before.Zones[3], afterQueue.Zones[3]);
        Assert.Equal(1, Assert.Single(afterQueue.Zones[1].Workbench!.Queue).ExecutionId);
        Assert.Same(afterQueue.Zones[1], world.CaptureResourceSnapshot().Zones[1]);
    }
}

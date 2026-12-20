using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0010 / PROJ-02 的公开观察契约：提交记录流、执行事件流、
/// 区域按液性分账与工作台队列项必须能从公开 Runtime 读到，
/// 宿主据此投影时不需要直连 Core。
/// </summary>
public sealed class ObservationStreamTests
{
    private static readonly V3JarType RoundEmpty = new("圆", V3Liquid.Empty);

    private static V3WorkbenchDefinition MainBench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static V3ResourceAddress ResourceZone => V3ResourceAddress.InZone(V3Zone.Resource);

    private static V3OrderRequest OrderOneRound() =>
        new(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 });

    [Fact]
    public void CommitStreamIsMonotonicAndCarriesZoneFacts()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));

        Assert.True(session.AddJar(ResourceZone, RoundEmpty, out var jarId).Accepted);

        var commits = session.GetCommits();
        Assert.NotEmpty(commits);
        Assert.Equal(commits.Select(record => record.CommitId).OrderBy(id => id), commits.Select(record => record.CommitId));
        Assert.Equal(session.LastCommitId, commits[^1].CommitId);
        Assert.All(commits, record => Assert.Equal(session.Id, record.WorldId));

        var latest = commits[^1];
        Assert.NotNull(latest.Zones);
        Assert.Equal(4, latest.Zones!.Count);
        var resource = latest.Zones!.Single(zone => zone.Zone == V3Zone.Resource);
        Assert.Contains(resource.Jars, jar => jar.Id == jarId);
        Assert.False(latest.SnapshotCaptureFailed);
    }

    [Fact]
    public void CommitStreamCanBePulledIncrementally()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        var after = session.LastCommitId;

        Assert.True(session.AddJar(ResourceZone, RoundEmpty, out _).Accepted);

        var delta = session.GetCommits(after);
        Assert.NotEmpty(delta);
        Assert.All(delta, record => Assert.True(record.CommitId > after));
        Assert.Empty(session.GetCommits(session.LastCommitId));
    }

    [Fact]
    public void ExecutionEventsExposeSequenceAndDeliveredJarIdentity()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        Assert.True(session.AddJar(ResourceZone, RoundEmpty, out var jarId).Accepted);
        Assert.True(session.StartOrder(OrderOneRound(), out var handle).Accepted);

        session.RunUntilIdle(32);

        Assert.True(session.TryGetExecution(handle, out var snapshot));
        Assert.Equal(V3ExecutionState.Delivered, snapshot!.State);

        var events = session.GetExecutionEvents(handle);
        Assert.NotEmpty(events);
        Assert.Equal(events.Select(item => item.Sequence).OrderBy(sequence => sequence), events.Select(item => item.Sequence));
        Assert.All(events, item => Assert.Equal(handle, item.Handle));
        Assert.All(events, item => Assert.Equal(snapshot.ExecutionId, item.ExecutionId));
        Assert.Contains(events, item => item.Kind == "Locked");
        Assert.Contains(events, item => item.Kind == "Delivered");

        var delivered = events.Single(item => item.Kind == "Delivered");
        Assert.NotNull(delivered.DeliveredJars);
        var artifact = Assert.Single(delivered.DeliveredJars!);
        Assert.Equal(jarId, artifact.Id);
        Assert.Equal("圆", artifact.Shape);
    }

    [Fact]
    public void DeliveredCommitReleasesEveryExecutionLock()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        Assert.True(session.AddJar(ResourceZone, RoundEmpty, out _).Accepted);
        Assert.True(session.StartOrder(OrderOneRound(), out var handle).Accepted);
        session.RunUntilIdle(32);
        Assert.True(session.TryGetExecution(handle, out var snapshot));

        var commits = session.GetCommits();
        var executionId = snapshot!.ExecutionId;
        var locked = commits.LastOrDefault(record =>
            record.ExecutionId == executionId &&
            record.Zones is not null &&
            record.Zones!.Single(zone => zone.Zone == V3Zone.Main).Jars.Any(jar => jar.IsLocked));
        Assert.NotNull(locked);

        var delivered = commits.Last(record => record.Transition == "ExecutionDeliver");
        Assert.All(
            delivered.Zones!.SelectMany(zone => zone.Jars),
            jar => Assert.False(jar.IsLocked));
        Assert.Equal(0, delivered.Zones!.Single(zone => zone.Zone == V3Zone.Main).ReservedLiquidCount);
    }

    [Fact]
    public void ResourceZoneSnapshotKeepsEachLiquidSeparately()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));

        Assert.True(session.AddLiquid(ResourceZone, V3Liquid.Yin, 3).Accepted);
        Assert.True(session.AddLiquid(ResourceZone, V3Liquid.Yang, 2).Accepted);

        var resource = session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Resource);
        Assert.NotNull(resource.LiquidStocks);
        Assert.Contains(resource.LiquidStocks!, stock => stock.Type == V3Liquid.Yin && stock.Count == 3);
        Assert.Contains(resource.LiquidStocks!, stock => stock.Type == V3Liquid.Yang && stock.Count == 2);
        Assert.Equal(5, resource.StoredLiquidCount);
    }

    [Fact]
    public void CommitRecordsExposeWorkbenchQueueEntries()
    {
        var bench = new V3WorkbenchDefinition(
            JarCapacity: 8,
            LiquidCapacity: 8,
            MainShapes: ["圆"],
            ExtraShapes: ["方"],
            AcceptedLiquids: [V3Liquid.Yin],
            StoredLiquidType: V3Liquid.Yin,
            StoredLiquidCount: 0);
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: bench));
        var workbenchId = Assert.Single(session.CaptureSnapshot().Workbenches).Id;
        Assert.True(session.AddJar(ResourceZone, RoundEmpty, out _).Accepted);
        Assert.True(session.AddLiquid(V3ResourceAddress.InWorkbench(workbenchId), V3Liquid.Yin, 4).Accepted);

        var reshapeOrder = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType("方", V3Liquid.Empty)] = 1 });
        Assert.True(session.StartOrder(reshapeOrder, out _).Accepted);
        session.RunUntilIdle(32);

        var queueEntries = session.GetCommits()
            .Where(record => record.Workbenches is not null)
            .SelectMany(record => record.Workbenches!)
            .SelectMany(workbench => workbench.Queue ?? [])
            .ToArray();

        Assert.NotEmpty(queueEntries);
        Assert.All(queueEntries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Operation)));
        Assert.All(queueEntries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.JarShape)));
        var mainWorkbench = session.CaptureSnapshot().Workbenches.Single();
        Assert.True(mainWorkbench.JarCount >= 0);
        Assert.NotNull(mainWorkbench.Queue);
    }
}
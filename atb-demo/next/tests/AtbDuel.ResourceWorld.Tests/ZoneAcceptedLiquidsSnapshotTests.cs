using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0024 / P2：快照必须直接暴露每个区的接受液性约束，宿主无需猜测默认值。
/// 同时覆盖实时快照与提交提交瞬间的区快照（Runtime 两条投影路径）。
/// </summary>
public sealed class ZoneAcceptedLiquidsSnapshotTests
{
    private static V3WorkbenchDefinition Workbench(string shape, params V3Liquid[] accepted) => new(
        JarCapacity: 8,
        LiquidCapacity: 12,
        MainShapes: [shape],
        ExtraShapes: [],
        AcceptedLiquids: accepted,
        StoredLiquidType: accepted[0],
        StoredLiquidCount: 0);

    [Fact]
    public void LiveSnapshotExposesAcceptedLiquidsForAllFourZones()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench("圆", V3Liquid.Yin),
            SecondaryWorkbench: Workbench("方", V3Liquid.Yang),
            ResourceJarCapacity: 20,
            ResourceLiquidCapacity: 20,
            ResourceAcceptedLiquids: [V3Liquid.Yang]));

        var snapshot = session.CaptureSnapshot();

        Assert.Equal([V3Liquid.Yang], Zone(snapshot, V3Zone.Resource).AcceptedLiquids);
        Assert.Equal([V3Liquid.Yin], Zone(snapshot, V3Zone.Main).AcceptedLiquids);
        Assert.Equal([V3Liquid.Yang], Zone(snapshot, V3Zone.Secondary).AcceptedLiquids);
        Assert.Empty(Zone(snapshot, V3Zone.Order).AcceptedLiquids ?? Array.Empty<V3Liquid>());
    }

    [Fact]
    public void CommitSnapshotExposesAcceptedLiquidsForAllFourZones()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench("圆", V3Liquid.Yin),
            SecondaryWorkbench: Workbench("方", V3Liquid.Yang),
            ResourceJarCapacity: 20,
            ResourceLiquidCapacity: 20,
            ResourceAcceptedLiquids: [V3Liquid.Yang]));

        var added = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _);
        Assert.True(added.Accepted, added.Message);

        var commit = Assert.Single(session.GetCommits(maxCount: 1));
        Assert.NotNull(commit.Zones);
        Assert.Equal([V3Liquid.Yang], Zone(commit, V3Zone.Resource).AcceptedLiquids);
        Assert.Equal([V3Liquid.Yin], Zone(commit, V3Zone.Main).AcceptedLiquids);
        Assert.Equal([V3Liquid.Yang], Zone(commit, V3Zone.Secondary).AcceptedLiquids);
        Assert.Empty(Zone(commit, V3Zone.Order).AcceptedLiquids ?? Array.Empty<V3Liquid>());
    }

    private static V3ZoneSnapshot Zone(V3WorldSnapshot snapshot, V3Zone zone) =>
        Assert.Single(snapshot.Zones, item => item.Zone == zone);

    private static V3ZoneSnapshot Zone(V3CommitRecord commit, V3Zone zone) =>
        Assert.Single(commit.Zones!, item => item.Zone == zone);
}

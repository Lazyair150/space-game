using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>WB-08：装配/卸载提交的领域事实与版本。</summary>
public sealed class SlotFactTests
{
    private static World DetachedMain()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        world.Seal();
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        return world;
    }

    [Fact]
    public void AttachCommitCarriesAttachedFactAndChangedZone()
    {
        var world = DetachedMain();
        var workbench = TestData.MainWorkbench(storedLiquidCount: 0);
        var zoneVersion = world.ZoneVersion(world.Main);

        var result = world.TryAttachWorkbench(world.Main, workbench);

        Assert.True(result.Accepted, result.Message);
        var commit = world.LastCommit!;
        var fact = Assert.IsType<WorkbenchAttachedFact>(Assert.Single(commit.Facts!, fact => fact.Kind == "WorkbenchAttached"));
        Assert.Equal(workbench.Id, fact.WorkbenchId);
        Assert.Equal(world.Main.Name, fact.SlotName);
        Assert.Equal(world.Main.Generation, fact.Generation);
        Assert.Equal(workbench.JarCapacity, fact.JarCapacity);
        Assert.Equal(workbench.LiquidCapacity, fact.LiquidCapacity);
        Assert.Contains(commit.ChangedZones!, zone => zone.ZoneIndex == 1);
        Assert.Equal(zoneVersion + 1, world.ZoneVersion(world.Main));
        Assert.Equal("attachworkbench", commit.Identity.LogicalActionId);
    }

    [Fact]
    public void DetachCommitCarriesDetachedFactAndChangedZone()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var world = new World(main, TestData.Secondary());
        world.Seal();
        var zoneVersion = world.ZoneVersion(world.Main);

        var result = world.TryDetachWorkbench(world.Main);

        Assert.True(result.Accepted, result.Message);
        var commit = world.LastCommit!;
        var fact = Assert.IsType<WorkbenchDetachedFact>(Assert.Single(commit.Facts!, fact => fact.Kind == "WorkbenchDetached"));
        Assert.Equal(main.Id, fact.WorkbenchId);
        Assert.Equal(world.Main.Name, fact.SlotName);
        Assert.Equal(zoneVersion + 1, world.ZoneVersion(world.Main));
        Assert.Null(world.Main.Workbench);
    }

    [Fact]
    public void ReplacementRunsAsTwoIndependentCommits()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        world.Seal();

        var detach = world.TryDetachWorkbench(world.Main);
        var detachCommit = world.LastCommit!;
        var attach = world.TryAttachWorkbench(world.Main, TestData.Secondary());
        var attachCommit = world.LastCommit!;

        Assert.True(detach.Accepted, detach.Message);
        Assert.True(attach.Accepted, attach.Message);
        Assert.NotEqual(detachCommit.Identity.CommitId, attachCommit.Identity.CommitId);
        Assert.Equal(1, attachCommit.Identity.CommitId.Value - detachCommit.Identity.CommitId.Value);
    }

    [Fact]
    public void RejectedAttachProducesNoFactOrVersionChange()
    {
        var world = DetachedMain();
        var commits = world.CommitEnvelopes.Count;
        var version = world.Version;

        Assert.True(world.TryAttachWorkbench(world.Main, TestData.MainWorkbench()).Accepted);

        // 第二次装配到已占用槽位必须零副作用：不追加提交。
        var result = world.TryAttachWorkbench(world.Main, TestData.MainWorkbench());

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotOccupied, result.SlotCode);
        Assert.Equal(commits + 1, world.CommitEnvelopes.Count);
        Assert.Equal(version + 1, world.Version);
    }
}

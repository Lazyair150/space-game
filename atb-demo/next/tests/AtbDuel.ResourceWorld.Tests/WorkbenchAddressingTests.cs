using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>P1a：Workbench 是可按身份查询的领域实体，Zone 只是它的装配位置。</summary>
public sealed class WorkbenchAddressingTests
{
    [Fact]
    public void UninstalledWorkbenchRemainsQueryable()
    {
        var world = SealedWorld();
        var workbench = TestData.MainWorkbench();

        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);

        Assert.True(world.TryGetWorkbench(workbench.Id, out var found));
        Assert.Same(workbench, found);
        Assert.False(world.TryGetWorkbenchZone(workbench.Id, out var zone));
        Assert.Null(zone);
        Assert.Same(workbench, Assert.Single(world.KnownWorkbenches));
    }

    [Fact]
    public void TryGetWorkbenchZoneReflectsPlacement()
    {
        var world = SealedWorld();
        var workbench = TestData.MainWorkbench();

        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);

        Assert.True(world.TryGetWorkbenchZone(workbench.Id, out var zone));
        Assert.Same(world.Main, zone);
        Assert.False(world.TryGetWorkbenchZone(WorkbenchId.New(), out var orphan));
        Assert.Null(orphan);
    }

    [Fact]
    public void EmptySlotHasNoWorkbenchIdentity()
    {
        var main = TestData.MainWorkbench();
        var world = SealedWorld(main);

        Assert.Equal(main.Id, world.Main.WorkbenchId);
        Assert.Null(world.Secondary.WorkbenchId);
        Assert.False(world.TryGetWorkbenchZone(WorkbenchId.New(), out _));
    }

    [Fact]
    public void DuplicateIdentityIsRejectedWithoutSideEffects()
    {
        var identity = WorkbenchId.New();
        var first = WorkbenchWithIdentity(identity);
        var second = WorkbenchWithIdentity(identity);
        var world = SealedWorld();

        Assert.True(world.TryAttachWorkbench(world.Main, first).Accepted);
        var version = world.Version;

        var result = world.TryAttachWorkbench(world.Secondary, second);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.DuplicateIdentity, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Null(world.Secondary.Workbench);
    }

    [Fact]
    public void WorkbenchCannotBeInstalledTwice()
    {
        var world = SealedWorld();
        var workbench = TestData.MainWorkbench();

        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);

        var result = world.TryAttachWorkbench(world.Secondary, workbench);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.WorkbenchAlreadyOwned, result.SlotCode);
        Assert.Null(world.Secondary.Workbench);
    }

    [Fact]
    public void KnownWorkbenchesAreReadOnly()
    {
        var world = SealedWorld();
        var first = TestData.MainWorkbench();
        var second = TestData.Secondary();
        Assert.True(world.TryAttachWorkbench(world.Main, first).Accepted);

        var snapshot = world.KnownWorkbenches;
        var copy = (Workbench[])snapshot;
        copy[0] = second;

        Assert.Same(first, Assert.Single(world.KnownWorkbenches));
    }

    [Fact]
    public void InstalledWorkbenchesTrackAttachAndDetach()
    {
        var world = SealedWorld();
        Assert.Empty(world.InstalledWorkbenches);

        var main = TestData.MainWorkbench();
        var secondary = TestData.Secondary();
        Assert.True(world.TryAttachWorkbench(world.Main, main).Accepted);
        Assert.Same(main, Assert.Single(world.InstalledWorkbenches));

        Assert.True(world.TryAttachWorkbench(world.Secondary, secondary).Accepted);
        Assert.Equal(2, world.InstalledWorkbenches.Count);

        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        Assert.Same(secondary, Assert.Single(world.InstalledWorkbenches));
    }

    [Fact]
    public void QueriesDistinguishMissingFromUninstalled()
    {
        var world = SealedWorld();
        var unknown = WorkbenchId.New();

        Assert.False(world.TryGetWorkbench(unknown, out var workbench));
        Assert.Null(workbench);
        Assert.False(world.TryGetWorkbenchZone(unknown, out var zone));
        Assert.Null(zone);
    }

    [Fact]
    public void ZoneToWorkbenchIdentityIsConsistent()
    {
        var main = TestData.MainWorkbench();
        var world = SealedWorld(main);

        Assert.Equal(main.Id, world.Main.WorkbenchId);
        Assert.Equal(main.Id, world.Main.Workbench?.Id);
        Assert.Equal(SlotState.Occupied, world.Main.Slot);
        Assert.Equal(SlotState.Empty, world.Secondary.Slot);
        Assert.Null(world.Resource.WorkbenchId);
        Assert.Null(world.Order.WorkbenchId);
    }

    [Fact]
    public void DetachedWorkbenchKeepsIdentityAfterReattach()
    {
        var world = SealedWorld();
        var workbench = TestData.MainWorkbench();
        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);
        var identity = workbench.Id;

        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        Assert.True(world.TryGetWorkbench(identity, out _));

        Assert.True(world.TryAttachWorkbench(world.Secondary, workbench).Accepted);

        Assert.True(world.TryGetWorkbenchZone(identity, out var zone));
        Assert.Same(world.Secondary, zone);
        Assert.Equal(identity, workbench.Id);
    }

    private static World SealedWorld(Workbench? main = null, Workbench? secondary = null)
    {
        var world = new World(main, secondary);
        var sealedResult = world.Seal();
        Assert.True(sealedResult.Accepted, sealedResult.Message);
        return world;
    }

    private static Workbench WorkbenchWithIdentity(WorkbenchId identity) =>
        new(
            jarCapacity: 4,
            liquidCapacity: 4,
            mainShapes: new[] { TestData.Shape("方") },
            extraShapes: Array.Empty<ShapeId>(),
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0,
            identity: identity);
}

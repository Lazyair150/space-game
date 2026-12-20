using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>P0：工作台身份体系。身份稳定、唯一、与槽位/代次解耦，并可由提交事实表达。</summary>
public sealed class WorkbenchIdentityTests
{
    private static (World World, Workbench Main, Workbench Secondary) SealedWorld()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var secondary = TestData.Secondary();
        var world = new World(main, secondary);
        world.Seal();
        return (world, main, secondary);
    }

    [Fact]
    public void DifferentInstancesHaveDifferentIdentities()
    {
        var first = TestData.MainWorkbench(storedLiquidCount: 0);
        var second = TestData.MainWorkbench(storedLiquidCount: 0);

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void SameInstanceKeepsIdentityAcrossDetachAndReattach()
    {
        var (world, main, _) = SealedWorld();
        var identity = main.Id;

        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        Assert.Null(world.Main.WorkbenchId);

        Assert.True(world.TryAttachWorkbench(world.Main, main).Accepted);

        Assert.Equal(identity, main.Id);
        Assert.Equal(identity, world.Main.WorkbenchId);
    }

    [Fact]
    public void DetachedInstanceRetainsIdentity()
    {
        var (world, main, _) = SealedWorld();

        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);

        Assert.Equal(main.Id, main.Id);
        Assert.Same(main, main);
        Assert.Null(main.OwnerZone);
        Assert.Null(world.Main.WorkbenchId);
    }

    [Fact]
    public void EmptySlotHasNoIdentity()
    {
        var (world, _, _) = SealedWorld();
        Assert.True(world.TryDetachWorkbench(world.Secondary).Accepted);

        Assert.Null(world.Secondary.WorkbenchId);
        Assert.Null(world.Secondary.Workbench);
    }

    [Fact]
    public void TwoSlotsHoldDifferentIdentities()
    {
        var (world, main, secondary) = SealedWorld();

        Assert.Equal(main.Id, world.Main.WorkbenchId);
        Assert.Equal(secondary.Id, world.Secondary.WorkbenchId);
        Assert.NotEqual(world.Main.WorkbenchId, world.Secondary.WorkbenchId);
    }

    [Fact]
    public void OrdinaryZonesAreNotWorkbenchSlots()
    {
        var (world, _, _) = SealedWorld();

        Assert.Null(world.Resource.WorkbenchId);
        Assert.Null(world.Order.WorkbenchId);
        Assert.False(world.Resource.IsWorkbenchSlot);
        Assert.False(world.Order.IsWorkbenchSlot);
        Assert.Equal(SlotState.NotWorkbenchSlot, world.Resource.Slot);
    }

    [Fact]
    public void AttachFactCarriesAttachedWorkbenchIdentity()
    {
        var (world, main, _) = SealedWorld();
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);

        Assert.True(world.TryAttachWorkbench(world.Main, main).Accepted);

        var commit = world.LastCommit!;
        var fact = Assert.IsType<WorkbenchAttachedFact>(
            Assert.Single(commit.Facts!, fact => fact.Kind == "WorkbenchAttached"));
        Assert.Equal(main.Id, fact.WorkbenchId);
        Assert.Equal(world.Main.WorkbenchId, fact.WorkbenchId);
    }

    [Fact]
    public void DetachFactCarriesDetachedWorkbenchIdentity()
    {
        var (world, main, _) = SealedWorld();

        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);

        var commit = world.LastCommit!;
        var fact = Assert.IsType<WorkbenchDetachedFact>(
            Assert.Single(commit.Facts!, fact => fact.Kind == "WorkbenchDetached"));
        Assert.Equal(main.Id, fact.WorkbenchId);
    }

    [Fact]
    public void IdentityDoesNotChangeWithSlotGeneration()
    {
        var (world, main, _) = SealedWorld();
        var identity = main.Id;
        var generation = world.Main.Generation;

        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        var afterDetach = world.Main.Generation;
        Assert.True(world.TryAttachWorkbench(world.Main, main).Accepted);

        Assert.NotEqual(generation, afterDetach);
        Assert.Equal(identity, main.Id);
        Assert.Equal(identity, world.Main.WorkbenchId);
    }

    [Fact]
    public void RejectedAttachDoesNotChangeIdentityOrSlot()
    {
        var (world, main, _) = SealedWorld();
        var other = TestData.MainWorkbench(storedLiquidCount: 0);

        var result = world.TryAttachWorkbench(world.Main, other);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotOccupied, result.SlotCode);
        Assert.Equal(main.Id, world.Main.WorkbenchId);
        Assert.NotEqual(main.Id, other.Id);
        Assert.Null(other.OwnerZone);
    }

    [Fact]
    public void CallerProvidedIdentityIsPreserved()
    {
        var identity = new WorkbenchId(Guid.Parse("11111111-2222-3333-4444-555555555555"));
        var workbench = new Workbench(
            jarCapacity: 3,
            liquidCapacity: 3,
            mainShapes: new[] { TestData.Shape("圆") },
            extraShapes: Array.Empty<ShapeId>(),
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0,
            identity: identity);

        Assert.Equal(identity, workbench.Id);

        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        world.Seal();
        Assert.True(world.TryDetachWorkbench(world.Secondary).Accepted);
        Assert.True(world.TryAttachWorkbench(world.Secondary, workbench).Accepted);
        Assert.Equal(identity, world.Secondary.WorkbenchId);
    }
}

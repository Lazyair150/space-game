using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>WB-01：槽位状态、绑定/解绑、无半连接与零副作用拒绝。</summary>
public sealed class WorkbenchSlotTests
{
    private static Zone EmptySlot() =>
        new("主工作台区", jarCapacity: 7, liquidCapacity: 7, isWorkbenchSlot: true);

    [Fact]
    public void AttachToEmptySlotBindsWorkbenchAndWiresChanged()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench();

        Assert.Equal(SlotState.Empty, zone.Slot);
        Assert.True(zone.CheckAttach(workbench).Accepted);

        var check = zone.AttachWorkbench(workbench);

        Assert.True(check.Accepted);
        Assert.Equal(SlotState.Occupied, zone.Slot);
        Assert.Same(workbench, zone.Workbench);
        Assert.Same(zone, workbench.OwnerZone);
        Assert.NotNull(workbench.Changed);
        Assert.Equal(1, zone.Generation);
    }

    [Fact]
    public void AttachToOccupiedSlotIsRejectedWithoutSideEffects()
    {
        var zone = EmptySlot();
        var first = TestData.MainWorkbench();
        var second = TestData.MainWorkbench();
        zone.AttachWorkbench(first);

        var check = zone.AttachWorkbench(second);

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.SlotOccupied, check.Code);
        Assert.Same(first, zone.Workbench);
        Assert.Same(zone, first.OwnerZone);
        Assert.Null(second.OwnerZone);
        Assert.Equal(1, zone.Generation);
    }

    [Fact]
    public void AttachWorkbenchOwnedByAnotherZoneIsRejected()
    {
        var first = EmptySlot();
        var second = EmptySlot();
        var workbench = TestData.MainWorkbench();
        first.AttachWorkbench(workbench);

        var check = second.AttachWorkbench(workbench);

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.WorkbenchAlreadyOwned, check.Code);
        Assert.Null(second.Workbench);
        Assert.Same(first, workbench.OwnerZone);
        Assert.Equal(0, second.Generation);
    }

    [Fact]
    public void AttachWorkbenchWithQueuedOperationIsRejected()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);
        workbench.OperationQueue.Enqueue(1, WorkbenchOperation.Fill(), jar);

        var check = zone.AttachWorkbench(workbench);

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.QueueNotEmpty, check.Code);
        Assert.Null(zone.Workbench);
        Assert.Null(workbench.OwnerZone);
        Assert.Equal(1, workbench.OperationQueue.Count);
    }

    [Fact]
    public void AttachWorkbenchWithPendingResultIsRejected()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 1;
        workbench.AddJar(jar);
        workbench.OperationQueue.Enqueue(1, WorkbenchOperation.Fill(), jar);
        workbench.OperationQueue.TryExecuteHead();

        var check = zone.AttachWorkbench(workbench);

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.PendingResults, check.Code);
        Assert.Null(zone.Workbench);
        Assert.Equal(1, workbench.OperationQueue.PendingResultCount);
    }

    [Fact]
    public void DetachEmptySlotIsRejected()
    {
        var zone = EmptySlot();

        var check = zone.DetachWorkbench();

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, check.Code);
        Assert.Null(zone.Workbench);
        Assert.Equal(0, zone.Generation);
    }

    [Fact]
    public void DetachIdleSlotPreservesInstanceResources()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench(storedLiquidCount: 3);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);
        zone.AttachWorkbench(workbench);

        var check = zone.DetachWorkbench();

        Assert.True(check.Accepted);
        Assert.Equal(SlotState.Empty, zone.Slot);
        Assert.Null(zone.Workbench);
        Assert.Null(workbench.OwnerZone);
        Assert.Null(workbench.Changed);
        Assert.Single(workbench.Jars);
        Assert.Same(jar, workbench.Jars[0]);
        Assert.Equal(LiquidMark.Yang, workbench.StoredLiquidType);
        Assert.Equal(3, workbench.StoredLiquidCount);
        Assert.Empty(zone.Jars);
        Assert.Equal(2, zone.Generation);
    }

    [Fact]
    public void DetachWithLockedJarIsRejectedWithoutSideEffects()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 3;
        workbench.AddJar(jar);
        zone.AttachWorkbench(workbench);

        var check = zone.DetachWorkbench();

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.LockedJars, check.Code);
        Assert.Same(workbench, zone.Workbench);
        Assert.Same(zone, workbench.OwnerZone);
        Assert.Equal(1, zone.Generation);
    }

    [Fact]
    public void DetachWithReservationIsRejectedWithoutSideEffects()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench();
        zone.AttachWorkbench(workbench);
        Assert.True(zone.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));

        var check = zone.DetachWorkbench();

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.Reservations, check.Code);
        Assert.Same(workbench, zone.Workbench);
        Assert.Equal(1, zone.ReservedLiquidCount);
        Assert.Equal(1, zone.Generation);
    }

    [Fact]
    public void DetachWithQueuedOperationIsRejected()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench();
        zone.AttachWorkbench(workbench);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);
        workbench.OperationQueue.Enqueue(1, WorkbenchOperation.Fill(), jar);

        var check = zone.DetachWorkbench();

        Assert.False(check.Accepted);
        Assert.Equal(SlotRejectionCode.QueueNotEmpty, check.Code);
        Assert.Same(workbench, zone.Workbench);
        Assert.Equal(1, workbench.OperationQueue.Count);
    }

    [Fact]
    public void ReattachSameInstanceRestoresResources()
    {
        var zone = EmptySlot();
        var workbench = TestData.MainWorkbench(storedLiquidCount: 4);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);
        zone.AttachWorkbench(workbench);
        Assert.True(zone.DetachWorkbench().Accepted);

        var check = zone.AttachWorkbench(workbench);

        Assert.True(check.Accepted);
        Assert.Equal(SlotState.Occupied, zone.Slot);
        Assert.Same(workbench, zone.Workbench);
        Assert.Single(zone.Jars);
        Assert.Equal(4, zone.StoredLiquidCount);
        Assert.Equal(3, zone.Generation);
    }

    [Fact]
    public void ConstructorAttachIsRecordedAsOccupied()
    {
        var workbench = TestData.MainWorkbench();
        var zone = new Zone("主工作台区", workbench);

        Assert.Equal(SlotState.Occupied, zone.Slot);
        Assert.Same(workbench, zone.Workbench);
        Assert.Same(zone, workbench.OwnerZone);
        Assert.Equal(1, zone.Generation);
    }
}

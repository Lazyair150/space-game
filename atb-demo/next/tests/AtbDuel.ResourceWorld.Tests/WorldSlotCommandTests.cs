using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>WB-02：World 公开装配/卸载命令、提交边界、事实与版本、拒绝零副作用。</summary>
public sealed class WorldSlotCommandTests
{
    private static World CreateWorld() =>
        new(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());

    private static World SealedWorld()
    {
        var world = CreateWorld();
        Assert.True(world.Seal().Accepted);
        return world;
    }

    [Fact]
    public void AttachWorkbenchCommitsOnceWithFactAndVersions()
    {
        var world = SealedWorld();
        Assert.True(world.TryDetachWorkbench(world.Secondary).Accepted);
        var workbench = TestData.Secondary(storedLiquidCount: 4);
        var versionBefore = world.Version;
        var zoneVersionBefore = world.ZoneVersion(world.Secondary);

        var result = world.TryAttachWorkbench(world.Secondary, workbench);

        Assert.True(result.Accepted);
        Assert.Equal(SlotState.Occupied, world.Secondary.Slot);
        Assert.Same(workbench, world.Secondary.Workbench);
        Assert.Same(world.Secondary, workbench.OwnerZone);
        Assert.Equal(versionBefore + 1, world.Version);
        Assert.Equal(zoneVersionBefore + 1, world.ZoneVersion(world.Secondary));
        var commit = Assert.IsType<CommitEnvelope>(world.LastCommit);
        Assert.Equal(TransitionKind.AttachWorkbench, commit.Kind);
        var fact = Assert.Single(commit.Facts!);
        var attached = Assert.IsType<WorkbenchAttachedFact>(fact);
        Assert.Equal(workbench.Id, attached.WorkbenchId);
        Assert.Equal(world.Secondary.WorkbenchId, attached.WorkbenchId);
        Assert.Equal("从工作台区", attached.SlotName);
        Assert.Equal(3, attached.Generation);
    }

    [Fact]
    public void AttachBeforeSealIsRejectedWithoutSideEffects()
    {
        var world = CreateWorld();
        var workbench = TestData.Secondary();

        var result = world.TryAttachWorkbench(world.Secondary, workbench);

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.WorldSealed, result.Rejection);
        Assert.Equal(SlotRejectionCode.WorldNotSealed, result.SlotCode);
        Assert.Equal(0, world.Version);
        Assert.Null(world.LastCommit);
        Assert.Null(workbench.OwnerZone);
    }

    [Fact]
    public void AttachToOccupiedSlotIsRejectedWithoutSideEffects()
    {
        var world = SealedWorld();
        var workbench = TestData.Secondary();
        var lastCommit = world.LastCommit;
        var versionBefore = world.Version;

        var result = world.TryAttachWorkbench(world.Secondary, workbench);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotOccupied, result.SlotCode);
        Assert.Equal(versionBefore, world.Version);
        Assert.Same(lastCommit, world.LastCommit);
        Assert.Null(workbench.OwnerZone);
        Assert.Equal(1, world.Secondary.Generation);
    }

    [Fact]
    public void AttachToNonSlotZoneIsRejected()
    {
        var world = SealedWorld();

        var result = world.TryAttachWorkbench(world.Resource, TestData.Secondary());

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotNotSlot, result.SlotCode);
        Assert.Equal(WorldCommandRejection.InvalidArgument, result.Rejection);
    }

    [Fact]
    public void DetachIdleSlotCommitsOnceWithFactAndVersions()
    {
        var world = SealedWorld();
        var workbench = world.Main.Workbench!;
        var versionBefore = world.Version;
        var zoneVersionBefore = world.ZoneVersion(world.Main);

        var result = world.TryDetachWorkbench(world.Main);

        Assert.True(result.Accepted);
        Assert.Equal(SlotState.Empty, world.Main.Slot);
        Assert.Null(world.Main.Workbench);
        Assert.Null(workbench.OwnerZone);
        Assert.Null(workbench.Changed);
        Assert.Equal(versionBefore + 1, world.Version);
        Assert.Equal(zoneVersionBefore + 1, world.ZoneVersion(world.Main));
        var commit = Assert.IsType<CommitEnvelope>(world.LastCommit);
        Assert.Equal(TransitionKind.DetachWorkbench, commit.Kind);
        var detached = Assert.IsType<WorkbenchDetachedFact>(Assert.Single(commit.Facts!));
        Assert.Equal(workbench.Id, detached.WorkbenchId);
        Assert.Equal("主工作台区", detached.SlotName);
        Assert.Equal(2, detached.Generation);
    }

    [Fact]
    public void DetachBeforeSealIsRejected()
    {
        var world = CreateWorld();

        var result = world.TryDetachWorkbench(world.Main);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.WorldNotSealed, result.SlotCode);
        Assert.Equal(SlotState.Occupied, world.Main.Slot);
    }

    [Fact]
    public void DetachEmptySlotIsRejected()
    {
        var world = SealedWorld();
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        var lastCommit = world.LastCommit;

        var result = world.TryDetachWorkbench(world.Main);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Same(lastCommit, world.LastCommit);
    }

    [Fact]
    public void DetachWithActiveExecutionIsRejectedUntilAbort()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 2), TestData.Secondary());
        world.BootstrapAddJar(world.Resource, TestData.Jar("方"));
        Assert.True(world.Seal().Accepted);
        var scheduler = new WorldScheduler(world);
        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int>
            {
                [new JarType(new ShapeId("长"), LiquidMark.Empty)] = 1,
            });
        Assert.True(scheduler.TryStart(demand, out var execution));
        Assert.Equal(ExecutionState.Locked, execution!.State);

        var mainDetach = world.TryDetachWorkbench(world.Main);
        var secondaryDetach = world.TryDetachWorkbench(world.Secondary);

        Assert.False(mainDetach.Accepted);
        Assert.Equal(SlotRejectionCode.ActiveExecution, mainDetach.SlotCode);
        Assert.False(secondaryDetach.Accepted);
        Assert.Equal(SlotRejectionCode.ActiveExecution, secondaryDetach.SlotCode);

        execution.Abort("测试结束");
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        Assert.True(world.TryDetachWorkbench(world.Secondary).Accepted);
    }

    [Fact]
    public void DetachWithQueuedOperationIsRejectedByWorldCommandWithoutSideEffects()
    {
        var world = SealedWorld();
        var workbench = world.Main.Workbench!;
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);
        jar.ExecutionId = 7;
        workbench.OperationQueue.Enqueue(7, WorkbenchOperation.Fill(), jar);
        var version = world.Version;
        var generation = world.Main.Generation;
        var lastCommit = world.LastCommit;

        var result = world.TryDetachWorkbench(world.Main);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.QueueNotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Equal(generation, world.Main.Generation);
        Assert.Same(lastCommit, world.LastCommit);
        Assert.Same(workbench, world.Main.Workbench);
        Assert.Single(workbench.OperationQueue.Entries);
    }

    [Fact]
    public void DetachWithPendingQueueResultIsRejectedByWorldCommandWithoutSideEffects()
    {
        var world = SealedWorld();
        var workbench = world.Main.Workbench!;
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        workbench.AddJar(jar);
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));
        workbench.OperationQueue.Enqueue(7, WorkbenchOperation.Fill(), jar);
        var applied = workbench.OperationQueue.TryExecuteHead();
        Assert.True(applied.Executed);
        Assert.Equal(1, workbench.OperationQueue.PendingResultCount);
        var version = world.Version;
        var generation = world.Main.Generation;
        var lastCommit = world.LastCommit;

        var result = world.TryDetachWorkbench(world.Main);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.PendingResults, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Equal(generation, world.Main.Generation);
        Assert.Same(lastCommit, world.LastCommit);
        Assert.Same(workbench, world.Main.Workbench);
        Assert.Equal(1, workbench.OperationQueue.PendingResultCount);
    }

    [Fact]
    public void DetachWithLockedJarIsRejectedWithoutSideEffects()
    {
        var world = SealedWorld();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 5;
        world.Main.Workbench!.AddJar(jar);
        var versionBefore = world.Version;
        var lastCommit = world.LastCommit;

        var result = world.TryDetachWorkbench(world.Main);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.LockedJars, result.SlotCode);
        Assert.Equal(versionBefore, world.Version);
        Assert.Same(lastCommit, world.LastCommit);
        Assert.Same(world.Main, world.Main.Workbench!.OwnerZone);
    }

    [Fact]
    public void DetachKeepsInstanceResourcesAndReattachRestoresThem()
    {
        var world = SealedWorld();
        var workbench = world.Secondary.Workbench!;
        workbench.TryAddLiquid(LiquidMark.Yang, 2);
        var jar = TestData.Jar("长");
        workbench.AddJar(jar);

        Assert.True(world.TryDetachWorkbench(world.Secondary).Accepted);
        Assert.Single(workbench.Jars);
        Assert.Equal(2, workbench.StoredLiquidCount);

        var attach = world.TryAttachWorkbench(world.Secondary, workbench);

        Assert.True(attach.Accepted);
        Assert.Single(world.Secondary.Jars);
        Assert.Equal(2, world.Secondary.StoredLiquidCount);
        Assert.Equal(3, world.Secondary.Generation);
    }

    [Fact]
    public void RejectedOffersProduceNoFact()
    {
        var world = SealedWorld();
        var commitCount = world.CommitEnvelopes.Count;

        Assert.False(world.TryAttachWorkbench(world.Main, TestData.MainWorkbench()).Accepted);
        Assert.False(world.TryDetachWorkbench(world.Resource).Accepted);

        Assert.Equal(commitCount, world.CommitEnvelopes.Count);
    }
}

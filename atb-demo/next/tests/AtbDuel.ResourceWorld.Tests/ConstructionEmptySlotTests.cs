using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 构造期空槽：Main/Secondary 是永久槽位，创建时可以为空，不依赖运行期 Detach。
/// 空槽从创建开始即关闭；之后可装配、可卸载；普通区域不得被误认为工作台槽位。
/// </summary>
public sealed class ConstructionEmptySlotTests
{
    private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] lines) =>
        new(type, new Dictionary<JarType, int>(
            lines.Select(line => new KeyValuePair<JarType, int>(
                new JarType(new ShapeId(line.Shape), line.Liquid),
                line.Count))));

    private static World EmptyWorld() => new(null, null);

    private static World MainOnlyWorld() => new(TestData.MainWorkbench(), null);

    private static World SecondaryOnlyWorld() => new(null, TestData.Secondary());

    [Fact]
    public void WorldCreatesWithBothSlotsEmpty()
    {
        var world = EmptyWorld();

        Assert.Equal(SlotState.Empty, world.Main.Slot);
        Assert.Equal(SlotState.Empty, world.Secondary.Slot);
        Assert.True(world.Main.IsWorkbenchSlot);
        Assert.True(world.Secondary.IsWorkbenchSlot);
        Assert.Null(world.Main.Workbench);
        Assert.Null(world.Secondary.Workbench);
        Assert.Equal(0, world.Version);
    }

    [Fact]
    public void WorldWithBothEmptySlotsCanSeal()
    {
        var world = EmptyWorld();

        var result = world.Seal();

        Assert.True(result.Accepted);
        Assert.True(world.IsSealed);
        Assert.Equal(TransitionKind.Seal, world.LastCommit!.Kind);
    }

    [Fact]
    public void WorldWithEmptyMainAndAttachedSecondaryCanSeal()
    {
        var world = SecondaryOnlyWorld();

        Assert.True(world.Seal().Accepted);
        Assert.Equal(SlotState.Empty, world.Main.Slot);
        Assert.Equal(SlotState.Occupied, world.Secondary.Slot);
    }

    [Fact]
    public void WorldWithAttachedMainAndEmptySecondaryCanSeal()
    {
        var world = MainOnlyWorld();

        Assert.True(world.Seal().Accepted);
        Assert.Equal(SlotState.Occupied, world.Main.Slot);
        Assert.Equal(SlotState.Empty, world.Secondary.Slot);
    }

    [Fact]
    public void WorldWithBothSlotsAttachedKeepsExistingBehavior()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.BootstrapAddJar(world.Resource, TestData.Jar("圆", LiquidMark.Yang));

        Assert.True(world.Seal().Accepted);

        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)), out var execution));
        scheduler.RunUntilIdle();

        Assert.Equal(ExecutionState.Delivered, execution!.State);
    }

    [Fact]
    public void EmptyMainMakesBothRoutesInfeasible()
    {
        var world = EmptyWorld();
        world.BootstrapAddJar(world.Resource, TestData.Jar("方"));
        Assert.True(world.Seal().Accepted);
        var orderA = Demand(OrderType.A, ("方", LiquidMark.Empty, 1));
        var orderB = Demand(OrderType.B, ("方", LiquidMark.Empty, 1));
        var monitor = new WorldMonitor(world, new[] { orderA, orderB });

        Assert.False(monitor.Readout(orderA).Feasible);
        Assert.False(monitor.Readout(orderB).Feasible);
        Assert.Contains(monitor.Readout(orderA).Missing, reason => reason.Contains("主工作台槽位为空"));
        Assert.Contains(monitor.Readout(orderB).Missing, reason => reason.Contains("主工作台槽位为空"));
    }

    [Fact]
    public void EmptySecondaryKeepsRouteAFeasibleAndRouteBInfeasible()
    {
        var world = MainOnlyWorld();
        world.BootstrapAddJar(world.Resource, TestData.Jar("圆", LiquidMark.Yang));
        Assert.True(world.Seal().Accepted);
        var orderA = Demand(OrderType.A, ("圆", LiquidMark.Yang, 1));
        var orderB = Demand(OrderType.B, ("圆", LiquidMark.Yang, 1));
        var monitor = new WorldMonitor(world, new[] { orderA, orderB });

        Assert.True(monitor.Readout(orderA).Feasible);
        Assert.False(monitor.Readout(orderB).Feasible);
        Assert.Contains(monitor.Readout(orderB).Missing, reason => reason.Contains("从工作台槽位为空"));
    }

    [Fact]
    public void EmptySlotsDoNotProduceNullReferenceWhenTicking()
    {
        var world = EmptyWorld();
        Assert.True(world.Seal().Accepted);
        var order = Demand(OrderType.A, ("圆", LiquidMark.Empty, 1));
        var scheduler = new WorldScheduler(world);
        var monitor = new WorldMonitor(world, new[] { order });

        var tick = scheduler.Tick();
        monitor.TickOnce();

        Assert.False(monitor.Readout(order).Feasible);
        Assert.Equal(0, tick.Pumped);
    }

    [Fact]
    public void BootstrapAddJarIntoEmptySlotIsRejectedWithoutSideEffects()
    {
        var world = EmptyWorld();
        var version = world.Version;

        var result = world.BootstrapAddJar(world.Main, TestData.Jar("圆"));

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Empty(world.Main.Jars);
    }

    [Fact]
    public void BootstrapAddLiquidIntoEmptySlotIsRejectedWithoutSideEffects()
    {
        var world = EmptyWorld();
        var version = world.Version;

        var result = world.BootstrapAddLiquid(world.Main, LiquidMark.Yang, 1);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Equal(0, world.Main.StoredLiquidCount);
    }

    [Fact]
    public void EmptySlotBecomesOccupiedThroughAttach()
    {
        var world = EmptyWorld();
        Assert.True(world.Seal().Accepted);
        var workbench = TestData.MainWorkbench(storedLiquidCount: 0);

        var result = world.TryAttachWorkbench(world.Main, workbench);

        Assert.True(result.Accepted);
        Assert.Equal(SlotState.Occupied, world.Main.Slot);
        Assert.Same(workbench, world.Main.Workbench);
        Assert.Same(world.Main, workbench.OwnerZone);
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "WorkbenchAttached");
    }

    [Fact]
    public void SchedulerWorksAfterAttachingToConstructionEmptyWorld()
    {
        var world = new World(null, null);
        world.BootstrapAddJar(world.Resource, TestData.Jar("圆"));
        Assert.True(world.Seal().Accepted);
        Assert.True(world.TryAttachWorkbench(world.Main, TestData.MainWorkbench()).Accepted);

        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)), out var execution));
        scheduler.RunUntilIdle();

        Assert.Equal(ExecutionState.Delivered, execution!.State);
    }

    [Fact]
    public void DetachAfterConstructionAttachPreservesInstanceResources()
    {
        var world = new World(null, null);
        Assert.True(world.Seal().Accepted);
        var workbench = TestData.MainWorkbench();
        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);
        Assert.True(world.TryAddJar(world.Main, TestData.Jar("圆")).Accepted);
        Assert.Single(workbench.Jars);

        var detach = world.TryDetachWorkbench(world.Main);

        Assert.True(detach.Accepted);
        Assert.Equal(SlotState.Empty, world.Main.Slot);
        Assert.Single(workbench.Jars);
        Assert.Null(workbench.OwnerZone);
    }

    [Fact]
    public void RejectedAttachAfterConstructionAttachLeavesNoSideEffects()
    {
        var world = EmptyWorld();
        Assert.True(world.Seal().Accepted);
        var attached = TestData.MainWorkbench();
        Assert.True(world.TryAttachWorkbench(world.Main, attached).Accepted);
        var version = world.Version;
        var commits = world.CommitEnvelopes.Count;
        var other = TestData.MainWorkbench();

        var result = world.TryAttachWorkbench(world.Main, other);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotOccupied, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Equal(commits, world.CommitEnvelopes.Count);
        Assert.Null(other.OwnerZone);
        Assert.Same(attached, world.Main.Workbench);
    }

    [Fact]
    public void OrdinaryZonesAreNotMistakenForWorkbenchSlots()
    {
        var world = EmptyWorld();
        Assert.True(world.Seal().Accepted);

        Assert.Equal(SlotState.NotWorkbenchSlot, world.Resource.Slot);
        Assert.Equal(SlotState.NotWorkbenchSlot, world.Order.Slot);
        Assert.False(world.Resource.IsWorkbenchSlot);
        Assert.False(world.Order.IsWorkbenchSlot);

        var attach = world.TryAttachWorkbench(world.Resource, TestData.MainWorkbench());
        var detach = world.TryDetachWorkbench(world.Resource);

        Assert.False(attach.Accepted);
        Assert.Equal(SlotRejectionCode.SlotNotSlot, attach.SlotCode);
        Assert.False(detach.Accepted);
        Assert.Equal(SlotRejectionCode.SlotNotSlot, detach.SlotCode);
    }

    [Fact]
    public void EmptySlotDoesNotAcceptRuntimeJar()
    {
        var world = EmptyWorld();
        Assert.True(world.Seal().Accepted);
        var version = world.Version;

        var result = world.TryAddJar(world.Main, TestData.Jar("圆"));

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Empty(world.Main.Jars);
    }
}

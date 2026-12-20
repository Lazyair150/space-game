using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0022 物理前置条件单一来源：模型路线边界、区 Check、移动通道逐个体判定
/// 共享同一组规则原语，且拒绝分类/消息不变。
/// </summary>
public sealed class PhysicalRuleSourceTests
{
    private static World TwoWayWorld()
    {
        var main = new Workbench(
            5, 6,
            [TestData.Shape("圆")], [TestData.Shape("方")],
            [LiquidMark.Yin, LiquidMark.Yang], LiquidMark.Yin, storedLiquidCount: 1);
        var secondary = new Workbench(
            3, 4,
            [TestData.Shape("长")], Array.Empty<ShapeId>(),
            [LiquidMark.Yin], LiquidMark.Yin, storedLiquidCount: 0);
        return new World(main, secondary);
    }

    [Fact]
    public void RouteBoundaryLimitsCoverTargetEmptySlotAndOrderLastSegment()
    {
        var world = TwoWayWorld();
        var closed = new World(TestData.MainWorkbench(), secondary: null, additionalJarTypeIds: null).Secondary;

        var resourceToMain = PhysicalRules.RouteBoundaryLimits(world.Resource, world.Main, toOrder: false);
        Assert.Equal(5, resourceToMain.JarCapacity);
        Assert.Equal(6, resourceToMain.LiquidCapacity);
        Assert.Contains(LiquidMark.Yin, resourceToMain.AcceptedLiquids);
        Assert.Contains(LiquidMark.Yang, resourceToMain.AcceptedLiquids);

        var resourceToClosed = PhysicalRules.RouteBoundaryLimits(world.Resource, closed, toOrder: false);
        Assert.Equal(0, resourceToClosed.JarCapacity);
        Assert.Equal(0, resourceToClosed.LiquidCapacity);
        Assert.Empty(resourceToClosed.AcceptedLiquids);

        var mainToOrder = PhysicalRules.RouteBoundaryLimits(world.Main, world.Order, toOrder: true);
        Assert.Equal(world.Main.Workbench!.JarCapacity, mainToOrder.JarCapacity);
        Assert.Equal(0, mainToOrder.LiquidCapacity);
        Assert.Empty(mainToOrder.AcceptedLiquids);

        var secondaryToOrder = PhysicalRules.RouteBoundaryLimits(world.Secondary, world.Order, toOrder: true);
        Assert.Equal(world.Secondary.Workbench!.JarCapacity, secondaryToOrder.JarCapacity);
    }

    [Fact]
    public void ModelWorldRouteBoundariesUseTheSamePhysicalRuleSource()
    {
        var world = TwoWayWorld();
        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("长"), LiquidMark.Empty)] = 1 });

        var model = ModelWorld.From(world, demand);
        var zones = world.RouteFor(OrderType.B);
        Assert.Equal(zones.Count - 1, model.Route.Count);
        for (var index = 0; index < model.Route.Count; index++)
        {
            var from = zones[index];
            var to = zones[index + 1];
            var limits = PhysicalRules.RouteBoundaryLimits(from, to, ReferenceEquals(to, world.Order));
            var boundary = model.Route[index];
            Assert.Equal(limits.JarCapacity, boundary.JarCapacity);
            Assert.Equal(limits.LiquidCapacity, boundary.LiquidCapacity);
            Assert.Equal(limits.AcceptedLiquids.OrderBy(value => value), boundary.AcceptedLiquids.OrderBy(value => value));
        }
    }

    [Fact]
    public void JarMoveRuleMatrixMatchesZoneAndMovementOutcomeClasses()
    {
        var source = new Zone("源", jarCapacity: 4);
        var target = new Zone("目标", jarCapacity: 1);
        var jar = TestData.Jar("圆");
        source.AddJar(jar);

        Assert.Equal(JarMoveCheck.None, PhysicalRules.CheckJarMove(source, target, jar, null));

        var closedSource = new Zone("空源", isWorkbenchSlot: true);
        Assert.Equal(JarMoveCheck.SourceSlotClosed, PhysicalRules.CheckJarMove(closedSource, target, jar, null));

        var closedTarget = new Zone("空目标", isWorkbenchSlot: true);
        Assert.Equal(JarMoveCheck.TargetSlotClosed, PhysicalRules.CheckJarMove(source, closedTarget, jar, null));

        Assert.Equal(
            JarMoveCheck.SourceMissing,
            PhysicalRules.CheckJarMove(source, target, TestData.Jar("方"), null));

        jar.ExecutionId = 3;
        Assert.Equal(
            JarMoveCheck.JarOccupiedByOtherExecution,
            PhysicalRules.CheckJarMove(source, target, jar, executionId: 2));
        Assert.Equal(
            JarMoveCheck.None,
            PhysicalRules.CheckJarMove(source, target, jar, executionId: 3));

        Assert.Equal(
            JarMoveCheck.DeclaredJarCapacityReached,
            PhysicalRules.CheckJarMove(source, target, jar, executionId: 3, declaredJarCapacity: 0));

        target.AddJar(TestData.Jar("方"));
        jar.ExecutionId = null;
        Assert.Equal(
            JarMoveCheck.TargetCapacityReached,
            PhysicalRules.CheckJarMove(source, target, jar, null, declaredJarCapacity: 10));

        // Zone Check 的拒绝分类与消息保持原样。
        var zoneTarget = new Zone("区目标", jarCapacity: 1);
        Assert.Contains("不含该 jar", source.CheckTransferJarTo(zoneTarget, TestData.Jar("方")).Reason);
        jar.ExecutionId = 3;
        var occupied = source.CheckTransferJarTo(zoneTarget, jar, executionId: 2);
        Assert.Equal(ZoneRejectKind.JarOccupiedByOtherExecution, occupied.Kind);
        Assert.Contains("正被占用", occupied.Reason);
        jar.ExecutionId = null;
        zoneTarget.AddJar(TestData.Jar("方"));
        var full = source.CheckTransferJarTo(zoneTarget, jar);
        Assert.False(full.Accepted);
        Assert.Equal(ZoneRejectKind.Other, full.Kind);
        Assert.Contains("容量不足", full.Reason);
    }

    [Fact]
    public void LiquidAcceptancePredicateMatchesZoneAndBoundaryCapacityChecks()
    {
        var zone = new Zone("液区", liquidCapacity: 3, acceptedLiquids: [LiquidMark.Yin, LiquidMark.Yang]);
        Assert.True(zone.CanAcceptLiquid(LiquidMark.Yin));
        Assert.Equal(
            zone.CanAcceptLiquid(LiquidMark.Yin),
            PhysicalRules.CanAcceptLiquid(zone, LiquidMark.Yin, 1, zone.LiquidCapacity, zone.AcceptedLiquids));
        Assert.False(PhysicalRules.CanAcceptLiquid(zone, LiquidMark.Empty, 1, zone.LiquidCapacity, zone.AcceptedLiquids));
        Assert.False(PhysicalRules.CanAcceptLiquid(zone, LiquidMark.Yin, 4, zone.LiquidCapacity, zone.AcceptedLiquids));

        Assert.True(zone.TryAddLiquid(LiquidMark.Yin, 3));
        Assert.False(zone.CanAcceptLiquid(LiquidMark.Yin));
        Assert.True(PhysicalRules.HasLiquidCapacity(zone, 0, zone.LiquidCapacity));
        Assert.False(PhysicalRules.HasLiquidCapacity(zone, 1, zone.LiquidCapacity));

        var workbench = TestData.MainWorkbench(storedLiquidType: LiquidMark.Yin, storedLiquidCount: 0);
        var workbenchZone = new Zone("工作台区", workbench);
        Assert.True(PhysicalRules.CanAcceptLiquid(workbenchZone, LiquidMark.Yin, 1, workbenchZone.LiquidCapacity, workbenchZone.AcceptedLiquids));
        Assert.False(PhysicalRules.CanAcceptLiquid(workbenchZone, LiquidMark.Yang, 1, workbenchZone.LiquidCapacity, workbenchZone.AcceptedLiquids));
    }
}

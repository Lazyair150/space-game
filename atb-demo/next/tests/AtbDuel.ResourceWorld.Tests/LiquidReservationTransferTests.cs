using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class LiquidReservationTransferTests
{
    [Fact]
    public void SingleUnitReservedLiquidTransferRejectionPreservesRemainingReservation()
    {
        var source = new Zone("资源区", liquidCapacity: 4);
        var target = new Zone("主工作台区", liquidCapacity: 1);
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 11));

        var first = source.CheckTransferReservedLiquidTo(target, LiquidMark.Yang, executionId: 11);
        Assert.True(first.Accepted);
        Assert.True(first.ConsumesReservation);
        Assert.True(source.ApplyTransferReservedLiquidTo(
            target, LiquidMark.Yang, executionId: 11, consumesReservation: first.ConsumesReservation));

        Assert.Equal(1, source.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, source.ReservedLiquidCountFor(11, LiquidMark.Yang));
        Assert.Equal(1, target.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, target.ReservedLiquidCountFor(11, LiquidMark.Yang));

        var blocked = source.CheckTransferReservedLiquidTo(target, LiquidMark.Yang, executionId: 11);
        Assert.False(blocked.Accepted);
        Assert.Contains("容量不足", blocked.Reason);
        Assert.Equal(1, source.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, source.ReservedLiquidCountFor(11, LiquidMark.Yang));
        Assert.Equal(1, target.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, target.ReservedLiquidCountFor(11, LiquidMark.Yang));

        Assert.Equal(1, source.ReleaseAllLiquidReservations(11));
        Assert.Equal(1, target.ReleaseAllLiquidReservations(11));
        Assert.Equal(0, source.ReservedLiquidCount);
        Assert.Equal(0, target.ReservedLiquidCount);
    }

    [Fact]
    public void ReservedLiquidTransferCannotConsumeAnotherExecutionsReservation()
    {
        var source = new Zone("资源区", liquidCapacity: 4);
        var target = new Zone("主工作台区", liquidCapacity: 4);
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 11));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 22));

        var first = source.CheckTransferReservedLiquidTo(target, LiquidMark.Yang, executionId: 11);
        Assert.True(first.Accepted);
        Assert.True(first.ConsumesReservation);
        Assert.True(source.ApplyTransferReservedLiquidTo(
            target, LiquidMark.Yang, executionId: 11, consumesReservation: first.ConsumesReservation));

        Assert.Equal(1, source.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, source.ReservedLiquidCountFor(22, LiquidMark.Yang));
        Assert.Equal(0, source.ReservedLiquidCountFor(11, LiquidMark.Yang));
        Assert.Equal(1, target.ReservedLiquidCountFor(11, LiquidMark.Yang));

        var cannotBorrow = source.CheckTransferReservedLiquidTo(target, LiquidMark.Yang, executionId: 11);
        Assert.False(cannotBorrow.Accepted);
        Assert.Contains("已被预留", cannotBorrow.Reason);
        Assert.Equal(1, source.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, source.ReservedLiquidCountFor(22, LiquidMark.Yang));

        var second = source.CheckTransferReservedLiquidTo(target, LiquidMark.Yang, executionId: 22);
        Assert.True(second.Accepted);
        Assert.True(second.ConsumesReservation);
        Assert.True(source.ApplyTransferReservedLiquidTo(
            target, LiquidMark.Yang, executionId: 22, consumesReservation: second.ConsumesReservation));

        Assert.Equal(0, source.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, target.ReservedLiquidCountFor(11, LiquidMark.Yang));
        Assert.Equal(1, target.ReservedLiquidCountFor(22, LiquidMark.Yang));
        Assert.Equal(2, target.LiquidCount(LiquidMark.Yang));
    }

    [Fact]
    public void PartialJarGateKeepsRequestedLiquidBatchWhole()
    {
        // 放闸改走通道后，"jar 因容量少移动、散装液仍整批移动"的语义由通道处理实现。
        var world = new World(
            new Workbench(
                2,
                2,
                new[] { TestData.Shape("圆") },
                Array.Empty<ShapeId>(),
                new[] { LiquidMark.Yang },
                LiquidMark.Yang,
                0),
            TestData.Secondary());

        var firstJar = TestData.Jar("圆");
        var secondJar = TestData.Jar("圆");
        world.Resource.AddJar(firstJar);
        world.Resource.AddJar(secondJar);
        world.Main.AddJar(TestData.Jar("方"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 11));

        var outcome = world.RegisterMovement(
            MovementBoundary.ResourceToMain,
            MovementOrigin.ExecutionGate,
            executionId: 11,
            gateIndex: 0,
            logicalActionId: "test:partial-jar-gate",
            jars: new[] { firstJar, secondJar },
            liquidType: LiquidMark.Yang,
            liquidCount: 2,
            boundaryJarCapacity: 2,
            boundaryLiquidCapacity: 2,
            boundaryAcceptedLiquids: new HashSet<LiquidMark> { LiquidMark.Yang });
        Assert.True(outcome.Accepted, outcome.Result.Message);

        // 登记是纯排队：不得提前移动资源或改写预留账本。
        Assert.Equal(2, world.Resource.Jars.Count);
        Assert.Single(world.Main.Jars);
        Assert.Equal(2, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(2, world.Resource.ReservedLiquidCountFor(11, LiquidMark.Yang));
        Assert.Equal(0, world.Main.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(11, LiquidMark.Yang));

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.True(result!.Partial);
        Assert.Equal(nameof(StopReason.TargetJarCapacityReached), result.StopReason);
        Assert.Equal(1, result.MovedJarCount);
        Assert.Equal(2, result.LiquidMoved);
        Assert.Equal(2, result.SourceReservedConsumed);
        Assert.Same(firstJar, Assert.Single(result.Moves).Jar);
    }
}

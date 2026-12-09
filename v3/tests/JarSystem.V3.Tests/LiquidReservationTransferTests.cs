using JarSystem.V3.Core.Domain;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class LiquidReservationTransferTests
{
    [Fact]
    public void PartialReservedLiquidTransferPreservesUnmovedSourceReservation()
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
}

using System.Collections.Generic;
using System.Linq;
using JarSystem.V3.Core.Domain;
using Xunit;

namespace JarSystem.V3.Tests;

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
        var source = new Zone(
            "资源区",
            jarCapacity: 4,
            liquidCapacity: 4,
            acceptedLiquids: new[] { LiquidMark.Yang });
        var target = new Zone(
            "主工作台区",
            jarCapacity: 2,
            liquidCapacity: 2,
            acceptedLiquids: new[] { LiquidMark.Yang });
        var firstJar = TestData.Jar("圆");
        var secondJar = TestData.Jar("圆");
        source.AddJar(firstJar);
        source.AddJar(secondJar);
        target.AddJar(TestData.Jar("方"));
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 11));

        var available = source.AvailableLiquidCountFor(LiquidMark.Yang) +
                        source.ReservedLiquidCountFor(11, LiquidMark.Yang);
        var outcome = CommitExpanders.ExpandGate(
            "资源区",
            "主工作台区",
            source,
            target,
            jarCapacity: 2,
            liquidCapacity: 2,
            acceptedLiquids: new HashSet<LiquidMark> { LiquidMark.Yang },
            requested: new[] { firstJar, secondJar },
            liquidType: LiquidMark.Yang,
            liquidCount: 2,
            executionId: 11,
            availableLiquid: available);

        var expansion = Assert.IsType<ExpansionResult>(outcome.Result);
        Assert.True(expansion.Partial);
        Assert.Equal(StopReason.TargetJarCapacityReached, expansion.StopReason);
        Assert.Same(firstJar, Assert.Single(expansion.Ops.OfType<JarTransferOp>()).Jar);
        Assert.Equal(2, Assert.Single(expansion.Ops.OfType<ReservedLiquidTransferOp>()).Count);

        // ExpandGate 是纯展开：预检结果不应提前移动资源或改写预留账本。
        Assert.Equal(2, source.Jars.Count);
        Assert.Single(target.Jars);
        Assert.Equal(2, source.LiquidCount(LiquidMark.Yang));
        Assert.Equal(2, source.ReservedLiquidCountFor(11, LiquidMark.Yang));
        Assert.Equal(0, target.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, target.ReservedLiquidCountFor(11, LiquidMark.Yang));
    }
}

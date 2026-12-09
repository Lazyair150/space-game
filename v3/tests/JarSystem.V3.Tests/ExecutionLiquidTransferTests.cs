using System;
using System.Collections.Generic;
using System.Linq;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class ExecutionLiquidTransferTests
{
    private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(type, counts);
    }

    [Fact]
    public void ReservedResourceLiquidFollowsGateAndIsConsumedByWorkbenchOperation()
    {
        var main = new Workbench(
            7,
            7,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            0);
        var world = new World(main, TestData.Secondary());
        var sourceJar = TestData.Jar("圆");
        world.Resource.AddJar(sourceJar);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(
            world,
            Demand(OrderType.A, ("圆", LiquidMark.Yang, 1)));
        var executionId = execution.ExecutionId!.Value;

        Assert.Equal(1, world.Resource.ReservedLiquidCountFor(executionId, LiquidMark.Yang));
        Assert.Equal(0, world.Main.ReservedLiquidCountFor(executionId, LiquidMark.Yang));

        Assert.Equal(ExecutionState.Delivered, execution.Run());

        var gate = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.GateOpened && item.Liquid is { Moved: > 0 });
        Assert.Equal(1, gate.Liquid!.Moved);
        Assert.Contains(gate.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Resource) &&
            change.Type == LiquidMark.Yang &&
            change.Consumed == 1 &&
            change.Remaining == 0);
        Assert.Contains(gate.LiquidReservationChanges!, change =>
            ReferenceEquals(change.Zone, world.Main) &&
            change.Type == LiquidMark.Yang &&
            change.Reserved == 1 &&
            change.Remaining == 1);

        var operation = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        var consumed = Assert.Single(operation.LiquidReservationChanges!);
        Assert.Same(world.Main, consumed.Zone);
        Assert.Equal(LiquidMark.Yang, consumed.Type);
        Assert.Equal(1, consumed.Consumed);
        Assert.Equal(0, consumed.Remaining);

        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), sourceJar.Type);
        Assert.Equal(0, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.LiquidCount(LiquidMark.Yang));
        Assert.All(
            new[] { world.Resource, world.Main, world.Secondary, world.Order },
            zone => Assert.Equal(0, zone.ReservedLiquidCountFor(executionId)));
    }
}

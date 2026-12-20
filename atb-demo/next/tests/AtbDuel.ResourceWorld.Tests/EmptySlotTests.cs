using System.Collections.Generic;
using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// WB-03：空槽位对资源进入、离开、经过的约束。
/// 策略：创建世界 → 封存 → 卸载 Main 槽位的工作台 → 得到 Empty 槽位。
/// </summary>
public sealed class EmptySlotTests
{
    private const int BeforeDetachVersion = 0;

    private static (World World, Zone Slot) EmptyMainSlot()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        Assert.Equal(BeforeDetachVersion, world.Version);
        Assert.True(world.Seal().Accepted);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        Assert.Equal(SlotState.Empty, world.Main.Slot);
        return (world, world.Main);
    }

    private static Jar EmptyJar(string shape = "圆") =>
        new(new JarType(new ShapeId(shape), LiquidMark.Empty));

    [Fact]
    public void AddingJarIntoEmptySlotIsRejectedWithoutSideEffects()
    {
        var (world, slot) = EmptyMainSlot();
        var version = world.Version;

        var result = world.TryAddJar(slot, EmptyJar());

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.InvalidState, result.Rejection);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Empty(slot.Jars);
    }

    [Fact]
    public void AddingLiquidIntoEmptySlotIsRejectedWithoutSideEffects()
    {
        var (world, slot) = EmptyMainSlot();
        var version = world.Version;

        var result = world.TryAddLiquid(slot, LiquidMark.Yang, 1);

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.InvalidState, result.Rejection);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
        Assert.Equal(0, slot.StoredLiquidCount);
    }

    [Fact]
    public void RemovingJarFromEmptySlotIsRejected()
    {
        var (world, slot) = EmptyMainSlot();
        var version = world.Version;

        var result = world.TryRemoveJar(slot, EmptyJar());

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
    }

    [Fact]
    public void RemovingLiquidFromEmptySlotIsRejected()
    {
        var (world, slot) = EmptyMainSlot();
        var version = world.Version;

        var result = world.TryRemoveLiquid(slot, 1);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Equal(version, world.Version);
    }

    [Fact]
    public void TransferringJarFromEmptySlotIsRejected()
    {
        var (world, slot) = EmptyMainSlot();
        var jar = EmptyJar();
        world.Resource.AddJar(jar);

        var result = world.TryTransferJar(slot, world.Resource, jar);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Contains(jar, world.Resource.Jars);
    }

    [Fact]
    public void TransferringJarIntoEmptySlotIsRejected()
    {
        var (world, slot) = EmptyMainSlot();
        var jar = EmptyJar();
        world.Resource.AddJar(jar);

        var result = world.TryTransferJar(world.Resource, slot, jar);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
        Assert.Contains(jar, world.Resource.Jars);
        Assert.Empty(slot.Jars);
    }

    [Fact]
    public void TransferringLiquidFromEmptySlotIsRejected()
    {
        var (world, slot) = EmptyMainSlot();

        var result = world.TryTransferLiquid(slot, world.Resource, LiquidMark.Yang);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.SlotEmpty, result.SlotCode);
    }

    [Fact]
    public void EmptySlotRejectsDirectJarAdd()
    {
        var (_, slot) = EmptyMainSlot();

        var exception = Assert.Throws<InvalidOperationException>(() => slot.AddJar(EmptyJar()));

        Assert.Contains("空槽位", exception.Message);
        Assert.Empty(slot.Jars);
    }

    [Fact]
    public void EmptySlotAcceptsNothingAndReportsEmpty()
    {
        var (_, slot) = EmptyMainSlot();

        Assert.Equal(SlotState.Empty, slot.Slot);
        Assert.False(slot.CanAcceptJar(EmptyJar()));
        Assert.False(slot.CanAcceptLiquid(LiquidMark.Yang));
        Assert.False(slot.CanAcceptLiquid(LiquidMark.Yin));
    }

    [Fact]
    public void ReattachingWorkbenchReopensSlotForResources()
    {
        var (world, slot) = EmptyMainSlot();

        Assert.True(world.TryAttachWorkbench(slot, TestData.MainWorkbench(storedLiquidCount: 0)).Accepted);
        Assert.Equal(SlotState.Occupied, slot.Slot);

        var result = world.TryAddJar(slot, EmptyJar());
        Assert.True(result.Accepted, result.Message);
        Assert.Single(slot.Jars);
    }
}

using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>P1b：Workbench 级资源命令、按身份寻址与 R1 预留账本。</summary>
public sealed class WorkbenchResourceTests
{
    [Fact]
    public void WorkbenchCommandsAddAndRemoveJar()
    {
        var main = TestData.MainWorkbench();
        var world = Sealed(main);
        var jar = TestData.Jar("圆");

        Assert.True(world.TryAddJarToWorkbench(main.Id, jar).Accepted);
        Assert.Contains(jar, main.Jars);

        Assert.True(world.TryRemoveJarFromWorkbench(main.Id, jar).Accepted);
        Assert.DoesNotContain(jar, main.Jars);
    }

    [Fact]
    public void WorkbenchCommandsRejectUninstalledIdentity()
    {
        var world = Sealed();
        var workbench = TestData.MainWorkbench();
        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        var version = world.Version;

        var result = world.TryAddJarToWorkbench(workbench.Id, TestData.Jar("圆"));

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.InvalidState, result.Rejection);
        Assert.Equal(version, world.Version);
        Assert.Empty(workbench.Jars);
    }

    [Fact]
    public void JarTransferUsesZoneAndWorkbenchAsAddresses()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var world = new World(main, null);
        var jar = TestData.Jar("圆");
        Assert.True(world.BootstrapAddJar(world.Resource, jar).Accepted);
        Assert.True(world.Seal().Accepted);

        Assert.True(world.TryTransferJar(
            ResourceRef.FromZone(world.Resource),
            ResourceRef.FromWorkbench(main.Id),
            jar).Accepted);
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));
        Assert.Contains(jar, main.Jars);
        Assert.Empty(world.Resource.Jars);

        Assert.True(world.TryTransferJar(
            ResourceRef.FromWorkbench(main.Id),
            ResourceRef.FromZone(world.Resource),
            jar).Accepted);
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Main, world.Resource));
        Assert.Contains(jar, world.Resource.Jars);
        Assert.Empty(main.Jars);
    }

    [Fact]
    public void CrossZoneJarTransferCreatesOneWorldCommit()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 0);
        var world = new World(main, null);
        var jar = TestData.Jar("圆");
        Assert.True(world.BootstrapAddJar(world.Resource, jar).Accepted);
        Assert.True(world.Seal().Accepted);
        var version = world.Version;

        var result = world.TryTransferJar(
            ResourceRef.FromZone(world.Resource),
            ResourceRef.FromWorkbench(main.Id),
            jar);

        Assert.True(result.Accepted);
        Assert.NotNull(result.MovementRegistrationId);
        Assert.Equal(0, result.MovementChannelPosition);
        Assert.Equal(version, world.Version);
        Assert.Equal(TransitionKind.MovementRegistered, world.LastCommit!.Kind);

        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));
        Assert.Equal(version + 2, world.Version);
        Assert.Equal(TransitionKind.MovementProcessed, world.LastCommit!.Kind);
        Assert.Equal(2, world.LastCommit.ChangedZones.Count);
        Assert.Contains(world.LastCommit.Facts, fact => fact.Kind == "JarTransferred");
    }

    [Fact]
    public void LiquidTransferUsesZoneAndWorkbenchAsAddresses()
    {
        var main = TestData.MainWorkbench(liquidCapacity: 4, storedLiquidCount: 1);
        var world = new World(main, null);
        Assert.True(world.BootstrapAddLiquid(world.Resource, LiquidMark.Yang, 3).Accepted);
        Assert.True(world.Seal().Accepted);

        Assert.True(world.TryTransferLiquid(
            ResourceRef.FromZone(world.Resource),
            ResourceRef.FromWorkbench(main.Id),
            LiquidMark.Yang).Accepted);
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));

        Assert.Equal(2, main.StoredLiquidCount);
        Assert.Equal(2, world.Resource.StoredLiquidCount);
    }

    [Fact]
    public void CrossZoneLiquidTransferCreatesOneWorldCommit()
    {
        var main = TestData.MainWorkbench(liquidCapacity: 4, storedLiquidCount: 1);
        var world = new World(main, null);
        Assert.True(world.BootstrapAddLiquid(world.Resource, LiquidMark.Yang, 2).Accepted);
        Assert.True(world.Seal().Accepted);
        var version = world.Version;

        var result = world.TryTransferLiquid(
            ResourceRef.FromZone(world.Resource),
            ResourceRef.FromWorkbench(main.Id),
            LiquidMark.Yang);

        Assert.True(result.Accepted);
        Assert.NotNull(result.MovementRegistrationId);
        Assert.Equal(0, result.MovementChannelPosition);
        Assert.Equal(version, world.Version);
        Assert.Equal(TransitionKind.MovementRegistered, world.LastCommit!.Kind);

        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));
        Assert.Equal(version + 2, world.Version);
        Assert.Equal(TransitionKind.MovementProcessed, world.LastCommit!.Kind);
        Assert.Equal(2, world.LastCommit.ChangedZones.Count);
        Assert.Contains(world.LastCommit.Facts, fact => fact.Kind == "LiquidTransferred");
    }

    [Fact]
    public void JarTransfersBetweenWorkbenches()
    {
        var main = TestData.MainWorkbench();
        var secondary = TestData.Secondary();
        var world = new World(main, secondary);
        var jar = TestData.Jar("圆");
        Assert.True(world.BootstrapAddJar(world.Main, jar).Accepted);
        Assert.True(world.Seal().Accepted);

        Assert.True(world.TryTransferJar(
            ResourceRef.FromWorkbench(main.Id),
            ResourceRef.FromWorkbench(secondary.Id),
            jar).Accepted);
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Main, world.Secondary));

        Assert.Contains(jar, secondary.Jars);
        Assert.Empty(main.Jars);
    }

    [Fact]
    public void ReservedLiquidLivesOnWorkbenchAndBlocksDetach()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 2);
        var world = Sealed(main);
        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));

        Assert.Equal(1, main.ReservedLiquidCount);
        Assert.Equal(1, main.AvailableLiquidCount);
        Assert.Equal(1, world.Main.ReservedLiquidCountFor(7));

        var version = world.Version;
        var detach = world.TryDetachWorkbench(world.Main);
        Assert.False(detach.Accepted);
        Assert.Equal(SlotRejectionCode.Reservations, detach.SlotCode);
        Assert.Equal(version, world.Version);

        Assert.Equal(1, world.Main.ReleaseAllLiquidReservations(7));
        Assert.Equal(0, main.ReservedLiquidCount);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
    }

    [Fact]
    public void ReservationsAreIsolatedPerWorkbench()
    {
        var main = TestData.MainWorkbench(storedLiquidCount: 2);
        var secondary = TestData.Secondary(storedLiquidCount: 2);
        var world = new World(main, secondary);
        Assert.True(world.Seal().Accepted);

        Assert.True(world.Main.TryReserveLiquid(LiquidMark.Yang, 1, 3));

        Assert.Equal(1, main.ReservedLiquidCount);
        Assert.Equal(0, secondary.ReservedLiquidCount);
        Assert.Equal(0, world.Secondary.ReservedLiquidCountFor(3));
    }

    [Fact]
    public void AttachedWorkbenchParticipatesInScheduling()
    {
        var world = Sealed();
        var workbench = TestData.MainWorkbench();
        Assert.True(world.TryAttachWorkbench(world.Main, workbench).Accepted);

        var scheduler = new WorldScheduler(world);
        var tick = scheduler.Tick();

        Assert.Equal(0, tick.Pumped);
        Assert.False(tick.Blocked);
        Assert.Single(world.InstalledWorkbenches);
    }

    private static World Sealed(Workbench? main = null)
    {
        var world = new World(main, null);
        var result = world.Seal();
        Assert.True(result.Accepted, result.Message);
        return world;
    }
}

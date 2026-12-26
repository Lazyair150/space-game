using AtbDuel.Characters;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class V3DomainBackendTests
{
    private static CharacterDomainSetup Setup(
        int capacity = 4,
        IReadOnlyList<LiquidKind>? accepted = null,
        LiquidKind initialLiquid = LiquidKind.Empty,
        int initialCount = 0,
        IReadOnlyList<CharacterInitialJar>? initialJars = null)
        => DomainFixtures.Setup(
            role: DomainFixtures.Role(capacity: capacity),
            jarCapacity: capacity,
            liquidCapacity: capacity,
            accepted: accepted ?? [LiquidKind.Yin, LiquidKind.Yang],
            initialLiquid: initialLiquid,
            initialCount: initialCount,
            initialJars: initialJars);

    private static OrderModuleDefinition Order(string shape = "wood", LiquidKind liquid = LiquidKind.Yin, int count = 1)
        => DomainFixtures.Order("order-v3", (shape, liquid, count));

    [Fact]
    public void V3_backend_bootstraps_resource_zone_and_maps_liquids_and_jars()
    {
        using var domain = CharacterDomain.Create(
            Setup(capacity: 4, initialLiquid: LiquidKind.Yin, initialCount: 1),
            V3DomainBackendFactory.Default);
        Assert.Equal("v3-session", domain.BackendId);

        var initial = domain.CaptureResource();
        Assert.Equal(4, initial.JarCapacity);
        Assert.Equal(4, initial.LiquidCapacity);
        Assert.Equal(0, initial.JarCount);
        Assert.Contains(initial.LiquidStocks, s => s.Liquid == LiquidKind.Yin && s.Count == 1);

        var jarProducer = domain.CreateProducer(DomainFixtures.Producer(shape: "wood", liquid: LiquidKind.Yin, interval: 1, amount: 1, buffer: 1));
        Assert.True(domain.Install(jarProducer.Id).Accepted);
        var liquidProducer = domain.CreateProducer(DomainFixtures.LiquidProducer(liquid: LiquidKind.Yang, interval: 1, amount: 1, buffer: 2));
        Assert.True(domain.Install(liquidProducer.Id).Accepted);

        domain.OnWorldTickEnd(1);
        var afterTick1 = domain.CaptureResource();
        Assert.Equal(1, afterTick1.JarCount);
        Assert.Contains(afterTick1.LiquidStocks, s => s.Liquid == LiquidKind.Yin && s.Count == 1);
        Assert.Contains(afterTick1.LiquidStocks, s => s.Liquid == LiquidKind.Yang && s.Count == 1);

        domain.OnWorldTickEnd(2);
        var afterTick2 = domain.CaptureResource();
        Assert.Equal(2, afterTick2.JarCount);
        Assert.Contains(afterTick2.LiquidStocks, s => s.Liquid == LiquidKind.Yang && s.Count == 2);
        Assert.True(afterTick2.BackendVersion > initial.BackendVersion);
    }

    [Fact]
    public void Character_domain_bootstraps_mixed_five_shape_jars_with_yin_yang_and_empty_liquids()
    {
        var initialJars = new[]
        {
            new CharacterInitialJar(DomainFixtures.Wood, LiquidKind.Yin),
            new CharacterInitialJar(DomainFixtures.Fire, LiquidKind.Yang),
            new CharacterInitialJar(DomainFixtures.Earth, LiquidKind.Empty),
            new CharacterInitialJar(DomainFixtures.Metal, LiquidKind.Yin),
            new CharacterInitialJar(DomainFixtures.Water, LiquidKind.Yang),
        };
        using var domain = CharacterDomain.Create(
            Setup(capacity: 5, initialJars: initialJars),
            V3DomainBackendFactory.Default);

        var snapshot = domain.CaptureResourceDetails()!;
        var resource = snapshot.Zones.Single(zone => zone.Zone == 0);
        Assert.Equal(5, domain.CaptureResource().JarCount);
        Assert.Equal(
            DomainFixtures.Shapes.Shapes.Select(shape => shape.Name).OrderBy(shape => shape, StringComparer.Ordinal),
            resource.Jars.Select(jar => jar.Shape).OrderBy(shape => shape, StringComparer.Ordinal));
        Assert.Contains(resource.Jars, jar => jar.Liquid == LiquidKind.Empty);
        Assert.Contains(resource.Jars, jar => jar.Liquid == LiquidKind.Yin);
        Assert.Contains(resource.Jars, jar => jar.Liquid == LiquidKind.Yang);
    }

    [Fact]
    public void V3_workbench_install_maps_to_slots_and_rejects_occupied_slot()
    {
        using var domain = CharacterDomain.Create(Setup(), V3DomainBackendFactory.Default);
        var first = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-1", DomainFixtures.Wood));
        var second = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-2", DomainFixtures.Fire));
        var secondary = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Secondary, "wb-3", DomainFixtures.Water));

        Assert.True(domain.Install(first.Id).Accepted);
        var conflict = domain.Install(second.Id);
        Assert.False(conflict.Accepted);
        Assert.Equal(DomainRejectCode.BackendRejected, conflict.Reject);
        Assert.NotNull(conflict.Detail);
        Assert.False(second.Installed);
        Assert.Null(second.Handle);

        var version = domain.AssemblyVersion;
        Assert.True(domain.Install(secondary.Id).Accepted);
        Assert.Equal(version + 1, domain.AssemblyVersion);
        Assert.True(domain.Uninstall(first.Id).Accepted);
        Assert.True(domain.Install(second.Id).Accepted);
        Assert.NotNull(second.Handle);
    }

    [Fact]
    public void V3_order_readout_and_macro_deliver_inside_the_embedded_world()
    {
        using var domain = CharacterDomain.Create(Setup(capacity: 4), V3DomainBackendFactory.Default);
        var workbench = domain.CreateWorkbench(new WorkbenchModuleDefinition(
            "wb-main",
            WorkbenchSlot.Main,
            6,
            6,
            [DomainFixtures.Wood],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            0));
        var producer = domain.CreateProducer(DomainFixtures.Producer(shape: "wood", liquid: LiquidKind.Yin, interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(Order());

        Assert.True(domain.Install(workbench.Id).Accepted);
        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);
        Assert.Equal(4, domain.AssemblyVersion);
        Assert.False(domain.FindReadout(order.Id)!.Feasible);

        domain.OnWorldTickEnd(1);
        var readout = domain.FindReadout(order.Id)!;
        Assert.True(readout.Feasible);
        Assert.Equal(1, readout.TotalJars);
        Assert.Equal(2, readout.PlannerCost);
        Assert.Equal(1, readout.Stamp.WorldTick);
        Assert.Equal(4, readout.Stamp.AssemblyVersion);
        var resourceAfterTick = domain.CaptureResource();
        Assert.Equal(1, resourceAfterTick.JarCount);
        Assert.Equal(resourceAfterTick.BackendVersion, readout.Stamp.BackendVersion);

        var macro = domain.ExecuteOrderMacro(order.Id, 64);
        Assert.True(macro.Accepted);
        Assert.Null(macro.Reject);
        Assert.NotNull(macro.Execution);
        Assert.Equal(OrderMacroOutcome.Delivered, macro.Execution!.Outcome);
        Assert.Equal(1, macro.Execution.DeliveredJars);
        Assert.Equal(1, macro.Execution.TotalJars);
        Assert.True(macro.Execution.EventCount > 0);
        Assert.True(macro.Execution.ActualCost >= 0);
        Assert.Equal(1, domain.LastWorldTick);
        Assert.Equal(4, domain.AssemblyVersion);

        var resourceAfterMacro = domain.CaptureResource();
        Assert.Equal(0, resourceAfterMacro.JarCount);
        var refreshed = domain.FindReadout(order.Id)!;
        Assert.False(refreshed.Feasible);
        Assert.Equal(resourceAfterMacro.BackendVersion, refreshed.Stamp.BackendVersion);
        Assert.Equal(4, refreshed.Stamp.AssemblyVersion);
    }

    [Fact]
    public void V3_adapter_reports_not_started_and_bounds_scheduler_ticks()
    {
        var setup = Setup(capacity: 4);
        using var backend = new V3DomainBackend(new CharacterDomainBackendSpec(DomainFixtures.Shapes, setup));
        var order = Order();

        var infeasible = backend.PreviewOrder(order);
        Assert.False(infeasible.Feasible);
        Assert.NotNull(infeasible.ErrorCode);
        var notStarted = backend.ExecuteOrder(order, 8);
        Assert.Equal(OrderMacroOutcome.NotStarted, notStarted.Outcome);
        Assert.NotNull(notStarted.ErrorCode);
        Assert.Throws<ArgumentOutOfRangeException>(() => backend.ExecuteOrder(order, 0));

        var workbench = backend.InstallWorkbench(new WorkbenchModuleDefinition(
            "wb-main",
            WorkbenchSlot.Main,
            6,
            6,
            [DomainFixtures.Wood],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            0));
        Assert.True(workbench.Accepted);
        Assert.NotNull(workbench.Handle);
        Assert.True(backend.AddJar(DomainFixtures.Wood, LiquidKind.Yin));

        var feasible = backend.PreviewOrder(order);
        Assert.True(feasible.Feasible);
        Assert.Equal(1, feasible.TotalJars);
        Assert.Equal(2, feasible.PlannerCost);

        var bounded = backend.ExecuteOrder(order, 1);
        Assert.Contains(bounded.Outcome, new[] { OrderMacroOutcome.LimitReached, OrderMacroOutcome.Blocked });
        Assert.NotNull(bounded.ErrorCode);

        var delivered = backend.ExecuteOrder(order, 64);
        Assert.Equal(OrderMacroOutcome.Delivered, delivered.Outcome);
        Assert.Equal(1, delivered.DeliveredJars);
        Assert.True(backend.RemoveWorkbench(workbench.Handle!.Value));
        Assert.False(backend.RemoveWorkbench(workbench.Handle!.Value));
    }

    [Fact]
    public void V3_backend_backpressure_and_freeze_do_not_rewrite_embedded_world()
    {
        using var domain = CharacterDomain.Create(Setup(capacity: 1), V3DomainBackendFactory.Default);
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 2, buffer: 2));
        Assert.True(domain.Install(producer.Id).Accepted);

        domain.OnWorldTickEnd(1);
        Assert.Equal(1, domain.CaptureResource().JarCount);
        Assert.Equal(1, producer.Buffered);
        Assert.Contains(domain.Events, e => e is ProducerDeliveryBlockedEvent { Buffered: 1 });

        var before = domain.CaptureResource();
        var eventsBefore = domain.Events.Count;
        Assert.True(domain.Freeze("unit-died"));
        Assert.Equal(before, domain.CaptureResource());
        Assert.Equal(eventsBefore + 1, domain.Events.Count);

        domain.OnWorldTickEnd(2);
        Assert.Equal(1, domain.LastWorldTick);
        Assert.Equal(before, domain.CaptureResource());
        Assert.Equal(eventsBefore + 1, domain.Events.Count);
        Assert.Equal(DomainRejectCode.DomainFrozen, domain.Uninstall(producer.Id).Reject);
    }
}

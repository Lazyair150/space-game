using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class CharacterDomainTests
{
    private static (CharacterDomain Domain, FakeBackendFactory Factory) NewDomain(
        CharacterDomainSetup? setup = null)
    {
        var factory = new FakeBackendFactory();
        var domain = CharacterDomain.Create(setup ?? DomainFixtures.Setup(), factory);
        return (domain, factory);
    }

    [Fact]
    public void Domain_bootstraps_from_role_and_public_attributes_without_role_constraints()
    {
        var setup = DomainFixtures.Setup(
            jarCapacity: 5,
            liquidCapacity: 5,
            accepted: [LiquidKind.Yin, LiquidKind.Yang],
            initialLiquid: LiquidKind.Yin,
            initialCount: 2);
        var (domain, factory) = NewDomain(setup);
        using var _ = domain;

        Assert.Equal(new CharacterDomainId(1), domain.Id);
        Assert.Equal("fake", domain.BackendId);
        Assert.Equal(1, domain.AssemblyVersion);
        Assert.Equal(0, domain.LastWorldTick);
        Assert.False(domain.IsFrozen);
        Assert.Empty(domain.Modules);
        Assert.Empty(domain.AssemblyChanges);
        Assert.Empty(domain.Readouts);
        Assert.Empty(domain.Events);
        Assert.NotNull(factory.Last);

        var resource = domain.CaptureResource();
        Assert.Equal(5, resource.JarCapacity);
        Assert.Equal(5, resource.LiquidCapacity);
        Assert.Equal(0, resource.JarCount);
        var stock = Assert.Single(resource.LiquidStocks);
        Assert.Equal((LiquidKind.Yin, 2, 2), (stock.Liquid, stock.Count, stock.AvailableCount));

        var badRole = DomainFixtures.Role(shape: new ShapeId("missing"));
        var badSetup = DomainFixtures.Setup(role: badRole);
        var badFactory = new FakeBackendFactory();
        Assert.Throws<ArgumentException>(() => CharacterDomain.Create(badSetup, badFactory));
        Assert.Null(badFactory.Last);

        Assert.Throws<ArgumentException>(() =>
            CharacterDomain.Create(DomainFixtures.Setup(accepted: [LiquidKind.Yin], initialLiquid: LiquidKind.Yang, initialCount: 1), new FakeBackendFactory()));
        Assert.Throws<ArgumentException>(() =>
            CharacterDomain.Create(DomainFixtures.Setup(jarCapacity: 0), new FakeBackendFactory()));
        Assert.Throws<ArgumentException>(() =>
            CharacterDomain.Create(DomainFixtures.Setup(initialLiquid: LiquidKind.Yin, initialCount: 9), new FakeBackendFactory()));
    }

    [Fact]
    public void Resource_transfer_backend_exception_freezes_both_domains_and_records_partial_commit()
    {
        var (source, sourceFactory) = NewDomain();
        var (target, _) = NewDomain(DomainFixtures.Setup(id: new CharacterDomainId(2)));
        using var sourceScope = source;
        using var targetScope = target;

        sourceFactory.Last!.ThrowDuringResourceTransfer = true;

        var outcome = source.TransferResourcesTo(target, causeEventId: 73);

        Assert.Equal(ResourceTransferAttempt.Faulted, outcome);
        Assert.True(source.IsFrozen);
        Assert.True(target.IsFrozen);
        Assert.Equal("resource-transfer-faulted", source.FrozenReason);
        Assert.Equal("resource-transfer-faulted", target.FrozenReason);
        Assert.Equal(0, source.CaptureResource().JarCount);
        Assert.Equal(1, target.CaptureResource().JarCount);

        var sourceFault = Assert.IsType<ResourceTransferFaultedDomainEvent>(Assert.Single(source.Events.OfType<ResourceTransferFaultedDomainEvent>()));
        var targetFault = Assert.IsType<ResourceTransferFaultedDomainEvent>(Assert.Single(target.Events.OfType<ResourceTransferFaultedDomainEvent>()));
        Assert.Equal(73, sourceFault.CauseEventId);
        Assert.Equal(73, targetFault.CauseEventId);
        Assert.Equal(target.Id, sourceFault.Counterpart);
        Assert.Equal(source.Id, targetFault.Counterpart);
        Assert.Equal((0, 1, 0, 1),
            (sourceFault.BeforeSourceVersion, sourceFault.AfterSourceVersion,
             sourceFault.BeforeTargetVersion, sourceFault.AfterTargetVersion));
    }

    [Fact]
    public void Public_collection_properties_are_read_only_views_not_mutable_list_leaks()
    {
        var (domain, _) = NewDomain();
        using var _ = domain;

        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        Assert.True(domain.Install(producer.Id).Accepted);

        Assert.True(((IList<ModuleInstance>)domain.Modules).IsReadOnly);
        Assert.True(((IList<AssemblyChangeRecord>)domain.AssemblyChanges).IsReadOnly);
        Assert.True(((IList<DomainEvent>)domain.Events).IsReadOnly);
    }

    [Fact]
    public void Domain_events_carry_the_causing_kernel_event_id_when_supplied()
    {
        var (domain, _) = NewDomain();
        using var __ = domain;
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 2));
        Assert.True(domain.Install(producer.Id).Accepted);

        domain.OnWorldTickEnd(1, causeEventId: 41);
        var produced = domain.Events.OfType<ProducerProducedEvent>().Last();
        Assert.Equal(41, produced.CauseEventId);
        Assert.All(domain.Events.OfType<AssemblyChangedDomainEvent>(), e => Assert.Null(e.CauseEventId));

        Assert.True(domain.Freeze("unit-died", causeEventId: 42));
        Assert.Equal(42, domain.Events.OfType<DomainFrozenEvent>().Single().CauseEventId);
    }

    [Fact]
    public void Assembly_install_remove_enable_disable_are_versioned_config_changes()
    {
        var (domain, factory) = NewDomain();
        using var _ = domain;
        var backend = factory.Last!;

        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var workbench = domain.CreateWorkbench(DomainFixtures.Workbench());
        var order = domain.CreateOrder(DomainFixtures.Order());

        Assert.Equal([1, 2, 3], domain.Modules.Select(m => m.Id.Value).ToArray());
        Assert.All(domain.Modules, m => Assert.False(m.Installed));
        Assert.Equal(1, domain.AssemblyVersion);

        var installProducer = domain.Install(producer.Id);
        Assert.True(installProducer.Accepted);
        Assert.Equal(2, installProducer.AssemblyVersion);
        Assert.Equal(2, domain.AssemblyVersion);
        var record1 = Assert.IsType<AssemblyChangeRecord>(installProducer.Record);
        Assert.Equal((1, 2, AssemblyChangeKind.Install, producer.Id, ModuleKind.Producer), (record1.Sequence, record1.AssemblyVersion, record1.Kind, record1.ModuleId, record1.ModuleKind));
        Assert.True(producer.Installed && producer.Enabled);
        Assert.Equal([1], domain.AssemblyChanges.Select(c => c.Sequence).ToArray());
        Assert.IsType<AssemblyChangedDomainEvent>(Assert.Single(domain.Events));

        var installWorkbench = domain.Install(workbench.Id);
        Assert.True(installWorkbench.Accepted);
        Assert.Equal(3, domain.AssemblyVersion);
        Assert.True(workbench.Installed && workbench.Enabled);
        Assert.NotNull(workbench.Handle);

        var installOrder = domain.Install(order.Id);
        Assert.True(installOrder.Accepted);
        Assert.Equal(4, domain.AssemblyVersion);
        Assert.True(order.Installed && order.Enabled);

        var changeEvent = domain.Events.OfType<AssemblyChangedDomainEvent>().Last();
        Assert.Equal((AssemblyChangeKind.Install, order.Id), (changeEvent.Change.Kind, changeEvent.Change.ModuleId));
        var refreshed = Assert.IsType<OrderMonitorRefreshedEvent>(domain.Events[^1]);
        Assert.Equal((order.Id, MonitorRefreshReason.AssemblyChanged, false), (refreshed.Module, refreshed.Reason, refreshed.Feasible));
        Assert.Equal("NotFeasible", refreshed.ErrorCode);
        Assert.Equal(new ReadoutStamp(0, 4, backend.Version), refreshed.Stamp);

        var readout = Assert.IsType<OrderMonitorReadout>(domain.FindReadout(order.Id));
        Assert.Equal(new ReadoutStamp(0, 4, backend.Version), readout.Stamp);
        Assert.False(readout.Feasible);

        var snapshot = (domain.AssemblyVersion, domain.AssemblyChanges.Count, domain.Events.Count);
        var unchanged = domain.Enable(producer.Id);
        Assert.False(unchanged.Accepted);
        Assert.Equal(DomainRejectCode.AssemblyStateUnchanged, unchanged.Reject);
        Assert.Equal(snapshot, (domain.AssemblyVersion, domain.AssemblyChanges.Count, domain.Events.Count));

        var disableOrder = domain.Disable(order.Id);
        Assert.True(disableOrder.Accepted);
        Assert.Equal(5, domain.AssemblyVersion);
        Assert.Equal(AssemblyChangeKind.Disable, disableOrder.Record!.Kind);
        Assert.False(order.Enabled);
        Assert.Null(domain.FindReadout(order.Id));
        Assert.Empty(domain.Readouts);
        Assert.Single(domain.Events.Skip(domain.Events.Count - 1));
        Assert.IsType<AssemblyChangedDomainEvent>(domain.Events[^1]);

        var enableOrder = domain.Enable(order.Id);
        Assert.True(enableOrder.Accepted);
        Assert.Equal(6, domain.AssemblyVersion);
        Assert.NotNull(domain.FindReadout(order.Id));
        Assert.Equal(6, domain.FindReadout(order.Id)!.Stamp.AssemblyVersion);
        var reRefreshed = Assert.IsType<OrderMonitorRefreshedEvent>(domain.Events[^1]);
        Assert.Equal(MonitorRefreshReason.AssemblyChanged, reRefreshed.Reason);

        var uninstallOrder = domain.Uninstall(order.Id);
        Assert.True(uninstallOrder.Accepted);
        Assert.Equal(7, domain.AssemblyVersion);
        Assert.Equal(AssemblyChangeKind.Uninstall, uninstallOrder.Record!.Kind);
        Assert.Null(domain.FindReadout(order.Id));

        var afterRejects = (domain.AssemblyVersion, domain.AssemblyChanges.Count, domain.Events.Count);
        Assert.Equal(DomainRejectCode.ModuleNotFound, domain.Install(new ModuleInstanceId(999)).Reject);
        Assert.Equal(DomainRejectCode.ModuleAlreadyInstalled, domain.Install(producer.Id).Reject);
        Assert.Equal(DomainRejectCode.ModuleNotInstalled, domain.Uninstall(order.Id).Reject);
        Assert.Equal(DomainRejectCode.ModuleNotInstalled, domain.Enable(order.Id).Reject);
        Assert.Equal(DomainRejectCode.ModuleNotInstalled, domain.Disable(order.Id).Reject);
        Assert.Equal(afterRejects, (domain.AssemblyVersion, domain.AssemblyChanges.Count, domain.Events.Count));

        // Reinstall is allowed and gets a fresh backend handle for a workbench.
        var oldHandle = workbench.Handle;
        var uninstallWorkbench = domain.Uninstall(workbench.Id);
        Assert.True(uninstallWorkbench.Accepted);
        Assert.Null(workbench.Handle);
        var reinstallWorkbench = domain.Install(workbench.Id);
        Assert.True(reinstallWorkbench.Accepted);
        Assert.NotNull(workbench.Handle);
        Assert.NotEqual(oldHandle, workbench.Handle);
    }

    [Fact]
    public void Workbench_install_failure_is_atomic_and_reports_backend_code()
    {
        var (domain, factory) = NewDomain();
        using var _ = domain;
        var backend = factory.Last!;
        var first = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-1"));
        var second = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-2"));

        Assert.True(domain.Install(first.Id).Accepted);
        var version = domain.AssemblyVersion;
        var changes = domain.AssemblyChanges.Count;
        var events = domain.Events.Count;
        Assert.False(second.Installed);

        var conflict = domain.Install(second.Id);
        Assert.False(conflict.Accepted);
        Assert.Equal(DomainRejectCode.BackendRejected, conflict.Reject);
        Assert.Equal("SlotOccupied", conflict.Detail);
        Assert.Equal(version, domain.AssemblyVersion);
        Assert.Equal(changes, domain.AssemblyChanges.Count);
        Assert.Equal(events, domain.Events.Count);
        Assert.False(second.Installed);
        Assert.Null(second.Handle);

        backend.FailWorkbenchInstall = true;
        var other = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Secondary, "wb-3"));
        var injected = domain.Install(other.Id);
        Assert.False(injected.Accepted);
        Assert.Equal(DomainRejectCode.BackendRejected, injected.Reject);
        Assert.Equal("InjectedFailure", injected.Detail);
        Assert.Equal(version, domain.AssemblyVersion);
        Assert.False(other.Installed);
    }

    [Fact]
    public void Tick_end_produces_buffers_delivers_and_refreshes_readouts_deterministically()
    {
        var setup = DomainFixtures.Setup(jarCapacity: 3, liquidCapacity: 3);
        var (domain, factory) = NewDomain(setup);
        using var _ = domain;
        var backend = factory.Last!;

        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 2, amount: 2, buffer: 3));
        var order = domain.CreateOrder(DomainFixtures.Order());
        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);
        Assert.Equal(3, domain.AssemblyVersion);
        Assert.Equal(new ReadoutStamp(0, 3, 0), domain.FindReadout(order.Id)!.Stamp);

        domain.OnWorldTickEnd(1);
        Assert.Equal(1, domain.LastWorldTick);
        Assert.Equal(0, domain.CaptureResource().JarCount);
        Assert.Equal(1, producer.ElapsedTicks);
        Assert.Equal(0, producer.Buffered);
        Assert.Equal(new ReadoutStamp(1, 3, 0), domain.FindReadout(order.Id)!.Stamp);
        Assert.Equal(MonitorRefreshReason.WorldTickEnd, domain.Events.OfType<OrderMonitorRefreshedEvent>().Last().Reason);

        var eventsBeforeTick2 = domain.Events.Count;
        domain.OnWorldTickEnd(2);
        Assert.Equal(2, domain.LastWorldTick);
        var resource = domain.CaptureResource();
        Assert.Equal(2, resource.JarCount);
        Assert.Equal(0, producer.Buffered);
        var tick2Events = domain.Events.Skip(eventsBeforeTick2).ToArray();
        Assert.Equal(
            [typeof(ProducerProducedEvent), typeof(ResourceDeliveredEvent), typeof(OrderMonitorRefreshedEvent)],
            tick2Events.Select(e => e.GetType()).ToArray());
        var produced2 = (ProducerProducedEvent)tick2Events[0];
        Assert.Equal((2, 2), (produced2.Amount, produced2.Buffered));
        var delivered = (ResourceDeliveredEvent)tick2Events[1];
        Assert.Equal((ProducerOutputKind.Jar, (ShapeId?)DomainFixtures.Wood, LiquidKind.Yin, 2), (delivered.OutputKind, delivered.Shape, delivered.Liquid, delivered.Amount));
        var readout2 = Assert.IsType<OrderMonitorReadout>(domain.FindReadout(order.Id));
        Assert.True(readout2.Feasible);
        Assert.Equal(new ReadoutStamp(2, 3, 2), readout2.Stamp);
        Assert.Equal((1, 1), (readout2.PlannerCost, readout2.TotalJars));

        domain.OnWorldTickEnd(3);
        Assert.Equal(2, domain.CaptureResource().JarCount);
        Assert.Equal(3, domain.FindReadout(order.Id)!.Stamp.WorldTick);

        var eventsBeforeTick4 = domain.Events.Count;
        domain.OnWorldTickEnd(4);
        Assert.Equal(3, domain.CaptureResource().JarCount);
        Assert.Equal(1, producer.Buffered);
        var tick4Events = domain.Events.Skip(eventsBeforeTick4).ToArray();
        Assert.Equal(
            [typeof(ProducerProducedEvent), typeof(ResourceDeliveredEvent), typeof(ProducerDeliveryBlockedEvent), typeof(OrderMonitorRefreshedEvent)],
            tick4Events.Select(e => e.GetType()).ToArray());
        var produced4 = (ProducerProducedEvent)tick4Events[0];
        Assert.Equal((2, 2), (produced4.Amount, produced4.Buffered));
        Assert.Equal(1, ((ResourceDeliveredEvent)tick4Events[1]).Amount);
        Assert.Equal(1, ((ProducerDeliveryBlockedEvent)tick4Events[2]).Buffered);
        Assert.Equal(new ReadoutStamp(4, 3, 3), domain.FindReadout(order.Id)!.Stamp);

        var eventsBeforeTick5 = domain.Events.Count;
        domain.OnWorldTickEnd(5);
        Assert.Equal(1, producer.Buffered);
        Assert.Equal(3, domain.CaptureResource().JarCount);
        Assert.Equal(
            typeof(ProducerDeliveryBlockedEvent),
            domain.Events.Skip(eventsBeforeTick5).First(e => e is not OrderMonitorRefreshedEvent).GetType());

        var macro = domain.ExecuteOrderMacro(order.Id, 16);
        Assert.True(macro.Accepted);
        Assert.Null(macro.Reject);
        Assert.Equal(OrderMacroOutcome.Delivered, macro.Execution!.Outcome);
        Assert.Equal((1, 1), (macro.Execution.DeliveredJars, macro.Execution.TotalJars));
        Assert.Equal(5, domain.LastWorldTick);
        Assert.Equal(3, domain.AssemblyVersion);
        Assert.Equal(2, domain.CaptureResource().JarCount);
        var macroEvent = Assert.IsType<OrderMacroCompletedEvent>(domain.Events[^2]);
        Assert.Equal((order.Id, OrderMacroOutcome.Delivered, 1, 1), (macroEvent.Module, macroEvent.Outcome, macroEvent.DeliveredJars, macroEvent.TotalJars));
        var refreshedAfterMacro = Assert.IsType<OrderMonitorRefreshedEvent>(domain.Events[^1]);
        Assert.Equal(MonitorRefreshReason.OrderExecuted, refreshedAfterMacro.Reason);
        Assert.Equal(4, refreshedAfterMacro.Stamp.BackendVersion);
        Assert.True(refreshedAfterMacro.Feasible);

        var eventsBeforeTick6 = domain.Events.Count;
        domain.OnWorldTickEnd(6);
        var tick6Events = domain.Events.Skip(eventsBeforeTick6).ToArray();
        Assert.Equal((2, 3), (producer.Buffered, domain.CaptureResource().JarCount));
        Assert.Equal(
            [typeof(ProducerProducedEvent), typeof(ResourceDeliveredEvent), typeof(ProducerDeliveryBlockedEvent), typeof(OrderMonitorRefreshedEvent)],
            tick6Events.Select(e => e.GetType()).ToArray());
        var produced6 = (ProducerProducedEvent)tick6Events[0];
        Assert.Equal((2, 3), (produced6.Amount, produced6.Buffered));
        Assert.Equal(1, ((ResourceDeliveredEvent)tick6Events[1]).Amount);
        Assert.Equal(2, ((ProducerDeliveryBlockedEvent)tick6Events[2]).Buffered);
        Assert.True(backend.Version >= 4);

        Assert.True(domain.Disable(producer.Id).Accepted);
        var eventsBeforeTick7 = domain.Events.Count;
        domain.OnWorldTickEnd(7);
        Assert.Equal(2, producer.Buffered);
        Assert.Equal(3, domain.CaptureResource().JarCount);
        Assert.Equal(
            [typeof(OrderMonitorRefreshedEvent)],
            domain.Events.Skip(eventsBeforeTick7).Select(e => e.GetType()).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => domain.OnWorldTickEnd(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => domain.OnWorldTickEnd(3));
    }

    [Fact]
    public void Monitor_readouts_refresh_immediately_after_assembly_changes_with_new_stamps()
    {
        var (domain, factory) = NewDomain(DomainFixtures.Setup(jarCapacity: 2, liquidCapacity: 2));
        using var _ = domain;
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(DomainFixtures.Order());

        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);
        Assert.Equal(3, domain.AssemblyVersion);
        Assert.False(domain.FindReadout(order.Id)!.Feasible);

        domain.OnWorldTickEnd(1);
        var feasible = domain.FindReadout(order.Id)!;
        Assert.True(feasible.Feasible);
        Assert.Equal(new ReadoutStamp(1, 3, 1), feasible.Stamp);

        var eventsBeforeDisable = domain.Events.Count;
        var disable = domain.Disable(producer.Id);
        Assert.True(disable.Accepted);
        Assert.Equal(4, domain.AssemblyVersion);
        var disableEvents = domain.Events.Skip(eventsBeforeDisable).ToArray();
        Assert.Equal(
            [typeof(AssemblyChangedDomainEvent), typeof(OrderMonitorRefreshedEvent)],
            disableEvents.Select(e => e.GetType()).ToArray());
        Assert.Equal(AssemblyChangeKind.Disable, ((AssemblyChangedDomainEvent)disableEvents[0]).Change.Kind);
        var afterDisable = (OrderMonitorRefreshedEvent)disableEvents[1];
        Assert.Equal(MonitorRefreshReason.AssemblyChanged, afterDisable.Reason);
        Assert.Equal(new ReadoutStamp(1, 4, 1), afterDisable.Stamp);
        Assert.True(afterDisable.Feasible);
        Assert.Equal(new ReadoutStamp(1, 4, 1), domain.FindReadout(order.Id)!.Stamp);

        var eventsBeforeUninstall = domain.Events.Count;
        Assert.True(domain.Uninstall(producer.Id).Accepted);
        Assert.Equal(5, domain.AssemblyVersion);
        var uninstallEvents = domain.Events.Skip(eventsBeforeUninstall).ToArray();
        Assert.Equal(
            [typeof(AssemblyChangedDomainEvent), typeof(OrderMonitorRefreshedEvent)],
            uninstallEvents.Select(e => e.GetType()).ToArray());
        Assert.Equal(new ReadoutStamp(1, 5, 1), ((OrderMonitorRefreshedEvent)uninstallEvents[1]).Stamp);
    }

    [Fact]
    public void Order_macro_rechecks_feasibility_and_does_not_change_state_when_rejected()
    {
        var (domain, factory) = NewDomain();
        using var _ = domain;

        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(DomainFixtures.Order());

        var notOrder = domain.ExecuteOrderMacro(producer.Id, 8);
        Assert.False(notOrder.Accepted);
        Assert.Equal(DomainRejectCode.NotAnOrderModule, notOrder.Reject);

        var notInstalled = domain.ExecuteOrderMacro(order.Id, 8);
        Assert.False(notInstalled.Accepted);
        Assert.Equal(DomainRejectCode.ModuleNotInstalled, notInstalled.Reject);

        Assert.True(domain.Install(order.Id).Accepted);
        var snapshot = (domain.AssemblyVersion, domain.Events.Count, domain.LastWorldTick, domain.FindReadout(order.Id)!.Stamp, factory.Last!.Version);
        var infeasible = domain.ExecuteOrderMacro(order.Id, 8);
        Assert.False(infeasible.Accepted);
        Assert.Equal(DomainRejectCode.OrderInfeasible, infeasible.Reject);
        Assert.Equal("NotFeasible", infeasible.DetailCode);
        Assert.Null(infeasible.Execution);
        Assert.Equal(snapshot, (domain.AssemblyVersion, domain.Events.Count, domain.LastWorldTick, domain.FindReadout(order.Id)!.Stamp, factory.Last.Version));

        Assert.True(domain.Disable(order.Id).Accepted);
        var disabled = domain.ExecuteOrderMacro(order.Id, 8);
        Assert.False(disabled.Accepted);
        Assert.Equal(DomainRejectCode.ModuleUnavailable, disabled.Reject);

        Assert.Throws<ArgumentOutOfRangeException>(() => domain.ExecuteOrderMacro(order.Id, 0));
    }

    [Fact]
    public void Freeze_stops_production_refresh_and_changes_without_rewriting_inner_world()
    {
        var (domain, factory) = NewDomain(DomainFixtures.Setup(jarCapacity: 2, liquidCapacity: 2));
        using var _ = domain;
        var backend = factory.Last!;
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(DomainFixtures.Order());
        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);
        domain.OnWorldTickEnd(1);

        var resourceBefore = domain.CaptureResource();
        var readoutBefore = domain.FindReadout(order.Id)!;
        var versionBefore = domain.AssemblyVersion;
        Assert.True(domain.Freeze("unit-died"));
        Assert.True(domain.IsFrozen);
        Assert.Equal("unit-died", domain.FrozenReason);
        Assert.False(domain.Freeze("again"));
        Assert.Single(domain.Events.OfType<DomainFrozenEvent>());
        var eventsAfterFreeze = domain.Events.Count;

        domain.OnWorldTickEnd(2);
        Assert.Equal(1, domain.LastWorldTick);
        Assert.Equal(eventsAfterFreeze, domain.Events.Count);
        Assert.Equal(versionBefore, domain.AssemblyVersion);
        var resourceAfter = domain.CaptureResource();
        Assert.Equal(backend.Version, resourceAfter.BackendVersion);
        Assert.Equal(resourceBefore.JarCount, resourceAfter.JarCount);
        Assert.Equal(readoutBefore, domain.FindReadout(order.Id));

        var other = domain.CreateProducer(DomainFixtures.Producer(shape: "fire", liquid: LiquidKind.Yang, id: "prod-2"));
        var frozenInstall = domain.Install(other.Id);
        Assert.False(frozenInstall.Accepted);
        Assert.Equal(DomainRejectCode.DomainFrozen, frozenInstall.Reject);
        Assert.Equal("unit-died", frozenInstall.Detail);
        Assert.Equal(DomainRejectCode.DomainFrozen, domain.Disable(producer.Id).Reject);
        Assert.Equal(DomainRejectCode.DomainFrozen, domain.Uninstall(order.Id).Reject);
        var frozenMacro = domain.ExecuteOrderMacro(order.Id, 8);
        Assert.False(frozenMacro.Accepted);
        Assert.Equal(DomainRejectCode.DomainFrozen, frozenMacro.Reject);
        Assert.Equal("unit-died", frozenMacro.DetailCode);

        Assert.Equal(eventsAfterFreeze, domain.Events.Count);
        Assert.Equal(versionBefore, domain.AssemblyVersion);
        Assert.Equal(resourceBefore.JarCount, domain.CaptureResource().JarCount);

        domain.Dispose();
        Assert.True(backend.Disposed);
    }

    [Fact]
    public void Role_single_shape_and_liquid_do_not_restrict_other_modules_in_the_domain()
    {
        var role = DomainFixtures.Role(shape: DomainFixtures.Wood, liquid: LiquidKind.Yin);
        var setup = DomainFixtures.Setup(role: role, jarCapacity: 2, liquidCapacity: 2);
        var (domain, factory) = NewDomain(setup);
        using var _ = domain;

        var fireProducer = domain.CreateProducer(DomainFixtures.Producer(shape: "fire", liquid: LiquidKind.Yang, interval: 1, amount: 1, buffer: 1));
        var workbench = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-fire", DomainFixtures.Fire));
        var order = domain.CreateOrder(DomainFixtures.Order("order-fire", ("fire", LiquidKind.Yang, 1)));

        Assert.True(domain.Install(fireProducer.Id).Accepted);
        Assert.True(domain.Install(workbench.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);
        Assert.Equal(4, domain.AssemblyVersion);

        domain.OnWorldTickEnd(1);
        var readout = domain.FindReadout(order.Id)!;
        Assert.True(readout.Feasible);
        Assert.Equal((1, 4, 2), (readout.Stamp.WorldTick, readout.Stamp.AssemblyVersion, readout.Stamp.BackendVersion));

        var macro = domain.ExecuteOrderMacro(order.Id, 8);
        Assert.True(macro.Accepted);
        Assert.Equal(OrderMacroOutcome.Delivered, macro.Execution!.Outcome);
        Assert.Equal(0, domain.CaptureResource().JarCount);
    }

    [Fact]
    public void Multiple_domains_share_one_world_tick_coordinate_and_tick_independently()
    {
        var setupA = DomainFixtures.Setup(id: new CharacterDomainId(1), jarCapacity: 3, liquidCapacity: 3);
        var setupB = DomainFixtures.Setup(id: new CharacterDomainId(2), jarCapacity: 3, liquidCapacity: 3);
        var (domainA, factoryA) = NewDomain(setupA);
        var (domainB, factoryB) = NewDomain(setupB);
        using var _ = domainA;
        using var __ = domainB;

        var producerA = domainA.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var producerB = domainB.CreateProducer(DomainFixtures.Producer(interval: 2, amount: 1, buffer: 1));
        var orderA = domainA.CreateOrder(DomainFixtures.Order("order-a"));
        var orderB = domainB.CreateOrder(DomainFixtures.Order("order-b"));
        Assert.True(domainA.Install(producerA.Id).Accepted);
        Assert.True(domainA.Install(orderA.Id).Accepted);
        Assert.True(domainB.Install(producerB.Id).Accepted);
        Assert.True(domainB.Install(orderB.Id).Accepted);

        for (var worldTick = 1; worldTick <= 3; worldTick++)
        {
            domainA.OnWorldTickEnd(worldTick);
            domainB.OnWorldTickEnd(worldTick);
            Assert.Equal(worldTick, domainA.LastWorldTick);
            Assert.Equal(worldTick, domainB.LastWorldTick);
            Assert.Equal(worldTick, domainA.FindReadout(orderA.Id)!.Stamp.WorldTick);
            Assert.Equal(worldTick, domainB.FindReadout(orderB.Id)!.Stamp.WorldTick);
        }

        // Same global tick coordinate, no shared backend runtime: A produces every tick,
        // B produces every second tick, and each readout carries its own backend version.
        Assert.Equal(3, domainA.CaptureResource().JarCount);
        Assert.Equal(1, domainB.CaptureResource().JarCount);
        Assert.NotEqual(
            domainA.FindReadout(orderA.Id)!.Stamp.BackendVersion,
            domainB.FindReadout(orderB.Id)!.Stamp.BackendVersion);
        Assert.Throws<ArgumentOutOfRangeException>(() => domainB.OnWorldTickEnd(3));
        Assert.Equal(3, domainB.LastWorldTick);
    }

    [Fact]
    public void Module_creation_freezes_workbench_and_order_definition_collections()
    {
        var (domain, _) = NewDomain();
        using var _ = domain;

        var mainShapes = new List<ShapeId> { DomainFixtures.Wood };
        var extraShapes = new List<ShapeId> { DomainFixtures.Fire };
        var acceptedLiquids = new List<LiquidKind> { LiquidKind.Yin };
        var requirements = new List<OrderRequirement>
        {
            new(DomainFixtures.Wood, LiquidKind.Yin, 1),
        };

        var workbench = domain.CreateWorkbench(new WorkbenchModuleDefinition(
            "wb-snapshot",
            WorkbenchSlot.Main,
            4,
            4,
            mainShapes,
            extraShapes,
            acceptedLiquids,
            LiquidKind.Yin,
            0));
        var order = domain.CreateOrder(new OrderModuleDefinition(
            "order-snapshot",
            OrderType.A,
            requirements));

        mainShapes[0] = DomainFixtures.Metal;
        mainShapes.Add(DomainFixtures.Earth);
        extraShapes.Clear();
        acceptedLiquids[0] = LiquidKind.Yang;
        acceptedLiquids.Add(LiquidKind.Yin);
        requirements[0] = new OrderRequirement(DomainFixtures.Fire, LiquidKind.Yang, 99);
        requirements.Clear();

        Assert.Equal([DomainFixtures.Wood], workbench.Definition.MainShapes);
        Assert.Equal([DomainFixtures.Fire], workbench.Definition.ExtraShapes);
        Assert.Equal([LiquidKind.Yin], workbench.Definition.AcceptedLiquids);
        Assert.Equal(
            [new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 1)],
            order.Definition.Requirements);

        Assert.True(((IList<ShapeId>)workbench.Definition.MainShapes).IsReadOnly);
        Assert.True(((IList<ShapeId>)workbench.Definition.ExtraShapes).IsReadOnly);
        Assert.True(((IList<LiquidKind>)workbench.Definition.AcceptedLiquids).IsReadOnly);
        Assert.True(((IList<OrderRequirement>)order.Definition.Requirements).IsReadOnly);
        Assert.Throws<NotSupportedException>(() => ((IList<ShapeId>)workbench.Definition.MainShapes)[0] = DomainFixtures.Metal);
        Assert.Throws<NotSupportedException>(() => ((IList<OrderRequirement>)order.Definition.Requirements).Clear());
    }

    [Fact]
    public void Create_freezes_setup_and_nested_role_configuration_before_backend_factory_receives_it()
    {
        var accepted = new List<LiquidKind> { LiquidKind.Yin, LiquidKind.Yang };
        var initialJars = new List<CharacterInitialJar>
        {
            new(DomainFixtures.Wood, LiquidKind.Yin),
        };
        var weaponCategories = new List<string> { "blade" };
        var resistances = Enumerable.Repeat(10_000, DamageChannelRules.MaxChannelCount).ToList();
        var producerIds = new List<string> { "prod-default" };
        var armorIds = new List<string> { "armor-default" };
        var mainShapes = new List<ShapeId> { DomainFixtures.Wood };
        var extraShapes = new List<ShapeId> { DomainFixtures.Fire };
        var workbenchLiquids = new List<LiquidKind> { LiquidKind.Yin, LiquidKind.Yang };
        var role = DomainFixtures.Role() with
        {
            WeaponCategories = weaponCategories,
            ChannelResistanceBasisPoints = resistances,
            Defaults = new RoleConstructDefaults(producerIds, "wb-default", "weapon-a", "weapon-b", armorIds),
            World = DomainFixtures.Role().World! with
            {
                Workbench = DomainFixtures.Workbench() with
                {
                    MainShapes = mainShapes,
                    ExtraShapes = extraShapes,
                    AcceptedLiquids = workbenchLiquids,
                },
            },
        };
        var setup = DomainFixtures.Setup(role: role, accepted: accepted, initialJars: initialJars);
        var factory = new FakeBackendFactory();

        using var domain = CharacterDomain.Create(setup, factory);

        accepted.Clear();
        initialJars.Clear();
        weaponCategories[0] = "mutated";
        resistances[0] = 99;
        producerIds.Clear();
        armorIds[0] = "mutated-armor";
        mainShapes.Clear();
        extraShapes[0] = new ShapeId("mutated-shape");
        workbenchLiquids.Clear();

        var captured = Assert.IsType<CharacterDomainBackendSpec>(factory.LastSpec);
        Assert.NotSame(setup, captured.Setup);
        Assert.Same(domain.Role, captured.Setup.Role);
        Assert.Equal([LiquidKind.Yin, LiquidKind.Yang], captured.Setup.ResourceAcceptedLiquids);
        Assert.Single(captured.Setup.InitialJars!);
        Assert.Equal("blade", Assert.Single(domain.Role.WeaponCategories));
        Assert.Equal(10_000, domain.Role.ChannelResistanceBasisPoints![0]);
        Assert.Equal("prod-default", Assert.Single(domain.Role.Defaults!.ProducerIds));
        Assert.Equal("armor-default", Assert.Single(domain.Role.Defaults.ArmorIds!));
        Assert.Equal(DomainFixtures.Wood, Assert.Single(domain.Role.World!.Workbench.MainShapes));
        Assert.Equal(DomainFixtures.Fire, Assert.Single(domain.Role.World.Workbench.ExtraShapes));
        Assert.Equal([LiquidKind.Yin, LiquidKind.Yang], domain.Role.World.Workbench.AcceptedLiquids);

        Assert.True(((IList<LiquidKind>)captured.Setup.ResourceAcceptedLiquids).IsReadOnly);
        Assert.True(((IList<CharacterInitialJar>)captured.Setup.InitialJars!).IsReadOnly);
        Assert.True(((IList<string>)domain.Role.WeaponCategories).IsReadOnly);
        Assert.True(((IList<int>)domain.Role.ChannelResistanceBasisPoints!).IsReadOnly);
        Assert.True(((IList<ShapeId>)domain.Role.World.Workbench.MainShapes).IsReadOnly);
        Assert.True(((IList<LiquidKind>)domain.Role.World.Workbench.AcceptedLiquids).IsReadOnly);
    }
}

using AtbDuel.Characters;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Integration.Tests;

public sealed class R3IntegrationTests
{
    private sealed record V3Scenario(
        IntegratedDuelHarness Harness,
        ProducerModuleInstance Producer,
        WorkbenchModuleInstance Workbench,
        OrderModuleInstance Order);

    private static V3Scenario CreateV3Scenario(ulong seed = 7)
    {
        var harness = IntegratedDuelHarness.Create(
            seed,
            IntegrationFixtures.V3Unit(1, KernelSide.Player0, 1, baseTick: 2),
            IntegrationFixtures.V3Unit(2, KernelSide.Player1, 4, baseTick: 3));
        var domain = harness.Domain(1);
        var order = domain.CreateOrder(IntegrationFixtures.Order());
        var workbench = domain.CreateWorkbench(IntegrationFixtures.Workbench());
        var producer = domain.CreateProducer(IntegrationFixtures.Producer());
        Assert.True(harness.Install(1, order.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);
        Assert.True(harness.Install(1, workbench.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);
        Assert.True(harness.Install(1, producer.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);
        return new V3Scenario(harness, producer, workbench, order);
    }

    private static KernelPlan OrderPlan(OrderModuleInstance order, string token)
        => new([new PlanStep(
            BaselineActions.CombatUseSkill,
            OptionId: order.Id.Value,
            OptionVersion: token,
            SkillInstanceId: IntegrationFixtures.OrderSkillInstanceId,
            SkillOrderInstanceId: $"{IntegrationFixtures.OrderSkillInstanceId}/order:{order.Id.Value}")]);

    [Fact]
    public void Order_action_runs_end_to_end_from_tick_production_to_monitor_readout_to_action_consumption()
    {
        var scenario = CreateV3Scenario();
        using var harness = scenario.Harness;
        var domain = harness.Domain(1);
        var order = scenario.Order;

        Assert.Equal(4, domain.AssemblyVersion);
        Assert.Equal(4, harness.Match.State.Assembly.Find(Unit(1))!.Version);
        Assert.True(harness.BeginBattle());
        Assert.True(harness.AdvanceTick());
        Assert.Equal(1, domain.CaptureResource().JarCount);
        Assert.True(domain.FindReadout(order.Id)!.Feasible);
        Assert.Equal(1, domain.FindReadout(order.Id)!.Stamp.WorldTick);
        Assert.True(harness.AdvanceTick());

        Assert.Equal(Unit(1), harness.Match.State.Battle.PendingUnitId);
        Assert.Equal(2, domain.LastWorldTick);
        Assert.Equal(2, domain.CaptureResource().JarCount);
        var readout = domain.FindReadout(order.Id)!;
        Assert.True(readout.Feasible);
        Assert.Equal((2, 4), (readout.Stamp.WorldTick, readout.Stamp.AssemblyVersion));
        var token = readout.Stamp.Token;

        var plan = OrderPlan(order, token);
        var preview = harness.PreviewPlan(plan);
        Assert.True(preview.Accepted);
        var effects = Assert.Single(preview.Steps).Effects;
        Assert.Equal(2, effects.Count);
        var effect = effects[0];
        Assert.Equal(PreviewEffectKind.OrderAction, effect.Kind);
        Assert.Equal((readout.TotalJars, readout.PlannerCost), (effect.Value, effect.CandidateCount));
        // The fixture order is now content-bound to a skill. Its second preview effect is the
        // effect of that skill; no resource has been consumed by this preview.
        Assert.Equal(PreviewEffectKind.Damage, effects[1].Kind);
        Assert.Equal(1, effects[1].Value);
        Assert.Equal(64, harness.OrderSchedulerBudget);

        var worldTick = harness.Match.State.Battle.WorldTick;
        var round = harness.Match.State.Battle.Round;
        var backendVersion = domain.CaptureResource().BackendVersion;
        var submitted = harness.SubmitPlan(plan);
        Assert.True(submitted.Accepted);

        // Outer ATB tick/round are untouched; v3 scheduler ticks stayed inside the action macro.
        Assert.Equal(worldTick, harness.Match.State.Battle.WorldTick);
        Assert.Equal(round, harness.Match.State.Battle.Round);
        Assert.Equal(2, domain.LastWorldTick);
        Assert.True(harness.Match.State.Battle.Find(Unit(1))!.Acted);
        Assert.Null(harness.Match.State.Battle.PendingUnitId);
        Assert.Equal(4, harness.Match.State.Assembly.Find(Unit(1))!.Version);

        // The embedded v3 world consumed one jar and refreshed its derived monitor readout.
        var after = domain.CaptureResource();
        Assert.Equal(1, after.JarCount);
        Assert.True(after.BackendVersion > backendVersion);
        var refreshed = domain.FindReadout(order.Id)!;
        Assert.True(refreshed.Feasible);
        Assert.Equal((2, 4, after.BackendVersion), (refreshed.Stamp.WorldTick, refreshed.Stamp.AssemblyVersion, refreshed.Stamp.BackendVersion));
        Assert.NotEqual(token, refreshed.Stamp.Token);

        var resolved = Assert.Single(harness.Match.Events.Select(e => e.Event).OfType<OrderActionResolved>());
        Assert.Equal((Unit(1), order.Id.Value, OrderActionOutcome.Delivered, 1, 1),
            (resolved.Actor, resolved.OrderId, resolved.Outcome, resolved.DeliveredJars, resolved.TotalJars));
        Assert.Contains(domain.Events, e => e is OrderMacroCompletedEvent { Outcome: OrderMacroOutcome.Delivered, DeliveredJars: 1, TotalJars: 1 });
        Assert.Contains(domain.Events.OfType<OrderMonitorRefreshedEvent>(), e => e.Reason == MonitorRefreshReason.OrderExecuted);
    }

    [Fact]
    public void Assembly_change_trigger_refreshes_readouts_and_stales_old_order_tokens()
    {
        var scenario = CreateV3Scenario();
        using var harness = scenario.Harness;
        var domain = harness.Domain(1);
        var order = scenario.Order;
        Assert.True(harness.BeginBattle());
        Assert.True(harness.AdvanceTick());
        Assert.True(harness.AdvanceTick());

        var oldToken = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.True(harness.Disable(1, scenario.Producer.Id, AssemblyChangeTrigger.ActionEffect).Accepted);
        Assert.Equal(5, domain.AssemblyVersion);
        Assert.Equal(5, harness.Match.State.Assembly.Find(Unit(1))!.Version);
        var refreshedToken = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.NotEqual(oldToken, refreshedToken);
        Assert.Equal(2, domain.CaptureResource().JarCount);

        var stale = harness.PreviewPlan(OrderPlan(order, oldToken));
        Assert.False(stale.Accepted);
        Assert.Equal((ActionRejectCode.OrderReadoutStale, 0), (stale.Reject!.Code, stale.Reject.StepIndex));
        var staleSubmit = harness.SubmitPlan(OrderPlan(order, oldToken));
        Assert.False(staleSubmit.Accepted);
        Assert.Equal(ActionRejectCode.OrderReadoutStale, staleSubmit.Reject!.Code);
        Assert.Equal(Unit(1), harness.Match.State.Battle.PendingUnitId);
        Assert.Equal(2, domain.CaptureResource().JarCount);

        // Phase/event and external-command triggers are recorded as provenance only.
        Assert.True(harness.Enable(1, scenario.Producer.Id, AssemblyChangeTrigger.PhaseEvent).Accepted);
        Assert.True(harness.Disable(1, scenario.Producer.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);
        var triggers = harness.Match.Events.Select(e => e.Event).OfType<AssemblyChanged>().Select(e => e.Trigger).ToArray();
        Assert.Equal(
            [AssemblyChangeTrigger.ActionEffect, AssemblyChangeTrigger.PhaseEvent, AssemblyChangeTrigger.ExternalCommand],
            triggers[^3..]);

        var finalToken = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.True(harness.PreviewPlan(OrderPlan(order, finalToken)).Accepted);
        Assert.True(harness.SubmitPlan(OrderPlan(order, finalToken)).Accepted);
        Assert.Equal(1, domain.CaptureResource().JarCount);
        Assert.Equal(
            OrderActionOutcome.Delivered,
            Assert.Single(harness.Match.Events.Select(e => e.Event).OfType<OrderActionResolved>()).Outcome);
    }

    [Fact]
    public void Failed_blocked_cancelled_and_limit_order_actions_are_distinct_and_do_not_rollback_world()
    {
        var outcomes = new[]
        {
            OrderMacroOutcome.Failed,
            OrderMacroOutcome.Aborted,
            OrderMacroOutcome.Blocked,
            OrderMacroOutcome.LimitReached,
            OrderMacroOutcome.Cancelled,
        };
        foreach (var outcome in outcomes)
        {
            var factory = new ScriptedBackendFactory { NextOutcome = outcome };
            using var harness = IntegratedDuelHarness.Create(
                11,
                IntegrationFixtures.StubUnit(1, KernelSide.Player0, 1, factory, baseTick: 2),
                IntegrationFixtures.V3Unit(2, KernelSide.Player1, 4, baseTick: 3));
            var backend = factory.Last!;
            Assert.True(backend.AddJar(IntegrationFixtures.Wood, LiquidKind.Yin));
            var domain = harness.Domain(1);
            var order = domain.CreateOrder(IntegrationFixtures.Order());
            Assert.True(harness.Install(1, order.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);
            Assert.True(harness.BeginBattle());
            Assert.True(harness.AdvanceTick());
            Assert.True(harness.AdvanceTick());

            var token = domain.FindReadout(order.Id)!.Stamp.Token;
            Assert.Equal(1, domain.CaptureResource().JarCount);
            var tick = harness.Match.State.Battle.WorldTick;
            Assert.True(harness.SubmitPlan(OrderPlan(order, token)).Accepted);

            var resolved = Assert.Single(harness.Match.Events.Select(e => e.Event).OfType<OrderActionResolved>());
            Assert.Equal(outcome.ToString(), resolved.Outcome.ToString());
            Assert.Equal(tick, harness.Match.State.Battle.WorldTick);
            Assert.True(harness.Match.State.Battle.Find(Unit(1))!.Acted);
            // The backend side effect (consumed jar) is committed even on failed/cancelled outcomes.
            Assert.Equal(0, domain.CaptureResource().JarCount);
            // A committed transaction may have executed on the isolated fork; the observable
            // contract is the committed event/domain state, not the root backend's call counter.
            Assert.Contains(domain.Events, e => e is OrderMacroCompletedEvent completed && completed.Outcome == outcome);
        }
    }

    [Fact]
    public void Integrated_order_scenario_replays_deterministically_on_fresh_domains()
    {
        var original = CreateV3Scenario(seed: 19);
        using (original.Harness)
        {
            Assert.True(original.Harness.BeginBattle());
            Assert.True(original.Harness.AdvanceTick());
            Assert.True(original.Harness.AdvanceTick());
            var token = original.Harness.Domain(1).FindReadout(original.Order.Id)!.Stamp.Token;
            Assert.True(original.Harness.SubmitPlan(OrderPlan(original.Order, token)).Accepted);
            var log = original.Harness.Match.ExportReplay();
            Assert.Contains(log.Commands, c => c.CommandId == KernelCommandIds.SubmitPlan);

            var fresh = CreateV3Scenario(seed: 19);
            using (fresh.Harness)
            {
                var replay = fresh.Harness.ReplayFrom(log);
                Assert.True(replay.Ok, replay.Failure?.Code.ToString());
                Assert.Equal(log.FinalDigest, replay.Match!.ExportReplay().FinalDigest);
                Assert.Equal(
                    DescribeDomain(original.Harness.Domain(1)),
                    DescribeDomain(fresh.Harness.Domain(1)));
                Assert.Equal(
                    OrderActionOutcome.Delivered,
                    Assert.Single(replay.Match.Events.Select(e => e.Event).OfType<OrderActionResolved>()).Outcome);
            }
        }
    }

    [Fact]
    public void Shared_global_tick_drives_live_domains_and_dead_domains_freeze()
    {
        using var harness = IntegratedDuelHarness.Create(
            23,
            IntegrationFixtures.V3Unit(1, KernelSide.Player0, 1, baseTick: 2),
            IntegrationFixtures.V3Unit(2, KernelSide.Player1, 4, baseTick: 3),
            IntegrationFixtures.V3Unit(3, KernelSide.Player1, 5, baseTick: 5));
        var domain1 = harness.Domain(1);
        var domain2 = harness.Domain(2);
        var producer1 = domain1.CreateProducer(IntegrationFixtures.Producer());
        var producer2 = domain2.CreateProducer(IntegrationFixtures.Producer());
        Assert.True(harness.Install(1, producer1.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);
        Assert.True(harness.Install(2, producer2.Id, AssemblyChangeTrigger.ExternalCommand).Accepted);

        Assert.True(harness.BeginBattle());
        Assert.True(harness.AdvanceTick());
        Assert.Equal((1, 1), (domain1.CaptureResource().JarCount, domain2.CaptureResource().JarCount));
        Assert.Equal((1, 1), (domain1.LastWorldTick, domain2.LastWorldTick));
        Assert.True(harness.AdvanceTick());
        Assert.Equal((2, 2), (domain1.CaptureResource().JarCount, domain2.CaptureResource().JarCount));
        Assert.Equal(Unit(1), harness.Match.State.Battle.PendingUnitId);

        Assert.True(harness.Kill(2));
        Assert.True(domain2.IsFrozen);
        Assert.Equal(2, domain2.CaptureResource().JarCount);
        Assert.Equal(2, domain2.LastWorldTick);
        var frozenEvents = domain2.Events.Count;

        Assert.True(harness.SubmitPlan(KernelPlan.Empty).Accepted);
        Assert.True(harness.AdvanceTick());
        Assert.Equal(3, domain1.LastWorldTick);
        Assert.Equal(3, domain1.CaptureResource().JarCount);
        Assert.Equal(2, domain2.LastWorldTick);
        Assert.Equal(2, domain2.CaptureResource().JarCount);
        Assert.True(domain2.IsFrozen);
        Assert.Equal(frozenEvents, domain2.Events.Count);
    }

    private static UnitId Unit(int value) => new(value);

    private static string DescribeDomain(CharacterDomain domain)
    {
        var resource = domain.CaptureResource();
        var readouts = string.Join(";", domain.Readouts.Select(r =>
            $"{r.ModuleId.Value}:{r.Stamp.Token}:{r.Feasible}:{r.PlannerCost}:{r.TotalJars}"));
        var events = string.Join(";", domain.Events.Select(e => $"{e.Sequence}:{e.GetType().Name}"));
        return $"v{domain.AssemblyVersion};tick={domain.LastWorldTick};jars={resource.JarCount};liquid={string.Join(",", resource.LiquidStocks.Select(s => $"{s.Liquid}:{s.Count}"))};backend={resource.BackendVersion};readouts={readouts};events={events}";
    }

    private sealed class ScriptedBackendFactory : ICharacterDomainBackendFactory
    {
        public OrderMacroOutcome NextOutcome { get; set; } = OrderMacroOutcome.Delivered;

        public ScriptedBackend? Last { get; private set; }

        public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
        {
            Last = new ScriptedBackend(spec, NextOutcome);
            return Last;
        }
    }

    /// <summary>Minimal deterministic backend used to exercise failure/blocked/cancelled outcomes.</summary>
    private sealed class ScriptedBackend(CharacterDomainBackendSpec spec, OrderMacroOutcome nextOutcome)
        : IForkableCharacterDomainBackend
    {
        private int _version;
        private int _jars;
        private BackendModuleHandle? _workbench;

        public string BackendId => "scripted";

        public OrderMacroOutcome NextOutcome { get; } = nextOutcome;

        public int ExecuteCalls { get; private set; }

        public ResourceView CaptureResource()
            => new(_version, _jars, spec.Setup.ResourceJarCapacity, spec.Setup.ResourceLiquidCapacity, []);

        public bool AddLiquid(LiquidKind liquid, int count)
        {
            _version++;
            return true;
        }

        public bool AddJar(ShapeId shape, LiquidKind liquid)
        {
            if (!spec.Shapes.Contains(shape))
            {
                return false;
            }

            _jars++;
            _version++;
            return true;
        }

        public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
        {
            if (_workbench is not null)
            {
                return new BackendModuleInstallResult(false, null, "SlotOccupied");
            }

            _workbench = BackendModuleHandle.New();
            _version++;
            return new BackendModuleInstallResult(true, _workbench, null);
        }

        public bool RemoveWorkbench(BackendModuleHandle handle)
        {
            if (_workbench != handle)
            {
                return false;
            }

            _workbench = null;
            _version++;
            return true;
        }

        public OrderPreviewView PreviewOrder(OrderModuleDefinition definition)
            => new(_jars > 0, _jars > 0 ? null : "NotFeasible", 2, 1, _version);

        public OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks)
        {
            ExecuteCalls++;
            if (_jars <= 0)
            {
                return new OrderExecutionView(OrderMacroOutcome.NotStarted, "NotFeasible", 0, 1, 0, 0);
            }

            // Committed side effect persists even when the terminal outcome is a failure.
            _jars--;
            _version++;
            return new OrderExecutionView(
                NextOutcome,
                NextOutcome == OrderMacroOutcome.Delivered ? null : NextOutcome.ToString(),
                NextOutcome == OrderMacroOutcome.Delivered ? 1 : 0,
                1,
                1,
                2);
        }

        public void Dispose()
        {
        }

        public ICharacterDomainBackend CreateFork() => new ScriptedBackend(spec, NextOutcome)
        {
            _version = _version,
            _jars = _jars,
            _workbench = _workbench,
            ExecuteCalls = ExecuteCalls,
        };
    }
}

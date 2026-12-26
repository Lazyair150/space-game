using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class OrderActionTests
{
    private static (CharacterDomain Domain, FakeDomainBackend Backend, ProducerModuleInstance Producer, OrderModuleInstance Order) FeasibleOrder(
        IOrderLifecyclePolicy? lifecycle = null)
    {
        var factory = new FakeBackendFactory();
        var setup = DomainFixtures.Setup(jarCapacity: 2, liquidCapacity: 2);
        var domain = CharacterDomain.Create(setup, factory, lifecycle);
        var backend = factory.Last!;
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(DomainFixtures.Order("order-action"));
        Assert.True(domain.Install(order.Id).Accepted);
        Assert.True(domain.Install(producer.Id).Accepted);
        domain.OnWorldTickEnd(1);
        Assert.True(domain.FindReadout(order.Id)!.Feasible);
        return (domain, backend, producer, order);
    }

    [Fact]
    public void Order_action_preview_requires_current_readout_token_and_rechecks_authoritatively()
    {
        var (domain, backend, producer, order) = FeasibleOrder();
        using var _ = domain;
        var token = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.True(ReadoutStamp.TryParse(token, out var parsed));
        Assert.Equal(domain.FindReadout(order.Id)!.Stamp, parsed);

        var preview = domain.PreviewOrderAction(order.Id, token);
        Assert.Equal(OrderActionReadiness.Feasible, preview.Readiness);
        Assert.Equal((1, 1), (preview.TotalJars, preview.PlannerCost));
        Assert.Equal(OrderActionReadiness.ReadoutRequired, domain.PreviewOrderAction(order.Id, null).Readiness);
        Assert.Equal(OrderActionReadiness.ReadoutRequired, domain.PreviewOrderAction(order.Id, " ").Readiness);
        Assert.Equal(OrderActionReadiness.ReadoutStale, domain.PreviewOrderAction(order.Id, "not-a-stamp").Readiness);
        Assert.Equal(OrderActionReadiness.NotFound, domain.PreviewOrderAction(new ModuleInstanceId(99), token).Readiness);
        Assert.Equal(OrderActionReadiness.NotFound, domain.PreviewOrderAction(producer.Id, token).Readiness);

        // Preview is pure: no events, no state/resource/readout changes, no backend execution.
        var resource = domain.CaptureResource();
        var events = domain.Events.Count;
        var readout = domain.FindReadout(order.Id);
        var attempt = domain.PreviewOrderAction(order.Id, token);
        Assert.Equal(OrderActionReadiness.Feasible, attempt.Readiness);
        Assert.Equal(resource, domain.CaptureResource());
        Assert.Equal(events, domain.Events.Count);
        Assert.Equal(readout, domain.FindReadout(order.Id));
        Assert.Equal(0, backend.OrderExecuteCalls);

        // Backend state changes without a refresh: authoritative recheck marks the old stamp stale.
        Assert.True(backend.AddJar(DomainFixtures.Wood, LiquidKind.Yin));
        var stale = domain.PreviewOrderAction(order.Id, token);
        Assert.Equal(OrderActionReadiness.ReadoutStale, stale.Readiness);
        Assert.Equal((0, 0), (stale.TotalJars, stale.PlannerCost));

        // A refresh produces a new stamp/token; old token is rejected, new token is feasible.
        domain.OnWorldTickEnd(2);
        var refreshedToken = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.NotEqual(token, refreshedToken);
        Assert.Equal(OrderActionReadiness.ReadoutStale, domain.PreviewOrderAction(order.Id, token).Readiness);
        Assert.Equal(OrderActionReadiness.Feasible, domain.PreviewOrderAction(order.Id, refreshedToken).Readiness);

        // Disabled order is unavailable even with a current-looking token.
        Assert.True(domain.Disable(order.Id).Accepted);
        var disabledToken = domain.FindReadout(order.Id)?.Stamp.Token ?? refreshedToken;
        Assert.Equal(OrderActionReadiness.Unavailable, domain.PreviewOrderAction(order.Id, disabledToken).Readiness);
    }

    [Fact]
    public void Order_action_execute_maps_terminal_outcomes_and_does_not_rollback_committed_world()
    {
        var (domain, backend, _, order) = FeasibleOrder();
        using var _ = domain;

        backend.NextOrderOutcome = OrderMacroOutcome.Blocked;
        var blockedToken = domain.FindReadout(order.Id)!.Stamp.Token;
        var blocked = domain.ExecuteOrderAction(order.Id, blockedToken, 8);
        Assert.Equal(OrderActionReadiness.Feasible, blocked.Readiness);
        Assert.NotNull(blocked.Execution);
        Assert.Equal(OrderMacroOutcome.Blocked, blocked.Execution!.Outcome);
        Assert.Equal(1, backend.OrderExecuteCalls);
        Assert.Contains(domain.Events, e => e is OrderMacroCompletedEvent { Outcome: OrderMacroOutcome.Blocked });

        // The committed world is not rolled back; nothing silently disappears.
        Assert.Equal(1, domain.CaptureResource().JarCount);
        var afterBlockedToken = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.Equal(1, backend.OrderExecuteCalls);

        backend.NextOrderOutcome = OrderMacroOutcome.Cancelled;
        var cancelled = domain.ExecuteOrderAction(order.Id, afterBlockedToken, 8);
        Assert.Equal(OrderMacroOutcome.Cancelled, cancelled.Execution!.Outcome);
        Assert.Contains(domain.Events, e => e is OrderMacroCompletedEvent { Outcome: OrderMacroOutcome.Cancelled });
        Assert.Equal(1, domain.CaptureResource().JarCount);

        backend.NextOrderOutcome = OrderMacroOutcome.Delivered;
        var deliverToken = domain.FindReadout(order.Id)!.Stamp.Token;
        var delivered = domain.ExecuteOrderAction(order.Id, deliverToken, 8);
        Assert.Equal(OrderMacroOutcome.Delivered, delivered.Execution!.Outcome);
        Assert.Equal(0, domain.CaptureResource().JarCount);
        Assert.Equal(3, backend.OrderExecuteCalls);

        // Infeasible action is rejected before touching the backend.
        var calls = backend.OrderExecuteCalls;
        Assert.Equal(OrderActionReadiness.Infeasible, domain.ExecuteOrderAction(order.Id, domain.FindReadout(order.Id)!.Stamp.Token, 8).Readiness);
        Assert.Equal(calls, backend.OrderExecuteCalls);
    }

    [Fact]
    public void Liquid_mismatched_order_remains_installed_and_exposes_runtime_infeasibility_reason()
    {
        var factory = new FakeBackendFactory();
        var domain = CharacterDomain.Create(DomainFixtures.Setup(), factory);
        using var _ = domain;
        var backend = factory.Last!;
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(DomainFixtures.Order(
            "order-yang-demand",
            ("wood", LiquidKind.Yang, 1)));

        Assert.True(domain.Install(order.Id).Accepted);
        Assert.True(domain.Install(producer.Id).Accepted);
        domain.OnWorldTickEnd(1);

        var readout = domain.FindReadout(order.Id)!;
        Assert.False(readout.Feasible);
        Assert.Equal("NotFeasible", readout.ErrorCode);
        Assert.Contains(domain.Events, item => item is OrderMonitorRefreshedEvent
        {
            Module: var module,
            Feasible: false,
            ErrorCode: "NotFeasible",
        } && module == order.Id);

        var token = readout.Stamp.Token;
        Assert.Equal(OrderActionReadiness.Infeasible, domain.PreviewOrderAction(order.Id, token).Readiness);
        Assert.Equal(OrderActionReadiness.Infeasible, domain.ExecuteOrderAction(order.Id, token, 8).Readiness);
        Assert.Equal(0, backend.OrderExecuteCalls);
        Assert.Equal(1, domain.CaptureResource().JarCount);
    }

    [Theory]
    [InlineData(1, 0, "BufferCapacityZero")]
    [InlineData(0, 2, "ProductionAmountZero")]
    public void Zero_output_producer_configuration_is_kept_but_reports_one_runtime_diagnostic(
        int amountPerCycle,
        int bufferCapacity,
        string expectedReason)
    {
        var factory = new FakeBackendFactory();
        var domain = CharacterDomain.Create(DomainFixtures.Setup(), factory);
        using var _ = domain;
        var producer = domain.CreateProducer(DomainFixtures.Producer(
            interval: 1,
            amount: amountPerCycle,
            buffer: bufferCapacity,
            id: "zero-output"));
        Assert.True(domain.Install(producer.Id).Accepted);

        domain.OnWorldTickEnd(1);
        domain.OnWorldTickEnd(2);

        Assert.Contains(domain.Modules, item => item.Id == producer.Id && item.Installed && item.Enabled);
        var diagnostic = Assert.Single(domain.Events.OfType<ProducerDeliveryBlockedEvent>());
        Assert.Equal(producer.Id, diagnostic.Module);
        Assert.Equal(expectedReason, diagnostic.Reason);
        Assert.Equal(0, diagnostic.Buffered);
        Assert.Equal(0, domain.CaptureResource().JarCount);
        Assert.Equal(expectedReason, producer.RuntimeBlockReason);
    }

    [Fact]
    public void Producer_delivery_rejection_reports_runtime_reason_without_discarding_buffered_output()
    {
        var factory = new FakeBackendFactory();
        var domain = CharacterDomain.Create(DomainFixtures.Setup(
            accepted: [LiquidKind.Yang],
            jarCapacity: 2,
            liquidCapacity: 2), factory);
        using var _ = domain;
        var producer = domain.CreateProducer(DomainFixtures.LiquidProducer(
            liquid: LiquidKind.Yin,
            interval: 1,
            amount: 1,
            buffer: 2,
            id: "blocked-output"));
        Assert.True(domain.Install(producer.Id).Accepted);

        domain.OnWorldTickEnd(1);
        var diagnostic = Assert.Single(domain.Events.OfType<ProducerDeliveryBlockedEvent>());
        Assert.Equal("ResourceDomainRejectedOutput", diagnostic.Reason);
        Assert.Equal(1, diagnostic.Buffered);
        Assert.Equal(1, producer.Buffered);

        domain.OnWorldTickEnd(2);
        Assert.Equal(2, domain.Events.OfType<ProducerDeliveryBlockedEvent>().Count());
        Assert.Equal("ResourceDomainRejectedOutput", producer.RuntimeBlockReason);
    }

    [Fact]
    public void Order_lifecycle_policy_is_replaceable_and_not_hardcoded()
    {
        var policy = new SingleUsePolicy();
        var (domain, backend, _, order) = FeasibleOrder(policy);
        using var _ = domain;

        var firstToken = domain.FindReadout(order.Id)!.Stamp.Token;
        var first = domain.ExecuteOrderAction(order.Id, firstToken, 8);
        Assert.Equal(OrderMacroOutcome.Delivered, first.Execution!.Outcome);
        Assert.Equal(1, policy.Recorded);

        // Repeat/consumption semantics come from the injected policy, not from the domain.
        var secondToken = domain.FindReadout(order.Id)!.Stamp.Token;
        Assert.Equal(OrderActionReadiness.Unavailable, domain.PreviewOrderAction(order.Id, secondToken).Readiness);
        Assert.Equal(OrderActionReadiness.Unavailable, domain.ExecuteOrderAction(order.Id, secondToken, 8).Readiness);
        Assert.Equal(1, backend.OrderExecuteCalls);
        var direct = domain.ExecuteOrderMacro(order.Id, 8);
        Assert.False(direct.Accepted);
        Assert.Equal(DomainRejectCode.OrderLifecycleRejected, direct.Reject);
        Assert.Equal(1, backend.OrderExecuteCalls);

        // A fresh stateless domain still permits repeat attempts (default has no invented rule).
        var (stateless, statelessBackend, _, statelessOrder) = FeasibleOrder();
        using var __ = stateless;
        Assert.Equal(OrderMacroOutcome.Delivered, stateless.ExecuteOrderMacro(statelessOrder.Id, 8).Execution!.Outcome);
        stateless.OnWorldTickEnd(2);
        Assert.Equal(OrderMacroOutcome.Delivered, stateless.ExecuteOrderMacro(statelessOrder.Id, 8).Execution!.Outcome);
        Assert.Equal(2, statelessBackend.OrderExecuteCalls);
    }

    [Fact]
    public void Readout_stamp_token_roundtrips_and_rejects_malformed_values()
    {
        foreach (var stamp in new[]
                 {
                     new ReadoutStamp(0, 1, 0),
                     new ReadoutStamp(7, 12, 345),
                     new ReadoutStamp(13, 4, 99),
                 })
        {
            Assert.True(ReadoutStamp.TryParse(stamp.Token, out var parsed));
            Assert.Equal(stamp, parsed);
        }

        foreach (var bad in new[] { null, "", " ", "1.2", "a.2.3", "1.0.3", "1.2.-1", "1.2.3.4", " 1.2.3" })
        {
            Assert.False(ReadoutStamp.TryParse(bad, out _));
        }
    }

    private sealed class SingleUsePolicy : IOrderLifecyclePolicy
    {
        public int Recorded { get; private set; }

        public bool CanExecute(OrderModuleInstance order) => Recorded == 0;

        public void RecordOutcome(OrderModuleInstance order, OrderMacroOutcome outcome) => Recorded++;
    }
}

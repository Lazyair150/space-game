using System.Reflection;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Transaction falsification probes for the confirmed authority. Faults are injected only
/// inside a clone; the live root must remain byte-for-byte equivalent on every public surface
/// until a staged operation has completed and adopted.
/// </summary>
public sealed class TransactionTests
{
    private sealed class InjectedTransactionFaultException : Exception
    {
        public InjectedTransactionFaultException(string operation, int unitId)
            : base($"Injected {operation} fault for unit {unitId}.")
        {
        }
    }

    private sealed class FaultSwitch
    {
        public int? ThrowAfterAddJarOnUnitId { get; set; }

        public int? ThrowAfterOrderOnUnitId { get; set; }

        public void AfterAddJar(int unitId)
        {
            if (ThrowAfterAddJarOnUnitId == unitId)
            {
                ThrowAfterAddJarOnUnitId = null;
                throw new InjectedTransactionFaultException("after-AddJar", unitId);
            }
        }

        public void AfterOrder(int unitId)
        {
            if (ThrowAfterOrderOnUnitId == unitId)
            {
                ThrowAfterOrderOnUnitId = null;
                throw new InjectedTransactionFaultException("after-ExecuteOrder", unitId);
            }
        }
    }

    private sealed class FaultingBackend : IForkableCharacterDomainBackend
    {
        private readonly IForkableCharacterDomainBackend _inner;
        private readonly FaultSwitch _faults;
        private readonly int _unitId;

        public FaultingBackend(IForkableCharacterDomainBackend inner, FaultSwitch faults, int unitId)
        {
            _inner = inner;
            _faults = faults;
            _unitId = unitId;
        }

        public string BackendId => _inner.BackendId;

        public ResourceView CaptureResource() => _inner.CaptureResource();

        public bool AddLiquid(LiquidKind liquid, int count) => _inner.AddLiquid(liquid, count);

        public bool AddJar(ShapeId shape, LiquidKind liquid)
        {
            var accepted = _inner.AddJar(shape, liquid);
            _faults.AfterAddJar(_unitId);
            return accepted;
        }

        public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
            => _inner.InstallWorkbench(definition);

        public bool RemoveWorkbench(BackendModuleHandle handle) => _inner.RemoveWorkbench(handle);

        public OrderPreviewView PreviewOrder(OrderModuleDefinition definition)
            => _inner.PreviewOrder(definition);

        public OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks)
        {
            var result = _inner.ExecuteOrder(definition, maxSchedulerTicks);
            _faults.AfterOrder(_unitId);
            return result;
        }

        public ICharacterDomainBackend CreateFork()
            => new FaultingBackend(
                (IForkableCharacterDomainBackend)_inner.CreateFork(),
                _faults,
                _unitId);

        public bool RetainAfterFork(ICharacterDomainBackend adoptedFork)
            => adoptedFork is FaultingBackend faulting
                && _inner.RetainAfterFork(faulting._inner);

        public void Dispose() => _inner.Dispose();
    }

    private sealed class FaultingBackendFactory(FaultSwitch faults) : ICharacterDomainBackendFactory
    {
        public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
            => new FaultingBackend(
                new V3DomainBackend(spec),
                faults,
                spec.Setup.Id.Value);
    }

    private static AuthoritySession CreateFaultSession(
        FaultSwitch faults,
        ulong seed = 71,
        bool withOrder = true)
    {
        var factory = new FaultingBackendFactory(faults);
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6) with { BackendFactory = factory },
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6) with { BackendFactory = factory });
        AuthorityFixtures.InstallProducer(session, 1, "transaction-producer");
        if (withOrder)
        {
            AuthorityFixtures.InstallWorkbench(session, 1, "transaction-workbench");
            AuthorityFixtures.InstallOrder(session, 1, "transaction-order");
        }
        else
        {
            AuthorityFixtures.InstallProducer(session, 2, "transaction-producer-p1");
        }

        AuthorityFixtures.BindBoth(session);
        return session;
    }

    private static ReadoutProjection ReachFeasibleOrder(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "transaction-drive-start");
        for (var step = 0; step < 80; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                if (pending == 1)
                {
                    var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
                    var readout = own.Domain.Readouts.FirstOrDefault(r => r.Feasible);
                    if (readout is not null)
                    {
                        return readout;
                    }
                }

                var seat = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                var ack = session.SubmitIntent(
                    seat,
                    AuthorityFixtures.PlanIntent(session, seat, [], id: $"transaction-pass-{step}"));
                Assert.True(ack.Accepted, $"{seat} pass: {ack.Reject}/{ack.ActionReject?.Code}");
            }
            else
            {
                var ack = session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(
                        session,
                        PlayerSide.Player0,
                        IntentKind.AdvanceTick,
                        id: $"transaction-tick-{step}"));
                Assert.True(ack.Accepted, $"advance: {ack.Reject}");
            }
        }

        Assert.Fail("Player0 never reached a pending turn with a feasible v3 order readout.");
        return null!;
    }

    private static string PublicSnapshot(AuthoritySession session)
        => AuthorityFixtures.Json(new
        {
            revision = session.Revision,
            status = session.Status,
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            p0Events = session.GetEventsAfter(ViewerScope.Player0, 0),
            p1Events = session.GetEventsAfter(ViewerScope.Player1, 0),
            spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });

    [Fact]
    public void A_fault_during_ordered_tick_end_rolls_back_every_domain_and_the_tick()
    {
        var faults = new FaultSwitch();
        using var session = CreateFaultSession(faults, withOrder: false);
        AuthorityFixtures.Begin(session, "tick-transaction-begin");
        var before = PublicSnapshot(session);

        // Unit 1 already added its jar to its fork. Unit 2's fork performs the same state
        // change and then throws, so the whole cross-domain tick must be abandoned.
        faults.ThrowAfterAddJarOnUnitId = 2;
        var error = Assert.Throws<InjectedTransactionFaultException>(
            () => AuthorityFixtures.Advance(session));
        Assert.Contains("after-AddJar", error.Message, StringComparison.Ordinal);

        Assert.Equal(before, PublicSnapshot(session));
        Assert.All(
            new[] { session.GetView(ViewerScope.Player0), session.GetView(ViewerScope.Player1) },
            view => Assert.All(view.OwnUnits!, unit => Assert.Equal(0, unit.Domain.LastWorldTick)));

        // The fault was consumed by the abandoned fork. A fresh retry must not be blocked by
        // a stale staged transaction, and must show the effects that were hidden above.
        Assert.Null(faults.ThrowAfterAddJarOnUnitId);
        var retry = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.AdvanceTick,
                id: "tick-transaction-retry"));
        Assert.True(retry.Accepted, retry.Reject?.ToString());

        var p0Unit = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var p1Unit = session.GetView(ViewerScope.Player1).OwnUnits!.Single(u => u.UnitId == 2);
        Assert.Equal(1, p0Unit.Domain.LastWorldTick);
        Assert.Equal(1, p1Unit.Domain.LastWorldTick);
        Assert.Equal(1, p0Unit.Domain.JarCount);
        Assert.Equal(1, p1Unit.Domain.JarCount);
        Assert.NotEqual(before, PublicSnapshot(session));
    }

    [Fact]
    public void A_fault_after_order_execution_rolls_back_the_whole_submit_plan()
    {
        var faults = new FaultSwitch();
        using var session = CreateFaultSession(faults);
        var readout = ReachFeasibleOrder(session);
        var before = PublicSnapshot(session);
        var beforeJars = session.GetView(ViewerScope.Player0).OwnUnits!
            .Single(u => u.UnitId == 1).Domain.JarCount;
        var step = new ActionPlanStep
        {
            ActionId = "combat.order",
            TargetUnitId = 2,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };

        // The genuine v3 order executes inside the staged domain, then the test backend
        // throws. The kernel must not commit and no resource/event/readout may leak.
        faults.ThrowAfterOrderOnUnitId = 1;
        var error = Assert.Throws<InjectedTransactionFaultException>(
            () => session.SubmitIntent(
                PlayerSide.Player0,
                AuthorityFixtures.PlanIntent(
                    session,
                    PlayerSide.Player0,
                    [step],
                    id: "order-transaction-fault")));
        Assert.Contains("after-ExecuteOrder", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, PublicSnapshot(session));
        Assert.Null(faults.ThrowAfterOrderOnUnitId);

        var beforeRevision = session.Revision;
        var retry = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [step],
                id: "order-transaction-retry"));
        Assert.True(retry.Accepted, retry.Reject?.ToString() ?? retry.ActionReject?.Code.ToString());
        Assert.Equal(beforeRevision + 1, session.Revision);
        Assert.NotEqual(before, PublicSnapshot(session));
        var after = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain;
        Assert.Equal(beforeJars - 1, after.JarCount);
    }

    [Fact]
    public void Draft_rebuild_fails_closed_when_an_accepted_state_change_was_not_recorded()
    {
        var faults = new FaultSwitch();
        using var session = CreateFaultSession(faults);
        ReachFeasibleOrder(session);

        var field = typeof(AuthoritySession).GetField(
            "_history",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var history = Assert.IsType<List<Action<AuthoritySession>>>(field!.GetValue(session));
        Assert.NotEmpty(history);

        // Simulate a future code path that accepts a state change but forgets to append its
        // replay operation. Rebuilding from the incomplete log must not silently return a
        // branch that differs from the live confirmed authority.
        history.RemoveAt(history.Count - 1);
        var error = Assert.Throws<InvalidOperationException>(
            () => session.OpenActionDraft(PlayerSide.Player0));
        Assert.Contains("history", error.Message, StringComparison.OrdinalIgnoreCase);
    }
}

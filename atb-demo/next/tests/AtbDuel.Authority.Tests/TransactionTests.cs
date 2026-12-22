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

        public int? ThrowAfterRetainOnUnitId { get; set; }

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

        public void AfterRetain(int unitId)
        {
            if (ThrowAfterRetainOnUnitId == unitId)
            {
                ThrowAfterRetainOnUnitId = null;
                throw new InjectedTransactionFaultException("after-RetainAfterFork", unitId);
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
        {
            var retained = adoptedFork is FaultingBackend faulting
                && _inner.RetainAfterFork(faulting._inner);
            _faults.AfterRetain(_unitId);
            return retained;
        }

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

        var ledgerField = typeof(AuthoritySession).GetField(
            "_intents",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(ledgerField);
        var ledger = ledgerField!.GetValue(session);
        Assert.NotNull(ledger);
        var field = ledger!.GetType().GetField("_history", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var history = Assert.IsType<List<Action<AuthoritySession>>>(field!.GetValue(ledger));
        Assert.NotEmpty(history);

        // Simulate a future code path that accepts a state change but forgets to append its
        // replay operation. Rebuilding from the incomplete log must not silently return a
        // branch that differs from the live confirmed authority.
        history.RemoveAt(history.Count - 1);
        var error = Assert.Throws<InvalidOperationException>(
            () => session.OpenActionDraft(PlayerSide.Player0));
        Assert.Contains("history", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_exception_after_kernel_acceptance_quarantines_without_publishing_partial_state()
    {
        var faults = new FaultSwitch();
        using var session = CreateFaultSession(faults);
        ReachFeasibleOrder(session);
        var beforeRevision = session.Revision;
        var beforeP0 = session.GetView(ViewerScope.Player0);
        var beforeP1 = session.GetView(ViewerScope.Player1);
        var beforeSpectator = session.GetView(ViewerScope.Spectator);
        var beforeEvents = (session.GetEventsAfter(ViewerScope.Player0, 0),
            session.GetEventsAfter(ViewerScope.Player1, 0),
            session.GetEventsAfter(ViewerScope.Spectator, 0));

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draftId = opened.Draft!.DraftId;
        var appended = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 });
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        Assert.NotNull(session.GetActionDraftView(PlayerSide.Player0, draftId));

        // Unit 1 has already been adopted into the root when unit 2's backend throws from the
        // post-kernel commit. The authority must expose a terminal fault, never the half-commit.
        faults.ThrowAfterRetainOnUnitId = 2;
        var ack = session.ConfirmActionDraft(PlayerSide.Player0, draftId, "fault-after-adopt");

        Assert.False(ack.Accepted);
        Assert.Equal(AuthorityRejectCode.SessionFaulted, ack.Reject);
        Assert.Equal(AuthoritySessionStatus.Faulted, session.Status);
        Assert.Equal(beforeRevision, session.Revision);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draftId));
        var faultedSpectator = session.GetView(ViewerScope.Spectator);
        Assert.Equal(AuthoritySessionStatus.Faulted, faultedSpectator.Status);
        Assert.Equal(
            AuthorityFixtures.Json(beforeSpectator),
            AuthorityFixtures.Json(faultedSpectator with { Status = beforeSpectator.Status }));
        Assert.Equal(AuthoritySessionStatus.Faulted, session.GetView(ViewerScope.Player1).Status);
        Assert.Equal(
            AuthorityFixtures.Json(beforeP1),
            AuthorityFixtures.Json(session.GetView(ViewerScope.Player1) with { Status = beforeP1.Status }));
        var faultedP0 = session.GetView(ViewerScope.Player0);
        Assert.Equal(AuthoritySessionStatus.Faulted, faultedP0.Status);
        Assert.Equal(
            AuthorityFixtures.Json(beforeP0),
            AuthorityFixtures.Json(faultedP0 with { Status = beforeP0.Status }));
        Assert.Equal(AuthorityFixtures.Json(beforeEvents.Item1), AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player0, 0)));
        Assert.Equal(AuthorityFixtures.Json(beforeEvents.Item2), AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player1, 0)));
        Assert.Equal(AuthorityFixtures.Json(beforeEvents.Item3), AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Spectator, 0)));

        var replay = session.ExportProjectedReplay(ViewerScope.Player0);
        Assert.Equal(AuthoritySessionStatus.Faulted, replay.FinalView.Status);
        Assert.Equal(AuthorityFixtures.Json(beforeEvents.Item1), AuthorityFixtures.Json(replay.Events));

        var later = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick));
        Assert.False(later.Accepted);
        Assert.Equal(AuthorityRejectCode.SessionFaulted, later.Reject);
        Assert.Throws<InvalidOperationException>(() => session.Pause());
        Assert.Throws<InvalidOperationException>(() => session.Resume());
        Assert.Equal(AuthoritySessionStatus.Faulted, session.Status);
        Assert.Equal(beforeRevision, session.Revision);
    }

    [Fact]
    public void Configuration_is_frozen_after_accepted_begin_and_remains_editable_before_it()
    {
        using var session = AuthorityFixtures.NewSession(
            93,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        AuthorityFixtures.BindBoth(session);
        var producer = session.CreateProducer(1, AuthorityFixtures.ProducerDef("setup-edit"));
        Assert.True(session.InstallModule(1, producer.Id.Value).Accepted);
        Assert.NotEmpty(session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Modules);

        AuthorityFixtures.Begin(session, "begin-locks-configuration");
        var revision = session.Revision;
        var assemblyVersion = session.GetView(ViewerScope.Player1).OwnUnits!.Single(u => u.UnitId == 2).Domain.AssemblyVersion;

        Assert.Throws<InvalidOperationException>(() =>
            session.CreateProducer(1, AuthorityFixtures.ProducerDef("post-begin-create")));
        var disabled = session.DisableModule(1, producer.Id.Value);
        Assert.False(disabled.Accepted);
        Assert.Equal("ConfigurationLocked", disabled.RejectCode);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(assemblyVersion, session.GetView(ViewerScope.Player1).OwnUnits!.Single(u => u.UnitId == 2).Domain.AssemblyVersion);

        // A rejected command before any kernel mutation (unbound seat, wrong revision) must not
        // lock configuration either. Use a fresh session so its first BeginBattle is still ahead.
        using var rejected = AuthorityFixtures.NewSession(
            94,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        var notBound = rejected.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(rejected, PlayerSide.Player0, IntentKind.BeginBattle));
        Assert.Equal(AuthorityRejectCode.SeatNotBound, notBound.Reject);
        var stillEditable = rejected.CreateProducer(1, AuthorityFixtures.ProducerDef("not-bound-still-setup"));
        Assert.NotNull(stillEditable);
        AuthorityFixtures.BindBoth(rejected);
        var stale = rejected.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(rejected, PlayerSide.Player0, IntentKind.BeginBattle, expectedRevision: 99));
        Assert.Equal(AuthorityRejectCode.StaleRevision, stale.Reject);
        Assert.NotNull(rejected.CreateProducer(1, AuthorityFixtures.ProducerDef("stale-still-setup")));
    }
}

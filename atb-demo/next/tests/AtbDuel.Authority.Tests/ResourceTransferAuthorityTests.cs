using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Resource transfer is an attached effect of a successful prep.swap, never a separately
/// submitted action. These tests exercise the real embedded v3 backend and the Authority
/// transaction boundary, including worlds prepared directly through the backend factory.
/// </summary>
public sealed class ResourceTransferAuthorityTests
{
    private static readonly ShapeId Wood = new("wood");
    private static readonly ShapeId Metal = new("metal");

    private sealed class TransferFaultSwitch
    {
        public bool Pending;
    }

    /// <summary>
    /// Wraps the real backend and, after the first successful source-to-target transfer has
    /// actually run, reports the optional capability as Faulted. This models a failure at the
    /// commit boundary without adding a test hook to production V3 code.
    /// </summary>
    private sealed class FaultingTransferBackend(
        IForkableCharacterDomainBackend inner,
        TransferFaultSwitch faults,
        int unitId) :
        IPreviewForkableCharacterDomainBackend,
        ICharacterDomainDetailSource,
        ICharacterDomainResourceTransferBackend
    {
        private bool _pending = faults.Pending;
        private bool _faulted;

        public string BackendId => inner.BackendId;
        public ResourceView CaptureResource()
            => _faulted && unitId is 1 or 2
                ? inner.CaptureResource() with { Faulted = true }
                : inner.CaptureResource();
        public bool AddLiquid(LiquidKind liquid, int count) => inner.AddLiquid(liquid, count);
        public bool AddJar(ShapeId shape, LiquidKind liquid) => inner.AddJar(shape, liquid);
        public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
            => inner.InstallWorkbench(definition);
        public bool RemoveWorkbench(BackendModuleHandle handle) => inner.RemoveWorkbench(handle);
        public OrderPreviewView PreviewOrder(OrderModuleDefinition definition) => inner.PreviewOrder(definition);
        public OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks)
            => inner.ExecuteOrder(definition, maxSchedulerTicks);
        public ResourceWorldDetailsView CaptureResourceDetails()
            => ((ICharacterDomainDetailSource)inner).CaptureResourceDetails();
        public ICharacterDomainBackend CreateFork()
            => new FaultingTransferBackend((IForkableCharacterDomainBackend)inner.CreateFork(), faults, unitId)
            {
                _pending = _pending,
                _faulted = _faulted,
            };
        public ICharacterDomainBackend CreatePreviewFork()
            => new FaultingTransferBackend(
                (IForkableCharacterDomainBackend)((IPreviewForkableCharacterDomainBackend)inner).CreatePreviewFork(),
                faults,
                unitId)
            {
                _pending = _pending,
                _faulted = _faulted,
            };
        public bool RetainAfterFork(ICharacterDomainBackend adoptedFork)
            => adoptedFork is FaultingTransferBackend other && inner.RetainAfterFork(other.Inner);
        public void Dispose() => inner.Dispose();

        private IForkableCharacterDomainBackend Inner => inner;

        public ResourceTransferAttempt ExecuteResourceTransfer(ICharacterDomainBackend target)
        {
            var raw = target is FaultingTransferBackend wrapped ? wrapped.Inner : target;
            var result = ((ICharacterDomainResourceTransferBackend)inner).ExecuteResourceTransfer(raw);
            if (unitId == 1 && _pending && result == ResourceTransferAttempt.Completed)
            {
                _pending = false;
                _faulted = true;
                return ResourceTransferAttempt.Faulted;
            }

            return result;
        }
    }

    private sealed class SeededBackendFactory(
        Dictionary<int, Action<V3DomainBackend>> seeds,
        TransferFaultSwitch? faults = null) : ICharacterDomainBackendFactory
    {
        public Dictionary<int, V3DomainBackend> Backends { get; } = new();

        public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
        {
            var backend = new V3DomainBackend(spec);
            if (seeds.TryGetValue(spec.Setup.Id.Value, out var seed))
            {
                seed(backend);
            }

            Backends[spec.Setup.Id.Value] = backend;
            return faults is null
                ? backend
                : new FaultingTransferBackend(backend, faults, spec.Setup.Id.Value);
        }
    }

    private static CharacterDomainSetup Domain(int unitId, int baseTick, ShapeId mainShape, LiquidKind stored)
    {
        var template = AuthorityFixtures.Role(baseTick: baseTick);
        var workbench = new WorkbenchModuleDefinition(
            $"wb-transfer-{unitId}",
            WorkbenchSlot.Main,
            6,
            6,
            [mainShape],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            stored,
            0);
        var role = template with
        {
            Id = $"role-transfer-{unitId}",
            World = template.World with { Workbench = workbench },
        };
        return CharacterDomainSetup.ForRole(
            new CharacterDomainId(unitId),
            role,
            ShapeCatalog.Default,
            [LiquidKind.Yin, LiquidKind.Yang],
            resourceJarCapacity: 3,
            resourceLiquidCapacity: 4);
    }

    private static (AuthoritySession Session, SeededBackendFactory Factory) CreateSwap(
        Action<V3DomainBackend>? seedX = null,
        Action<V3DomainBackend>? seedY = null,
        ShapeId xMain = default,
        ShapeId yMain = default,
        LiquidKind xStored = LiquidKind.Yin,
        LiquidKind yStored = LiquidKind.Yin,
        DuelWeaponDefinition? xWeapon = null,
        TransferFaultSwitch? faults = null,
        int xCell = 1,
        int yCell = 2,
        int enemyCell = 5,
        int yBaseTick = 90)
    {
        if (xMain.Value is null) xMain = Wood;
        if (yMain.Value is null) yMain = Wood;
        var seeds = new Dictionary<int, Action<V3DomainBackend>>
        {
            [1] = seedX ?? (_ => { }),
            [2] = seedY ?? (_ => { }),
        };
        var factory = new SeededBackendFactory(seeds, faults);
        var session = AuthorityFixtures.NewSession(
            41,
            AuthorityFixtures.Unit(
                1, PlayerSide.Player0, cell: xCell, baseTick: 2,
                domain: Domain(1, 2, xMain, xStored),
                currentWeaponId: "w-transfer-x",
                current: xWeapon) with { BackendFactory = factory },
            AuthorityFixtures.Unit(
                2, PlayerSide.Player0, cell: yCell, baseTick: yBaseTick,
                domain: Domain(2, yBaseTick, yMain, yStored),
                currentWeaponId: "w-transfer-y") with { BackendFactory = factory },
            AuthorityFixtures.Unit(
                3, PlayerSide.Player1, cell: enemyCell, baseTick: 90, maxHp: 20) with { BackendFactory = factory });
        AuthorityFixtures.BindBoth(session);
        return (session, factory);
    }

    private static void InstallSeedWorkbench(V3DomainBackend backend, ShapeId shape, LiquidKind stored)
    {
        var result = backend.InstallWorkbench(new WorkbenchModuleDefinition(
            "seed-workbench",
            WorkbenchSlot.Main,
            6,
            6,
            [shape],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            stored,
            0));
        Assert.True(result.Accepted, result.ErrorCode);
    }

    private static void SeedJar(V3DomainBackend backend, ShapeId shape, LiquidKind liquid)
        => Assert.True(backend.AddJar(shape, liquid));

    private static void SeedLiquid(V3DomainBackend backend, LiquidKind liquid, int count)
        => Assert.True(backend.AddLiquid(liquid, count));

    private static IntentAck Submit(AuthoritySession session, params ActionPlanStep[] steps)
        => session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, steps));

    private static void ReachFirstPending(AuthoritySession session)
    {
        for (var tick = 0; tick < 20
            && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; tick++)
        {
            AuthorityFixtures.Advance(session);
        }

        var battle = session.GetView(ViewerScope.Spectator).Battle;
        Assert.True(
            battle.PendingUnitId == 1,
            $"status={session.Status}; tick={battle.WorldTick}; pending={battle.PendingUnitId}; units={string.Join(",", battle.Units.Select(u => $"{u.UnitId}:{u.Side}:{u.Cell}:{u.Hp}"))}");
    }

    [Fact]
    public void Swap_attaches_same_liquid_fill_and_delivers_the_new_jar_to_the_target()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 2);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin));
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-begin");
        ReachFirstPending(session);

        var ack = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        var battle = session.GetView(ViewerScope.Spectator).Battle;
        Assert.Equal(2, battle.Units.Single(u => u.UnitId == 1).Cell);
        Assert.Equal(1, battle.Units.Single(u => u.UnitId == 2).Cell);

        var yDetails = factory.Backends[2].CaptureResourceDetails();
        var yResource = Assert.Single(yDetails.Zones, z => z.Zone == 0);
        var delivered = Assert.Single(yResource.Jars);
        Assert.Equal("木", delivered.Shape);
        Assert.Equal(LiquidKind.Yin, delivered.Liquid);
        Assert.Empty(Assert.Single(factory.Backends[1].CaptureResourceDetails().Zones, z => z.Zone == 0).Jars);
        var xWorkbench = Assert.Single(factory.Backends[1].CaptureResourceDetails().Workbenches);
        Assert.Equal((int)LiquidKind.Yin, xWorkbench.StoredLiquidType);
        Assert.Equal(1, xWorkbench.StoredLiquidCount);
    }

    [Fact]
    public void Completed_transfer_records_causal_owner_private_events_on_both_domains()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 1);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin));
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-events-begin");
        ReachFirstPending(session);

        var ack = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        var owner = session.GetView(ViewerScope.Player0);
        var x = owner.OwnUnits!.Single(u => u.UnitId == 1).Domain.DomainEvents
            .Single(e => e.Kind == ProjectedDomainEventKind.ResourceTransferred);
        var y = owner.OwnUnits!.Single(u => u.UnitId == 2).Domain.DomainEvents
            .Single(e => e.Kind == ProjectedDomainEventKind.ResourceTransferred);
        var swapped = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player0, 0),
            e => e.Kind == ProjectedEventKind.UnitsSwapped);
        Assert.Equal(ProjectedResourceTransferDirection.Outgoing, x.TransferDirection);
        Assert.Equal(ProjectedResourceTransferDirection.Incoming, y.TransferDirection);
        Assert.Equal(2, x.CounterpartDomainId);
        Assert.Equal(1, y.CounterpartDomainId);
        Assert.Equal(1, x.Amount);
        Assert.Equal(1, y.Amount);
        Assert.Equal(swapped.Sequence, x.CauseSequence);
        Assert.Equal(swapped.Sequence, y.CauseSequence);
        Assert.DoesNotContain(
            session.GetView(ViewerScope.Spectator).OwnUnits ?? [],
            unit => unit.Domain.DomainEvents.Count > 0);
        var replayOwner = session.ExportProjectedReplay(ViewerScope.Player0).FinalView.OwnUnits!;
        Assert.Contains(
            replayOwner.Single(u => u.UnitId == 2).Domain.DomainEvents,
            e => e.Kind == ProjectedDomainEventKind.ResourceTransferred
                && e.TransferDirection == ProjectedResourceTransferDirection.Incoming
                && e.CounterpartDomainId == 1
                && e.CauseSequence == swapped.Sequence);
    }

    [Fact]
    public void Swap_attaches_different_liquid_reshape_before_delivery()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Metal, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 2);
                SeedJar(backend, Metal, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yang),
            xMain: Metal,
            yMain: Wood,
            xStored: LiquidKind.Yin,
            yStored: LiquidKind.Yang);
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-reshape-begin");
        ReachFirstPending(session);

        var ack = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        var yResource = Assert.Single(factory.Backends[2].CaptureResourceDetails().Zones, z => z.Zone == 0);
        var delivered = Assert.Single(yResource.Jars);
        Assert.Equal("木", delivered.Shape);
        Assert.Equal(LiquidKind.Empty, delivered.Liquid);
        Assert.Equal(1, Assert.Single(factory.Backends[1].CaptureResourceDetails().Workbenches).StoredLiquidCount);
    }

    [Fact]
    public void Successful_swap_keeps_later_steps_running_in_the_same_plan()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 1);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin),
            xWeapon: new DuelWeaponDefinition("w-transfer-x", "blade", TickModifier: 0, DamagePerHit: 2, Range: 3));
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-followup-begin");
        ReachFirstPending(session);

        var ack = Submit(
            session,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 },
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 3 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        Assert.Equal(18, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 3).Hp);
        var yResource = Assert.Single(factory.Backends[2].CaptureResourceDetails().Zones, z => z.Zone == 0);
        Assert.Single(yResource.Jars);
    }

    [Fact]
    public void Draft_branch_transfers_only_in_its_private_world_until_confirmed()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 1);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin));
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-draft-begin");
        ReachFirstPending(session);
        var baseY = factory.Backends[2];
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var draftId = opened.Draft!.DraftId;

        var appended = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });

        Assert.True(appended.Accepted, $"{appended.Reject}/{appended.ActionReject?.Code}");
        Assert.Empty(Assert.Single(baseY.CaptureResourceDetails().Zones, z => z.Zone == 0).Jars);
        Assert.Equal(
            1,
            session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).Cell);

        var committed = session.ConfirmActionDraft(PlayerSide.Player0, draftId);

        Assert.True(committed.Accepted, $"{committed.Reject}/{committed.ActionReject?.Code}");
        Assert.Equal(
            2,
            session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).Cell);
        var ownY = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 2);
        var yResource = Assert.Single(ownY.Domain.World!.Zones, z => z.Zone == 0);
        Assert.Single(yResource.Jars);
    }

    [Fact]
    public void Swap_without_a_usable_workbench_only_swaps_positions()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                SeedLiquid(backend, LiquidKind.Yin, 2);
                SeedJar(backend, Wood, LiquidKind.Empty);
            });
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-none-begin");
        ReachFirstPending(session);
        var beforeY = factory.Backends[2].CaptureResourceDetails();

        var ack = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        var battle = session.GetView(ViewerScope.Spectator).Battle;
        Assert.Equal(2, battle.Units.Single(u => u.UnitId == 1).Cell);
        Assert.Equal(1, battle.Units.Single(u => u.UnitId == 2).Cell);
        var afterY = factory.Backends[2].CaptureResourceDetails();
        Assert.Equal(beforeY.Zones.SelectMany(z => z.Jars).ToArray(), afterY.Zones.SelectMany(z => z.Jars).ToArray());
        Assert.Equal(beforeY.Workbenches.Count, afterY.Workbenches.Count);
        Assert.NotEmpty(Assert.Single(factory.Backends[1].CaptureResourceDetails().Zones, z => z.Zone == 0).Jars);
    }

    [Fact]
    public void Fault_in_the_attached_transfer_is_terminal_and_aborts_later_steps()
    {
        var faults = new TransferFaultSwitch { Pending = true };
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 1);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin),
            xWeapon: new DuelWeaponDefinition("w-transfer-x", "blade", TickModifier: 0, DamagePerHit: 2, Range: 3),
            faults: faults);
        using var _ = session;
        AuthorityFixtures.Begin(session, "transfer-fault-begin");
        ReachFirstPending(session);

        var ack = Submit(
            session,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 },
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 3 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        Assert.Equal(AuthoritySessionStatus.Faulted, session.Status);
        var view = session.GetView(ViewerScope.Spectator);
        Assert.Equal(AuthoritySessionStatus.Faulted, view.Status);
        Assert.Equal(2, view.Battle.Units.Single(u => u.UnitId == 1).Cell);
        Assert.Equal(1, view.Battle.Units.Single(u => u.UnitId == 2).Cell);
        // The attached transfer completed before the injected commit failure; the following
        // attack step must not run because the pipeline was stopped at that boundary.
        Assert.Equal(20, view.Battle.Units.Single(u => u.UnitId == 3).Hp);
        var yResource = Assert.Single(factory.Backends[2].CaptureResourceDetails().Zones, z => z.Zone == 0);
        Assert.Single(yResource.Jars);
        var own = session.GetView(ViewerScope.Player0).OwnUnits!;
        Assert.True(own.Single(u => u.UnitId == 1).Domain.Frozen);
        Assert.True(own.Single(u => u.UnitId == 2).Domain.Frozen);
        Assert.Contains("resource-transfer", own.Single(u => u.UnitId == 1).Domain.FrozenReason);
        Assert.Contains("resource-transfer", own.Single(u => u.UnitId == 2).Domain.FrozenReason);

        var later = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });
        Assert.False(later.Accepted);
        Assert.Equal(AuthorityRejectCode.SessionFaulted, later.Reject);
        Assert.Throws<InvalidOperationException>(() => session.Pause());
        Assert.Throws<InvalidOperationException>(() => session.Resume());
        Assert.Equal(AuthoritySessionStatus.Faulted, session.Status);
        Assert.Equal(AuthoritySessionStatus.Faulted, session.ExportProjectedReplay(ViewerScope.Player0).FinalView.Status);

        var quarantinedView = AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator));
        var quarantinedEvents = AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Spectator, 0));
        var quarantinedDigest = session.ExportReplayDigest();
        Assert.False(session.AdminKill(3));
        Assert.Equal(quarantinedView, AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator)));
        Assert.Equal(quarantinedEvents, AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Spectator, 0)));
        Assert.Equal(quarantinedDigest, session.ExportReplayDigest());
    }

    [Fact]
    public void Preview_uses_the_post_transfer_world_for_later_steps_without_mutating_confirmed_state()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 1);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin),
            xCell: 2,
            yCell: 3,
            enemyCell: 4);
        using var _ = session;
        var baseX = factory.Backends[1];
        var baseY = factory.Backends[2];
        AuthorityFixtures.InstallOrder(session, 1, "transfer-preview-order");
        AuthorityFixtures.Begin(session, "transfer-preview-begin");
        ReachFirstPending(session);

        var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var readout = Assert.Single(own.Domain.Readouts, r => r.Feasible);
        var order = new ActionPlanStep
        {
            ActionId = "combat.order",
            TargetUnitId = 3,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };
        var swap = new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 };
        var before = AuthorityFixtures.Json(session.GetView(ViewerScope.Player0));
        var beforeX = AuthorityFixtures.Json(baseX.CaptureResourceDetails());
        var beforeY = AuthorityFixtures.Json(baseY.CaptureResourceDetails());

        var preview = session.PreviewActionPlan(
            PlayerSide.Player0,
            new ActionPlan { Steps = [swap, order] });

        Assert.False(preview.Accepted);
        Assert.Equal(1, preview.Reject?.StepIndex);
        Assert.Equal(1, preview.Steps.Single(s => s.StepIndex == 1).Reject?.StepIndex);
        Assert.Equal(before, AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)));
        Assert.Equal(beforeX, AuthorityFixtures.Json(baseX.CaptureResourceDetails()));
        Assert.Equal(beforeY, AuthorityFixtures.Json(baseY.CaptureResourceDetails()));
        Assert.Equal(AuthoritySessionStatus.Active, session.Status);

        var actual = Submit(session, swap, order);

        Assert.False(actual.Accepted);
        Assert.Equal(AuthorityRejectCode.KernelRejected, actual.Reject);
        Assert.NotNull(actual.ActionReject);
        Assert.Equal(preview.Reject?.Code, actual.ActionReject?.Code);
        Assert.Equal(1, actual.ActionReject?.StepIndex);
        Assert.Equal(before, AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)));
    }

    [Fact]
    public void Completed_transfer_refreshes_order_readout_stamps_on_both_domains()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 2);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin));
        using var _ = session;
        AuthorityFixtures.InstallOrder(session, 1, "transfer-readout-x");
        AuthorityFixtures.InstallOrder(session, 2, "transfer-readout-y");
        AuthorityFixtures.Begin(session, "transfer-readout-begin");
        ReachFirstPending(session);

        var tokensBefore = session.GetView(ViewerScope.Player0).OwnUnits!.ToDictionary(
            u => u.UnitId, u => Assert.Single(u.Domain.Readouts).Token);

        var ack = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });

        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
        var tokensAfter = session.GetView(ViewerScope.Player0).OwnUnits!.ToDictionary(
            u => u.UnitId, u => Assert.Single(u.Domain.Readouts).Token);
        Assert.NotEqual(tokensBefore[1], tokensAfter[1]);
        Assert.NotEqual(tokensBefore[2], tokensAfter[2]);
    }

    [Fact]
    public void Order_candidates_after_swap_use_the_refreshed_receiver_readout()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 1);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin),
            xCell: 3,
            yCell: 2,
            enemyCell: 4,
            yBaseTick: 4);
        using var _ = session;
        var order = AuthorityFixtures.InstallOrder(session, 2, "transfer-receiver-order");
        AuthorityFixtures.Begin(session, "transfer-receiver-begin");
        ReachFirstPending(session);

        var swap = Submit(session, new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });
        Assert.True(swap.Accepted, $"{swap.Reject}/{swap.ActionReject?.Code}");

        for (var tick = 0; tick < 20
            && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId != 2; tick++)
        {
            AuthorityFixtures.Advance(session);
        }

        Assert.Equal(2, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
        var receiverReadout = Assert.Single(
            session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 2).Domain.Readouts);
        Assert.True(receiverReadout.Feasible);
        Assert.Equal(order.Id.Value, receiverReadout.ModuleId);

        var candidate = Assert.Single(
            session.GetActionCandidates(PlayerSide.Player0),
            c => c.ActionId == "combat.order");
        Assert.Equal(order.Id.Value, candidate.OptionId);
        Assert.Equal(receiverReadout.Token, candidate.OptionVersion);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var appended = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft!.DraftId,
            new ActionPlanStep
            {
                ActionId = "combat.order",
                TargetUnitId = 3,
                OptionId = candidate.OptionId,
                OptionVersion = candidate.OptionVersion,
            });
        Assert.True(appended.Accepted, $"{appended.Reject}/{appended.ActionReject?.Code}");
        var confirmed = session.ConfirmActionDraft(PlayerSide.Player0, opened.Draft!.DraftId);
        Assert.True(confirmed.Accepted, $"{confirmed.Reject}/{confirmed.ActionReject?.Code}");
    }

    [Fact]
    public void Rolling_back_a_swap_draft_restores_the_pre_transfer_readout()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 2);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin));
        using var _ = session;
        AuthorityFixtures.InstallOrder(session, 1, "transfer-rollback-order");
        AuthorityFixtures.Begin(session, "transfer-rollback-begin");
        ReachFirstPending(session);

        var baseToken = Assert.Single(
            session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts).Token;
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var draftId = opened.Draft!.DraftId;
        var appended = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });
        Assert.True(appended.Accepted, $"{appended.Reject}/{appended.ActionReject?.Code}");
        Assert.NotEqual(
            baseToken,
            Assert.Single(appended.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts).Token);

        var rolled = session.RollbackActionDraft(PlayerSide.Player0, draftId, 0);
        Assert.True(rolled.Accepted, $"{rolled.Reject}/{rolled.ActionReject?.Code}");
        Assert.Equal(
            baseToken,
            Assert.Single(rolled.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts).Token);
        Assert.Empty(Assert.Single(factory.Backends[2].CaptureResourceDetails().Zones, z => z.Zone == 0).Jars);

        Assert.True(session.CancelActionDraft(PlayerSide.Player0, draftId).Accepted);
        Assert.Equal(
            baseToken,
            Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts).Token);
    }
    [Fact]
    public void Draft_swap_candidates_use_private_post_transfer_domains_and_cancel_without_committing()
    {
        var (session, factory) = CreateSwap(
            seedX: backend =>
            {
                InstallSeedWorkbench(backend, Wood, LiquidKind.Yin);
                SeedLiquid(backend, LiquidKind.Yin, 2);
                SeedJar(backend, Wood, LiquidKind.Empty);
                SeedJar(backend, Wood, LiquidKind.Empty);
            },
            seedY: backend => InstallSeedWorkbench(backend, Wood, LiquidKind.Yin));
        using var _ = session;
        var order = AuthorityFixtures.InstallOrder(session, 1, "transfer-draft-candidate-order");
        AuthorityFixtures.Begin(session, "transfer-draft-candidate-begin");
        ReachFirstPending(session);

        var beforeView = AuthorityFixtures.Json(session.GetView(ViewerScope.Player0));
        var beforeSpectator = AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator));
        var confirmedBackendX = factory.Backends[1];
        var confirmedBackendY = factory.Backends[2];
        var beforeX = AuthorityFixtures.Json(confirmedBackendX.CaptureResourceDetails());
        var beforeY = AuthorityFixtures.Json(confirmedBackendY.CaptureResourceDetails());
        var beforeReadout = Assert.Single(
            session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts);
        Assert.True(beforeReadout.Feasible);
        var beforeToken = beforeReadout.Token;

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var draftId = opened.Draft!.DraftId;
        var appended = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 2 });
        Assert.True(appended.Accepted, $"{appended.Reject}/{appended.ActionReject?.Code}");
        Assert.Equal(beforeX, AuthorityFixtures.Json(confirmedBackendX.CaptureResourceDetails()));
        Assert.Equal(beforeY, AuthorityFixtures.Json(confirmedBackendY.CaptureResourceDetails()));
        Assert.Equal(beforeView, AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)));
        Assert.Equal(beforeSpectator, AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator)));

        var draftReadout = Assert.Single(
            appended.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts);
        Assert.False(draftReadout.Feasible);
        Assert.Equal(order.Id.Value, draftReadout.ModuleId);
        Assert.NotEqual(beforeToken, draftReadout.Token);

        // The swap transfers the actor's resources to the receiver. Candidate generation
        // must observe that private post-transfer state, not the still-feasible confirmed root.
        Assert.DoesNotContain(
            session.GetActionCandidates(PlayerSide.Player0),
            candidate => candidate.ActionId == "combat.order");
        Assert.Equal(beforeX, AuthorityFixtures.Json(confirmedBackendX.CaptureResourceDetails()));
        Assert.Equal(beforeY, AuthorityFixtures.Json(confirmedBackendY.CaptureResourceDetails()));
        Assert.Equal(beforeView, AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)));
        Assert.Equal(beforeSpectator, AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator)));

        var rolledBack = session.RollbackActionDraft(PlayerSide.Player0, draftId, 0);
        Assert.True(rolledBack.Accepted, $"{rolledBack.Reject}/{rolledBack.ActionReject?.Code}");
        var restoredReadout = Assert.Single(
            rolledBack.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts);
        Assert.Equal(beforeToken, restoredReadout.Token);
        Assert.True(restoredReadout.Feasible);
        Assert.True(session.CancelActionDraft(PlayerSide.Player0, draftId).Accepted);

        Assert.Equal(beforeView, AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)));
        Assert.Equal(beforeSpectator, AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator)));
        Assert.Equal(beforeX, AuthorityFixtures.Json(confirmedBackendX.CaptureResourceDetails()));
        Assert.Equal(beforeY, AuthorityFixtures.Json(confirmedBackendY.CaptureResourceDetails()));
    }

}

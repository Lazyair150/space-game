using System.Text.Json;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Scale.Tests;

/// <summary>
/// F4 prerequisite characterization only. Six real character domains, three per side, exercise
/// the existing single-pending/single-owner draft rules without deciding Q14/Q18/Q19/Q20.
/// No production type is added or changed by these probes.
/// </summary>
public sealed class MultiUnitDraftProbeTests(ITestOutputHelper output)
{
    private static readonly int[] AllUnitIds = [1, 2, 3, 4, 5, 6];

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private static ViewerScope ViewerOf(PlayerSide side)
        => side == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private static PlayerSide SideOf(int unitId)
        => unitId <= 3 ? PlayerSide.Player0 : PlayerSide.Player1;

    private static AuthorityUnitSetup VariedUnit(int id, PlayerSide side, int cell, int baseTick, int initialLiquid)
    {
        const int maxHp = 20;
        const int capacity = 8;
        return ScaleFixtures.Unit(id, side, cell, baseTick: baseTick, maxHp: maxHp, capacity: capacity)
            with
            {
                Domain = ScaleFixtures.Domain(
                    id,
                    baseTick: baseTick,
                    maxHp: maxHp,
                    capacity: capacity,
                    initialLiquidCount: initialLiquid),
            };
    }

    private static void InstallStory(AuthoritySession session, int unitId, int producerCount)
    {
        for (var i = 0; i < producerCount; i++)
        {
            var producer = session.CreateProducer(
                unitId,
                new ProducerModuleDefinition(
                    $"f4-producer-{unitId}-{i}",
                    IntervalTicks: i == 0 ? 1 : 2,
                    ProducerOutputKind.Jar,
                    AmountPerCycle: 1,
                    BufferCapacity: 2,
                    ScaleFixtures.Wood,
                    LiquidKind.Yin));
            var installedProducer = session.InstallModule(unitId, producer.Id.Value);
            Assert.True(installedProducer.Accepted, installedProducer.RejectCode ?? "producer install rejected");
        }

        var workbench = session.CreateWorkbench(
            unitId,
            ScaleFixtures.WorkbenchDef($"f4-workbench-{unitId}"));
        var installedWorkbench = session.InstallModule(unitId, workbench.Id.Value);
        Assert.True(installedWorkbench.Accepted, installedWorkbench.RejectCode ?? "workbench install rejected");

        var order = session.CreateOrder(unitId, ScaleFixtures.OrderDef($"f4-order-{unitId}", ScaleFixtures.SkillInstanceIdFor(unitId)));
        var installedOrder = session.InstallModule(unitId, order.Id.Value);
        Assert.True(installedOrder.Accepted, installedOrder.RejectCode ?? "order install rejected");
    }

    /// <summary>
    /// Six independent domains with different timings, starting liquid and module counts.
    /// Ids 2 and 5 (both non-first units of their side) get an extra producer and start with
    /// enough liquid to reach a feasible real v3 order without changing content rules.
    /// </summary>
    private static AuthoritySession CreateVariedSixUnitSession(ulong seed)
    {
        var units = new List<AuthorityUnitSetup>
        {
            VariedUnit(1, PlayerSide.Player0, cell: 1, baseTick: 2, initialLiquid: 0),
            VariedUnit(2, PlayerSide.Player0, cell: 2, baseTick: 5, initialLiquid: 3),
            VariedUnit(3, PlayerSide.Player0, cell: 3, baseTick: 7, initialLiquid: 1),
            VariedUnit(4, PlayerSide.Player1, cell: 4, baseTick: 3, initialLiquid: 2),
            VariedUnit(5, PlayerSide.Player1, cell: 5, baseTick: 6, initialLiquid: 4),
            VariedUnit(6, PlayerSide.Player1, cell: 6, baseTick: 9, initialLiquid: 1),
        };

        var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = seed,
            Units = units,
            Skills = new Dictionary<string, SkillDefinition> { [ScaleFixtures.OrderSkillId] = ScaleFixtures.OrderSkill },
            SkillInventory = new SkillLibrary(units.Select(unit =>
                ScaleFixtures.OrderSkillInstance(unit.UnitId, $"f4-order-{unit.UnitId}"))),
            BackendFactory = V3DomainBackendFactory.Default,
        });
        session.BindController(PlayerSide.Player0, new LocalHumanController("f4-probe-p0"));
        session.BindController(PlayerSide.Player1, new LocalHumanController("f4-probe-p1"));
        foreach (var unit in units)
        {
            InstallStory(session, unit.UnitId, producerCount: unit.UnitId is 2 or 5 ? 2 : 1);
        }

        return session;
    }

    private static void AssertAccepted(ActionDraftResult result)
        => Assert.True(result.Accepted, result.ActionReject?.Code.ToString() ?? result.Reject?.ToString() ?? "rejected");

    private static void AssertAccepted(IntentAck ack)
        => Assert.True(ack.Accepted, ack.ActionReject?.Code.ToString() ?? ack.Reject?.ToString() ?? "rejected");

    private static void Begin(AuthoritySession session, string intentId)
    {
        var begun = session.SubmitIntent(
            PlayerSide.Player0,
            ScaleFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, intentId));
        AssertAccepted(begun);
    }

    private static ReadoutProjection? FeasibleReadout(AuthoritySession session, int unitId)
    {
        if (session.Status != AuthoritySessionStatus.Active)
        {
            return null;
        }

        var owner = session.GetView(ViewerOf(SideOf(unitId)));
        var unit = owner.OwnUnits!.Single(u => u.UnitId == unitId);
        return unit.Domain!.Readouts.FirstOrDefault(r => r.Feasible);
    }

    /// <summary>
    /// Drives only existing public operations (empty pass / AdvanceTick) until the requested
    /// unit itself is the pending owner with a feasible real order readout.
    /// </summary>
    private static ReadoutProjection ReachFeasibleOrder(
        AuthoritySession session,
        int unitId,
        ref int intentCounter,
        int maxTicks = 160)
    {
        for (var waited = 0; waited <= maxTicks; waited++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == unitId && FeasibleReadout(session, unitId) is { } readout)
            {
                return readout;
            }

            if (session.Status != AuthoritySessionStatus.Active)
            {
                Assert.Fail($"Session became {session.Status} before unit {unitId} had a feasible pending order.");
            }

            var advanced = ScaleFixtures.DriveTicks(session, 1, ref intentCounter);
            if (advanced != 1)
            {
                break;
            }
        }

        Assert.Fail($"Unit {unitId} never reached a pending turn with a feasible v3 order within {maxTicks} ticks.");
        return null!;
    }

    private static ActionPlanStep OrderStep(ReadoutProjection readout, int unitId)
        => new()
        {
            ActionId = "combat.use_skill",
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
            SkillInstanceId = ScaleFixtures.SkillInstanceIdFor(unitId),
            SkillOrderInstanceId = $"f4-order-{unitId}",
        };

    // All three team views contain every unit domain, all projected events for that viewer,
    // the public digest/replay and all telemetry scopes. This is the equality surface used
    // by rollback/cancel/confirm probes; it deliberately makes no claim about v3 internals.
    private static string Snapshot(AuthoritySession session)
        => Json(new
        {
            revision = session.Revision,
            status = session.Status,
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            p0Events = session.GetEventsAfter(ViewerScope.Player0, 0),
            p1Events = session.GetEventsAfter(ViewerScope.Player1, 0),
            spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0),
            spectatorReplay = session.ExportProjectedReplay(ViewerScope.Spectator),
            digest = session.ExportReplayDigest(),
            p0Telemetry = TelemetryCollector.Collect(session, ViewerScope.Player0),
            p1Telemetry = TelemetryCollector.Collect(session, ViewerScope.Player1),
            spectatorTelemetry = TelemetryCollector.Collect(session, ViewerScope.Spectator),
        });

    private static void AssertOnlyActorDomainChanged(PlayerView root, PlayerView branch, int actorId)
    {
        var before = root.OwnUnits!.ToDictionary(u => u.UnitId);
        var after = branch.OwnUnits!.ToDictionary(u => u.UnitId);
        Assert.Equal(before.Keys.OrderBy(id => id), after.Keys.OrderBy(id => id));

        foreach (var (unitId, rootUnit) in before)
        {
            if (unitId == actorId)
            {
                Assert.NotEqual(Json(rootUnit.Domain), Json(after[unitId].Domain));
                continue;
            }

            Assert.Equal(Json(rootUnit), Json(after[unitId]));
        }
    }

    [Fact]
    public void All_six_units_can_own_a_private_draft_at_their_real_pending_turns()
    {
        using var session = CreateVariedSixUnitSession(seed: 2468);
        Begin(session, "f4-open-begin");
        var seen = new SortedSet<int>();
        var counter = 0;

        for (var guard = 0; guard < 80 && seen.Count < AllUnitIds.Length; guard++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending && !seen.Contains(pending))
            {
                var side = SideOf(pending);
                var otherSeat = side == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
                var before = Snapshot(session);
                var opened = session.OpenActionDraft(side);
                AssertAccepted(opened);
                var draft = opened.Draft!;
                Assert.Equal(side, draft.Owner);
                Assert.Equal(session.Revision, draft.BaseRevision);
                Assert.Equal(0, draft.Depth);
                Assert.Empty(draft.Steps);
                Assert.Equal(pending, draft.View.Battle.PendingUnitId);
                Assert.Equal(ViewerOf(side), draft.View.Viewer);
                Assert.Equal(3, draft.View.OwnUnits!.Count);
                Assert.Null(session.GetActionDraftView(otherSeat, draft.DraftId));

                var cancelled = session.CancelActionDraft(side, draft.DraftId);
                Assert.True(cancelled.Accepted, cancelled.Reject?.ToString() ?? "cancel rejected");
                Assert.Null(cancelled.Draft);
                Assert.Null(session.GetActionDraftView(side, draft.DraftId));
                Assert.Equal(before, Snapshot(session));
                seen.Add(pending);
                output.WriteLine($"opened+cancelled private draft for unit {pending} on {side} at revision {session.Revision}");
            }

            if (seen.Count == AllUnitIds.Length)
            {
                break;
            }

            Assert.True(session.Status == AuthoritySessionStatus.Active, $"session ended as {session.Status}");
            var advanced = ScaleFixtures.DriveTicks(session, 1, ref counter);
            Assert.Equal(1, advanced);
        }

        Assert.Equal(AllUnitIds, seen.ToArray());
        output.WriteLine($"all six units reached a real pending turn; ticks={session.GetView(ViewerScope.Spectator).Battle.WorldTick}");
    }

    [Fact]
    public void V3_order_preview_changes_only_actor_domain_and_leaves_root_untouched()
    {
        using var session = CreateVariedSixUnitSession(seed: 4242);
        Begin(session, "f4-preview-begin");
        var counter = 0;
        var readout = ReachFeasibleOrder(session, unitId: 2, ref counter);
        const PlayerSide side = PlayerSide.Player0;
        var before = Snapshot(session);
        var rootView = session.GetView(ViewerOf(side));
        var rootActor = rootView.OwnUnits!.Single(u => u.UnitId == 2);

        var opened = session.OpenActionDraft(side);
        AssertAccepted(opened);
        var draftId = opened.Draft!.DraftId;
        Assert.Equal(Json(rootView), Json(opened.Draft.View));
        Assert.Equal(before, Snapshot(session));

        var appended = session.TryAppendActionDraftStep(side, draftId, OrderStep(readout, unitId: 2));
        AssertAccepted(appended);
        var branch = appended.Draft!;
        Assert.Equal(1, branch.Depth);
        var step = Assert.Single(branch.Steps);
        Assert.Equal("combat.use_skill", step.ActionId);
        Assert.Equal(readout.ModuleId, step.OptionId);
        Assert.Equal(readout.Token, step.OptionVersion);

        // Public views, events, replay, digest and telemetry cannot see the tentative order.
        Assert.Equal(before, Snapshot(session));
        Assert.Null(session.GetActionDraftView(PlayerSide.Player1, draftId));
        AssertOnlyActorDomainChanged(rootView, branch.View, actorId: 2);

        var branchActor = branch.View.OwnUnits!.Single(u => u.UnitId == 2);
        Assert.True(branchActor.Domain!.BackendVersion > rootActor.Domain!.BackendVersion);
        Assert.Equal(rootActor.Domain!.JarCount - 1, branchActor.Domain!.JarCount);
        output.WriteLine(
            $"unit 2 preview: backend {rootActor.Domain!.BackendVersion}->{branchActor.Domain!.BackendVersion}, jars {rootActor.Domain!.JarCount}->{branchActor.Domain!.JarCount}; other five domains unchanged");

        var cancelled = session.CancelActionDraft(side, draftId);
        Assert.True(cancelled.Accepted, cancelled.Reject?.ToString() ?? "cancel rejected");
        Assert.Equal(before, Snapshot(session));
    }

    [Fact]
    public void Nonfirst_player0_v3_branch_rollback_and_cancel_rejoin_the_control_root()
    {
        using var run = CreateVariedSixUnitSession(seed: 7771);
        using var control = CreateVariedSixUnitSession(seed: 7771);
        Begin(run, "f4-rollback-begin");
        Begin(control, "f4-rollback-begin");
        var runCounter = 0;
        var controlCounter = 0;
        var readout = ReachFeasibleOrder(run, unitId: 2, ref runCounter);
        var controlReadout = ReachFeasibleOrder(control, unitId: 2, ref controlCounter);
        Assert.Equal(readout.ModuleId, controlReadout.ModuleId);
        Assert.Equal(readout.Token, controlReadout.Token);
        var root = Snapshot(run);
        Assert.Equal(Snapshot(control), root);

        const PlayerSide side = PlayerSide.Player0;
        var opened = run.OpenActionDraft(side);
        AssertAccepted(opened);
        var draftId = opened.Draft!.DraftId;
        Assert.Equal(Json(control.GetView(ViewerOf(side))), Json(opened.Draft.View));

        var appended = run.TryAppendActionDraftStep(side, draftId, OrderStep(readout, unitId: 2));
        AssertAccepted(appended);
        var frame = run.GetActionDraftView(side, draftId);
        Assert.NotNull(frame);
        Assert.Equal(1, frame!.Depth);
        Assert.Equal(root, Snapshot(run));

        // The v3 order has consumed the real action lock. A following step is rejected by
        // the existing rules and must leave the last accepted draft frame byte-for-byte equal.
        var rejected = run.TryAppendActionDraftStep(
            side,
            draftId,
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 });
        Assert.False(rejected.Accepted);
        Assert.NotNull(rejected.ActionReject);
        Assert.NotNull(rejected.Draft);
        Assert.Equal(Json(frame), Json(rejected.Draft));
        Assert.Equal(root, Snapshot(run));

        var rolledBack = run.RollbackActionDraft(side, draftId, 0);
        AssertAccepted(rolledBack);
        Assert.Equal(0, rolledBack.Draft!.Depth);
        Assert.Empty(rolledBack.Draft.Steps);
        Assert.Equal(Json(control.GetView(ViewerOf(side))), Json(rolledBack.Draft.View));
        Assert.Equal(root, Snapshot(run));
        Assert.Equal(Snapshot(control), Snapshot(run));

        var cancelled = run.CancelActionDraft(side, draftId);
        Assert.True(cancelled.Accepted, cancelled.Reject?.ToString() ?? "cancel rejected");
        Assert.Null(cancelled.Draft);
        Assert.Null(run.GetActionDraftView(side, draftId));
        Assert.Equal(Snapshot(control), Snapshot(run));
        Assert.Equal(0, TelemetryCollector.Collect(run, ViewerScope.Spectator).OrderActions);
        output.WriteLine(
            $"unit 2 rollback+cancel equals control: pendingUnit={run.GetView(ViewerScope.Spectator).Battle.PendingUnitId} revision={run.Revision} ticks={run.GetView(ViewerScope.Spectator).Battle.WorldTick}");
    }

    [Fact]
    public void Nonfirst_player1_rejected_append_keeps_frame_and_confirm_equals_direct_order()
    {
        using var run = CreateVariedSixUnitSession(seed: 99173);
        using var control = CreateVariedSixUnitSession(seed: 99173);
        Begin(run, "f4-confirm-begin");
        Begin(control, "f4-confirm-begin");
        var runCounter = 0;
        var controlCounter = 0;
        var readout = ReachFeasibleOrder(run, unitId: 5, ref runCounter);
        var controlReadout = ReachFeasibleOrder(control, unitId: 5, ref controlCounter);
        Assert.Equal(readout.ModuleId, controlReadout.ModuleId);
        Assert.Equal(readout.Token, controlReadout.Token);
        var root = Snapshot(run);
        Assert.Equal(Snapshot(control), root);

        const PlayerSide side = PlayerSide.Player1;
        var opened = run.OpenActionDraft(side);
        AssertAccepted(opened);
        var draftId = opened.Draft!.DraftId;
        Assert.Equal(Json(control.GetView(ViewerOf(side))), Json(opened.Draft.View));

        var step = OrderStep(readout, unitId: 5);
        var appended = run.TryAppendActionDraftStep(side, draftId, step);
        AssertAccepted(appended);
        var frame = run.GetActionDraftView(side, draftId);
        Assert.NotNull(frame);
        Assert.Equal(root, Snapshot(run));

        var rejected = run.TryAppendActionDraftStep(
            side,
            draftId,
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 });
        Assert.False(rejected.Accepted);
        Assert.NotNull(rejected.ActionReject);
        Assert.NotNull(rejected.Draft);
        Assert.Equal(Json(frame), Json(rejected.Draft));
        Assert.Equal(root, Snapshot(run));

        const string confirmId = "f4-confirm-p1-v3-order";
        var confirmed = run.ConfirmActionDraft(side, draftId, confirmId);
        AssertAccepted(confirmed);
        var direct = control.SubmitIntent(
            side,
            ScaleFixtures.Intent(
                control,
                side,
                IntentKind.SubmitPlan,
                confirmId,
                new ActionPlan { Steps = [step] }));
        AssertAccepted(direct);

        Assert.Null(run.GetActionDraftView(side, draftId));
        Assert.Equal(Snapshot(control), Snapshot(run));
        Assert.Equal(1, TelemetryCollector.Collect(run, ViewerScope.Spectator).OrderActions);
        output.WriteLine(
            $"unit 5 P1 order confirmed after rejected append: draft == direct, revision={run.Revision}, orderActions=1");
    }

    [Fact]
    public void Team_scoped_projections_show_three_own_units_and_hide_opponent_domains()
    {
        using var session = CreateVariedSixUnitSession(seed: 13579);
        Begin(session, "f4-projection-begin");
        var counter = 0;
        Assert.Equal(1, ScaleFixtures.DriveTicks(session, 1, ref counter));

        var p0 = session.GetView(ViewerScope.Player0);
        var p1 = session.GetView(ViewerScope.Player1);
        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.Equal([1, 2, 3], p0.OwnUnits!.Select(u => u.UnitId).ToArray());
        Assert.Equal([4, 5, 6], p1.OwnUnits!.Select(u => u.UnitId).ToArray());
        Assert.Null(spectator.OwnUnits);
        Assert.All(p0.OwnUnits!, u => Assert.Equal(u.UnitId, u.Domain!.DomainId));
        Assert.All(p1.OwnUnits!, u => Assert.Equal(u.UnitId, u.Domain!.DomainId));
        Assert.True(p0.OwnUnits!.Select(u => Json(u.Domain)).Distinct().Count() >= 2);
        Assert.True(p1.OwnUnits!.Select(u => Json(u.Domain)).Distinct().Count() >= 2);

        var p0Json = Json(p0);
        var p1Json = Json(p1);
        var spectatorJson = Json(spectator);
        foreach (var opponentDefinition in new[]
                 {
                     "f4-producer-4-0", "f4-workbench-4", "f4-order-4",
                     "f4-producer-5-0", "f4-producer-5-1", "f4-workbench-5", "f4-order-5",
                     "f4-producer-6-0", "f4-workbench-6", "f4-order-6",
                 })
        {
            Assert.DoesNotContain(opponentDefinition, p0Json);
            Assert.DoesNotContain(opponentDefinition, spectatorJson);
        }

        foreach (var opponentDefinition in new[]
                 {
                     "f4-producer-1-0", "f4-workbench-1", "f4-order-1",
                     "f4-producer-2-0", "f4-producer-2-1", "f4-workbench-2", "f4-order-2",
                     "f4-producer-3-0", "f4-workbench-3", "f4-order-3",
                 })
        {
            Assert.DoesNotContain(opponentDefinition, p1Json);
            Assert.DoesNotContain(opponentDefinition, spectatorJson);
        }

        output.WriteLine(
            $"team views: p0={p0.OwnUnits!.Count} units, p1={p1.OwnUnits!.Count} units, spectatorOwnUnits=null; no opponent module definitions leaked");
    }
}

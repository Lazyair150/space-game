using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// F2 falsification probes for the F1 root-rebuild mechanism. A control session executes the
/// same public steps directly, so equality is checked across all three views, every audience's
/// events, revision, status and the replay digest - not against a hand-written expected value.
/// </summary>
public sealed class ReversibilityProbeTests(ITestOutputHelper output)
{
    private static AuthoritySession CreateOrderSession(ulong seed = 47)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        AuthorityFixtures.InstallProducer(session, 1, "draft-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "draft-workbench");
        AuthorityFixtures.InstallOrder(session, 1, "draft-order");
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    private static ReadoutProjection ReachFeasibleOrder(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "drive-start");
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
                    AuthorityFixtures.PlanIntent(session, seat, [], id: $"drive-plan-{step}"));
                Assert.True(ack.Accepted, $"{seat} pass: {ack.Reject}/{ack.ActionReject?.Code}");
            }
            else
            {
                var ack = session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: $"drive-tick-{step}"));
                Assert.True(ack.Accepted, $"advance: {ack.Reject}");
            }
        }

        Assert.Fail("Player0 never reached a pending turn with a feasible v3 order readout.");
        return null!;
    }

    private static ActionPlanStep OrderStep(ReadoutProjection readout)
        => new()
        {
            ActionId = "combat.order",
            TargetUnitId = 2,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };

    private static readonly ActionPlanStep Attack = new() { ActionId = "combat.attack", TargetUnitId = 2 };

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

    private static string PublicState(AuthoritySession session)
        => AuthorityFixtures.Json(new
        {
            revision = session.Revision,
            status = session.Status,
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            digest = session.ExportReplayDigest(),
        });

    private static void AssertAccepted(ActionDraftResult result)
        => Assert.True(result.Accepted, result.ActionReject?.Code.ToString() ?? result.Reject?.ToString() ?? "rejected");

    private static void AssertAccepted(IntentAck ack)
        => Assert.True(ack.Accepted, ack.Reject?.ToString() ?? ack.ActionReject?.Code.ToString());

    [Fact]
    public void Confirmed_v3_draft_equals_a_direct_order_across_full_public_surface()
    {
        using var draftRun = CreateOrderSession();
        using var control = CreateOrderSession();
        var readout = ReachFeasibleOrder(draftRun);
        var controlReadout = ReachFeasibleOrder(control);
        Assert.Equal(readout.ModuleId, controlReadout.ModuleId);
        Assert.Equal(readout.Token, controlReadout.Token);
        Assert.Equal(PublicSnapshot(control), PublicSnapshot(draftRun));

        var step = OrderStep(readout);
        var opened = draftRun.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(opened.Draft);
        AssertAccepted(draftRun.TryAppendActionDraftStep(PlayerSide.Player0, opened.Draft!.DraftId, step));
        AssertAccepted(draftRun.ConfirmActionDraft(PlayerSide.Player0, opened.Draft!.DraftId, "confirmed-direct-equivalence"));

        var direct = control.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(control, PlayerSide.Player0, [step], id: "direct-reference-order"));
        AssertAccepted(direct);

        Assert.Equal(PublicSnapshot(control), PublicSnapshot(draftRun));
        Assert.Equal(AuthorityFixtures.Json(TelemetryCollector.Collect(control)), AuthorityFixtures.Json(TelemetryCollector.Collect(draftRun)));
        output.WriteLine("Confirmed draft == direct order: revision, 3 views, 3 event streams, replay digest, telemetry identical.");
    }

    [Fact]
    public void Rollback_after_v3_order_has_no_residue_and_rechoose_equals_direct_attack()
    {
        using var draftRun = CreateOrderSession();
        using var control = CreateOrderSession();
        var readout = ReachFeasibleOrder(draftRun);
        ReachFeasibleOrder(control);
        var before = PublicSnapshot(draftRun);
        var ownerBefore = draftRun.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);

        var opened = draftRun.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(opened.Draft);
        var draftId = opened.Draft!.DraftId;
        AssertAccepted(draftRun.TryAppendActionDraftStep(PlayerSide.Player0, draftId, OrderStep(readout)));
        var abandoned = draftRun.GetActionDraftView(PlayerSide.Player0, draftId)!;
        var abandonedOwner = abandoned.View.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(ownerBefore.Domain.JarCount - 1, abandonedOwner.Domain.JarCount);
        Assert.True(abandonedOwner.Domain.BackendVersion > ownerBefore.Domain.BackendVersion);
        Assert.Equal(before, PublicSnapshot(draftRun));

        AssertAccepted(draftRun.RollbackActionDraft(PlayerSide.Player0, draftId, 0));
        var rootDraft = draftRun.GetActionDraftView(PlayerSide.Player0, draftId)!;
        Assert.Equal(0, rootDraft.Depth);
        Assert.Empty(rootDraft.Steps);
        Assert.Equal(AuthorityFixtures.Json(control.GetView(ViewerScope.Player0)), AuthorityFixtures.Json(rootDraft.View));
        Assert.Equal(before, PublicSnapshot(draftRun));

        AssertAccepted(draftRun.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack));
        var rechoose = draftRun.GetActionDraftView(PlayerSide.Player0, draftId)!;
        Assert.Equal("combat.attack", Assert.Single(rechoose.Steps).ActionId);
        Assert.Equal(
            AuthorityFixtures.Json(ownerBefore.Domain),
            AuthorityFixtures.Json(rechoose.View.OwnUnits!.Single(u => u.UnitId == 1).Domain));
        Assert.Equal(before, PublicSnapshot(draftRun));

        AssertAccepted(draftRun.ConfirmActionDraft(PlayerSide.Player0, draftId, "confirmed-rechoose-attack"));
        AssertAccepted(control.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(control, PlayerSide.Player0, [Attack], id: "direct-reference-attack")));

        Assert.Equal(PublicSnapshot(control), PublicSnapshot(draftRun));
        Assert.Equal(0, TelemetryCollector.Collect(draftRun).OrderActions);
        Assert.Equal(AuthorityFixtures.Json(TelemetryCollector.Collect(control)), AuthorityFixtures.Json(TelemetryCollector.Collect(draftRun)));
        output.WriteLine("Abandoned v3 branch left no residue: rechoose attack == direct attack across full public surface.");
    }

    [Fact]
    public void Rejected_step_after_v3_order_keeps_last_frame_and_confirm_equals_direct_order()
    {
        using var draftRun = CreateOrderSession();
        using var control = CreateOrderSession();
        var readout = ReachFeasibleOrder(draftRun);
        ReachFeasibleOrder(control);
        var step = OrderStep(readout);

        var before = PublicSnapshot(draftRun);
        var opened = draftRun.OpenActionDraft(PlayerSide.Player0);
        var draftId = opened.Draft!.DraftId;
        AssertAccepted(draftRun.TryAppendActionDraftStep(PlayerSide.Player0, draftId, step));
        var frame = draftRun.GetActionDraftView(PlayerSide.Player0, draftId)!;
        var frameJson = AuthorityFixtures.Json(frame);
        var publicAfterAppend = PublicSnapshot(draftRun);

        var badDepth = draftRun.RollbackActionDraft(PlayerSide.Player0, draftId, 2);
        Assert.False(badDepth.Accepted);
        Assert.Equal(ActionDraftRejectCode.InvalidDepth, badDepth.Reject);
        Assert.Equal(frameJson, AuthorityFixtures.Json(badDepth.Draft));
        Assert.Equal(publicAfterAppend, PublicSnapshot(draftRun));

        var malformed = draftRun.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = " " });
        Assert.False(malformed.Accepted);
        Assert.Equal(ActionDraftRejectCode.MalformedStep, malformed.Reject);
        Assert.NotNull(malformed.Draft);
        Assert.Equal(frameJson, AuthorityFixtures.Json(malformed.Draft));
        Assert.Equal(publicAfterAppend, PublicSnapshot(draftRun));
        Assert.Equal(before, publicAfterAppend);

        var missing = draftRun.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 });
        output.WriteLine($"Rejected after v3 order: Accepted={missing.Accepted}, Reject={missing.Reject}, ActionReject={missing.ActionReject?.Code}, StepIndex={missing.ActionReject?.StepIndex}");
        Assert.False(missing.Accepted);
        Assert.Null(missing.Reject);
        Assert.NotNull(missing.ActionReject);
        // The v3 order already spent the pending unit's action lock; the second step is
        // rejected by the real rule layer, not by any draft-specific validation shortcut.
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, missing.ActionReject!.Code);
        Assert.Equal(1, missing.ActionReject.StepIndex);
        Assert.Equal(frameJson, AuthorityFixtures.Json(missing.Draft));
        Assert.Equal(publicAfterAppend, PublicSnapshot(draftRun));

        AssertAccepted(draftRun.ConfirmActionDraft(PlayerSide.Player0, draftId, "confirmed-after-reject"));
        AssertAccepted(control.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(control, PlayerSide.Player0, [step], id: "direct-reference-after-reject")));
        Assert.Equal(PublicSnapshot(control), PublicSnapshot(draftRun));
        output.WriteLine("Rejected append after v3 order kept the accepted frame and confirm still equalled direct order.");
    }

    [Fact]
    public void Cancel_after_v3_order_discards_branch_and_reopen_rechoose_equals_direct_attack()
    {
        using var draftRun = CreateOrderSession();
        using var control = CreateOrderSession();
        var readout = ReachFeasibleOrder(draftRun);
        ReachFeasibleOrder(control);
        var before = PublicSnapshot(draftRun);
        var ownerBefore = draftRun.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);

        var opened = draftRun.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(opened.Draft);
        var firstDraftId = opened.Draft!.DraftId;
        AssertAccepted(draftRun.TryAppendActionDraftStep(PlayerSide.Player0, firstDraftId, OrderStep(readout)));
        var cancelled = draftRun.CancelActionDraft(PlayerSide.Player0, firstDraftId);
        Assert.True(cancelled.Accepted, cancelled.Reject?.ToString() ?? cancelled.ActionReject?.Code.ToString());
        Assert.Null(cancelled.Draft);
        Assert.Null(draftRun.GetActionDraftView(PlayerSide.Player0, firstDraftId));
        Assert.Equal(before, PublicSnapshot(draftRun));
        Assert.Equal(
            AuthorityFixtures.Json(ownerBefore.Domain),
            AuthorityFixtures.Json(draftRun.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain));

        var reopened = draftRun.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(reopened.Draft);
        var secondDraftId = reopened.Draft!.DraftId;
        Assert.NotEqual(firstDraftId, secondDraftId);
        AssertAccepted(draftRun.TryAppendActionDraftStep(PlayerSide.Player0, secondDraftId, Attack));
        Assert.Equal(before, PublicSnapshot(draftRun));
        AssertAccepted(draftRun.ConfirmActionDraft(PlayerSide.Player0, secondDraftId, "confirmed-after-cancel"));
        AssertAccepted(control.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(control, PlayerSide.Player0, [Attack], id: "direct-reference-after-cancel")));

        Assert.Equal(PublicSnapshot(control), PublicSnapshot(draftRun));
        Assert.Equal(0, TelemetryCollector.Collect(draftRun).OrderActions);
        output.WriteLine("Cancelled v3 branch left no residue: reopen + attack == direct attack across full public surface.");
    }
}

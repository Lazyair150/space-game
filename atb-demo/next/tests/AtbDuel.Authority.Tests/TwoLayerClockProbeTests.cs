using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Q18 characterization only: records which observed facts change when an open order draft
/// runs the embedded v3 scheduler. It does not install a background tick loop or settle the
/// future rules for coordinating an outer world tick with a v3 scheduler.
/// </summary>
public sealed class TwoLayerClockProbeTests
{
    private static AuthoritySession CreateOrderSession(ulong seed = 47)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        AuthorityFixtures.InstallProducer(session, 1, "clock-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "clock-workbench");
        AuthorityFixtures.InstallOrder(session, 1, "clock-order");
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    /// <summary>Reuses the ordinary public loop until P0 is pending with a real feasible order.</summary>
    private static ReadoutProjection ReachFeasibleOrder(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "clock-start");
        for (var step = 0; step < 80; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                if (pending == 1)
                {
                    var own = Owner(session);
                    var readout = own.Domain.Readouts.FirstOrDefault(r => r.Feasible);
                    if (readout is not null)
                    {
                        return readout;
                    }
                }

                var seat = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                var ack = session.SubmitIntent(
                    seat,
                    AuthorityFixtures.PlanIntent(session, seat, [], id: $"clock-pass-{step}"));
                Assert.True(ack.Accepted, $"{seat} pass: {ack.Reject}/{ack.ActionReject?.Code}");
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        Assert.Fail("Player0 never reached a pending turn with a feasible order readout.");
        return null!;
    }

    private static PlayerView OwnerView(AuthoritySession session)
        => session.GetView(ViewerScope.Player0);

    private static OwnerUnitProjection Owner(AuthoritySession session)
        => OwnerView(session).OwnUnits!.Single(u => u.UnitId == 1);

    private static ActionPlanStep OrderStep(ReadoutProjection readout)
        => new()
        {
            ActionId = "combat.order",
            TargetUnitId = 2,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };

    private static string PublicFingerprint(AuthoritySession session)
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
    public void Draft_order_advances_only_the_private_embedded_scheduler_without_outer_tick_or_production()
    {
        using var session = CreateOrderSession();
        var readout = ReachFeasibleOrder(session);
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draft = opened.Draft!;
        var orderStep = OrderStep(readout);

        var beforeView = OwnerView(session);
        var beforeOwner = beforeView.OwnUnits!.Single(u => u.UnitId == 1);
        var beforeDomain = beforeOwner.Domain;
        var beforePublic = PublicFingerprint(session);
        Assert.True(beforeDomain.JarCount > 0);
        Assert.True(beforeDomain.BackendVersion > 0);

        var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draft.DraftId, orderStep);
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        var branchView = appended.Draft!.View;
        var branchOwner = branchView.OwnUnits!.Single(u => u.UnitId == 1);
        var branchDomain = branchOwner.Domain;

        // The order really moved the embedded v3 world and consumed a jar on the branch.
        Assert.True(branchDomain.BackendVersion > beforeDomain.BackendVersion);
        Assert.Equal(beforeDomain.JarCount - 1, branchDomain.JarCount);
        // The outer clock and the per-world-tick producer did not move: LastWorldTick and
        // battle WorldTick stay fixed and no extra jar appears beyond the order's own cost.
        Assert.Equal(beforeDomain.LastWorldTick, branchDomain.LastWorldTick);
        Assert.Equal(beforeView.Battle.WorldTick, branchView.Battle.WorldTick);
        Assert.Equal(
            beforeView.Battle.Units.Single(u => u.UnitId == 2).Progress,
            branchView.Battle.Units.Single(u => u.UnitId == 2).Progress);
        Assert.Equal(beforePublic, PublicFingerprint(session));

        var rolledBack = session.RollbackActionDraft(PlayerSide.Player0, draft.DraftId, 0);
        Assert.True(rolledBack.Accepted, rolledBack.ActionReject?.Code.ToString() ?? rolledBack.Reject?.ToString());
        var rootDomain = rolledBack.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1).Domain;
        Assert.Equal(beforeDomain.BackendVersion, rootDomain.BackendVersion);
        Assert.Equal(beforeDomain.LastWorldTick, rootDomain.LastWorldTick);
        Assert.Equal(beforeDomain.JarCount, rootDomain.JarCount);
        Assert.Equal(beforeView.Battle.WorldTick, rolledBack.Draft.View.Battle.WorldTick);
        Assert.Equal(beforePublic, PublicFingerprint(session));

        var retried = session.TryAppendActionDraftStep(PlayerSide.Player0, draft.DraftId, orderStep);
        Assert.True(retried.Accepted, retried.ActionReject?.Code.ToString() ?? retried.Reject?.ToString());
        var retryDomain = retried.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1).Domain;
        Assert.Equal(branchDomain.BackendVersion, retryDomain.BackendVersion);
        Assert.Equal(branchDomain.LastWorldTick, retryDomain.LastWorldTick);
        Assert.Equal(branchDomain.JarCount, retryDomain.JarCount);
        Assert.Equal(beforeView.Battle.WorldTick, retried.Draft.View.Battle.WorldTick);
        Assert.Equal(beforePublic, PublicFingerprint(session));
    }

    [Fact]
    public void AdvanceTick_is_rejected_while_a_draft_is_open_and_leaves_it_usable()
    {
        using var session = CreateOrderSession();
        _ = ReachFeasibleOrder(session);
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draft = opened.Draft!;
        var beforeView = OwnerView(session);
        var beforeOwner = beforeView.OwnUnits!.Single(u => u.UnitId == 1);
        var beforePublic = PublicFingerprint(session);

        var duringDraft = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: "clock-advance-open-draft"));
        Assert.False(duringDraft.Accepted);
        Assert.Equal(AuthorityRejectCode.ActionWindowOpen, duringDraft.Reject);
        Assert.NotNull(session.GetActionDraftView(PlayerSide.Player0, draft.DraftId));
        Assert.Equal(beforeOwner.Domain.LastWorldTick, Owner(session).Domain.LastWorldTick);
        Assert.Equal(beforeView.Battle.WorldTick, OwnerView(session).Battle.WorldTick);
        Assert.Equal(beforeOwner.Domain.JarCount, Owner(session).Domain.JarCount);
        Assert.Equal(beforePublic, PublicFingerprint(session));

        var canceled = session.CancelActionDraft(PlayerSide.Player0, draft.DraftId);
        Assert.True(canceled.Accepted, canceled.ActionReject?.Code.ToString() ?? canceled.Reject?.ToString());
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draft.DraftId));

        var passed = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [], id: "clock-pass-after-cancel"));
        Assert.True(passed.Accepted, passed.ActionReject?.Code.ToString() ?? passed.Reject?.ToString());
        var beforeTickView = OwnerView(session);
        var beforeTick = beforeTickView.OwnUnits!.Single(u => u.UnitId == 1);

        var advanced = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: "clock-advance-after-cancel"));
        Assert.True(advanced.Accepted, advanced.Reject?.ToString());
        var afterTickView = OwnerView(session);
        var afterTick = afterTickView.OwnUnits!.Single(u => u.UnitId == 1);

        // Once the action window has actually been consumed, one public AdvanceTick moves
        // both clocks once and triggers exactly the one producer delivery for this tick.
        Assert.Equal(beforeTickView.Battle.WorldTick + 1, afterTickView.Battle.WorldTick);
        Assert.Equal(beforeTick.Domain.LastWorldTick + 1, afterTick.Domain.LastWorldTick);
        Assert.Equal(beforeTick.Domain.JarCount + 1, afterTick.Domain.JarCount);
    }

    [Fact]
    public void Confirm_publishes_the_same_embedded_scheduler_result_without_a_second_tick_or_extra_production()
    {
        using var session = CreateOrderSession();
        var readout = ReachFeasibleOrder(session);
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draft = opened.Draft!;
        var beforeView = OwnerView(session);
        var beforeOwner = beforeView.OwnUnits!.Single(u => u.UnitId == 1);
        var revisionBefore = session.Revision;

        var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draft.DraftId, OrderStep(readout));
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        var branchOwner = appended.Draft!.View.OwnUnits!.Single(u => u.UnitId == 1);

        var confirmed = session.ConfirmActionDraft(
            PlayerSide.Player0,
            draft.DraftId,
            intentId: "clock-confirm-order",
            expectedRevision: revisionBefore);
        Assert.True(confirmed.Accepted, confirmed.Reject?.ToString() ?? confirmed.ActionReject?.Code.ToString());
        Assert.Equal(revisionBefore + 1, session.Revision);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draft.DraftId));

        var afterView = OwnerView(session);
        var afterConfirm = afterView.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(branchOwner.Domain.BackendVersion, afterConfirm.Domain.BackendVersion);
        Assert.Equal(branchOwner.Domain.JarCount, afterConfirm.Domain.JarCount);
        Assert.Equal(beforeOwner.Domain.LastWorldTick, afterConfirm.Domain.LastWorldTick);
        Assert.Equal(beforeView.Battle.WorldTick, afterView.Battle.WorldTick);
        Assert.True(afterConfirm.Domain.BackendVersion > beforeOwner.Domain.BackendVersion);
        Assert.Equal(beforeOwner.Domain.JarCount - 1, afterConfirm.Domain.JarCount);
        Assert.Null(afterView.Battle.PendingUnitId);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.OrderActionResolved && e.UnitId == 1);

        var advanced = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: "clock-advance-after-confirm"));
        Assert.True(advanced.Accepted, advanced.Reject?.ToString());
        var afterTickView = OwnerView(session);
        var afterTick = afterTickView.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(afterView.Battle.WorldTick + 1, afterTickView.Battle.WorldTick);
        Assert.Equal(afterConfirm.Domain.LastWorldTick + 1, afterTick.Domain.LastWorldTick);
        Assert.Equal(afterConfirm.Domain.JarCount + 1, afterTick.Domain.JarCount);
    }
}

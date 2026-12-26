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
                    var readout = own.Domain!.Readouts.FirstOrDefault(r => r.Feasible);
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
            ActionId = "combat.use_skill",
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
        Assert.Equal(beforeOwner.Domain!.LastWorldTick, Owner(session).Domain!.LastWorldTick);
        Assert.Equal(beforeView.Battle.WorldTick, OwnerView(session).Battle.WorldTick);
        Assert.Equal(beforeOwner.Domain!.JarCount, Owner(session).Domain!.JarCount);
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
        Assert.Equal(beforeTick.Domain!.LastWorldTick + 1, afterTick.Domain!.LastWorldTick);
        Assert.Equal(beforeTick.Domain!.JarCount + 1, afterTick.Domain!.JarCount);
    }

}

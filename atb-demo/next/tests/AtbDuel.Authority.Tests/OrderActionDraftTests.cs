using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class OrderActionDraftTests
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

    /// <summary>Drives the normal turn loop until Player0's real v3 readout is feasible.</summary>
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
    public void V3_order_is_previewed_on_the_private_branch_and_only_published_on_confirm()
    {
        using var session = CreateOrderSession();
        var readout = ReachFeasibleOrder(session);
        var confirmedBefore = PublicSnapshot(session);
        var revisionBefore = session.Revision;
        var ownerBefore = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var domainBefore = ownerBefore.Domain;
        Assert.True(domainBefore.JarCount > 0);

        var orderStep = new ActionPlanStep
        {
            ActionId = "combat.order",
            TargetUnitId = 2,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        Assert.NotNull(opened.Draft);
        var draft = opened.Draft!;
        Assert.Equal(revisionBefore, draft.BaseRevision);
        Assert.Equal(AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)), AuthorityFixtures.Json(draft.View));

        var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draft.DraftId, orderStep);
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        Assert.NotNull(appended.Draft);
        var afterAppend = appended.Draft!;
        Assert.Equal(1, afterAppend.Depth);
        Assert.Equal("combat.order", Assert.Single(afterAppend.Steps).ActionId);
        Assert.Equal(readout.ModuleId, Assert.Single(afterAppend.Steps).OptionId);
        Assert.Equal(readout.Token, Assert.Single(afterAppend.Steps).OptionVersion);

        // The real v3 world ran on the branch: a jar was consumed and the backend moved forward.
        var branchOwner = afterAppend.View.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(domainBefore.JarCount - 1, branchOwner.Domain.JarCount);
        Assert.True(branchOwner.Domain.BackendVersion > domainBefore.BackendVersion);
        Assert.Equal(afterAppend.View.Battle.WorldTick, session.GetView(ViewerScope.Spectator).Battle.WorldTick);
        Assert.Equal(revisionBefore, session.Revision);
        Assert.Equal(confirmedBefore, PublicSnapshot(session));

        var rolledBack = session.RollbackActionDraft(PlayerSide.Player0, draft.DraftId, 0);
        Assert.True(rolledBack.Accepted, rolledBack.ActionReject?.Code.ToString() ?? rolledBack.Reject?.ToString());
        Assert.NotNull(rolledBack.Draft);
        Assert.Equal(0, rolledBack.Draft!.Depth);
        Assert.Empty(rolledBack.Draft.Steps);
        Assert.Equal(AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)), AuthorityFixtures.Json(rolledBack.Draft.View));
        Assert.Equal(confirmedBefore, PublicSnapshot(session));

        var retried = session.TryAppendActionDraftStep(PlayerSide.Player0, draft.DraftId, orderStep);
        Assert.True(retried.Accepted, retried.ActionReject?.Code.ToString() ?? retried.Reject?.ToString());
        Assert.Equal(1, retried.Draft!.Depth);
        Assert.Equal(domainBefore.JarCount - 1, retried.Draft.View.OwnUnits!.Single(u => u.UnitId == 1).Domain.JarCount);
        Assert.Equal(confirmedBefore, PublicSnapshot(session));

        var confirmed = session.ConfirmActionDraft(PlayerSide.Player0, draft.DraftId, "confirm-v3-order");
        Assert.True(confirmed.Accepted, confirmed.Reject?.ToString() ?? confirmed.ActionReject?.Code.ToString());
        Assert.Equal(draft.DraftId, opened.Draft.DraftId);
        Assert.Equal(revisionBefore + 1, session.Revision);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draft.DraftId));

        var ownerAfter = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(branchOwner.Domain.JarCount, ownerAfter.Domain.JarCount);
        Assert.Equal(branchOwner.Domain.BackendVersion, ownerAfter.Domain.BackendVersion);
        Assert.True(ownerAfter.Domain.JarCount < domainBefore.JarCount);
        Assert.True(ownerAfter.Domain.BackendVersion > domainBefore.BackendVersion);
        Assert.Equal(1, TelemetryCollector.Collect(session).OrderActions);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.OrderActionResolved && e.UnitId == 1);
        Assert.NotEqual(confirmedBefore, PublicSnapshot(session));
    }
}

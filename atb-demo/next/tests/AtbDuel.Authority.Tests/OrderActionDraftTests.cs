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
                    var readout = own.Domain!.Readouts.FirstOrDefault(r => r.Feasible);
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

}

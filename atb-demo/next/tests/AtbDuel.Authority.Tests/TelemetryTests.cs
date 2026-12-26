using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class TelemetryTests
{
    private const string OrderMarker = "secret-order-telemetry";
    private const string ProducerMarker = "secret-producer-telemetry";
    private const string ReserveMarker = "secret-reserve-telemetry";

    private static AuthoritySession CreateTelemetrySession(ulong seed = 47)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6, reserveWeaponId: ReserveMarker),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        AuthorityFixtures.InstallProducer(session, 1, ProducerMarker);
        AuthorityFixtures.InstallWorkbench(session, 1, "workbench-telemetry");
        AuthorityFixtures.InstallOrder(session, 1, OrderMarker);
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    /// <summary>Drives a deterministic duel (P0 waits for a feasible order readout) until one order resolves.</summary>
    private static void DriveUntilOrderAction(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session);
        for (var step = 0; step < 80; step++)
        {
            if (TelemetryCollector.Collect(session).OrderActions > 0)
            {
                return;
            }

            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.First(u => u.UnitId == pending).Side;
                ActionPlanStep[] steps = [];
                if (seat == PlayerSide.Player0)
                {
                    var own = session.GetView(ViewerScope.Player0).OwnUnits!.First(u => u.UnitId == 1);
                    var readout = own.Domain!.Readouts.FirstOrDefault(r => r.Feasible);
                    if (readout is not null)
                    {
                        steps =
                        [
                            new ActionPlanStep
                            {
                                ActionId = "combat.use_skill",
                                TargetUnitId = 2,
                                OptionId = readout.ModuleId,
                                OptionVersion = readout.Token,
                            },
                        ];
                    }
                }

                var ack = session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, steps));
                Assert.True(ack.Accepted, $"{seat}: {ack.Reject}/{ack.ActionReject?.Code}");
            }
            else
            {
                var ack = session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick));
                Assert.True(ack.Accepted, ack.Reject?.ToString());
            }
        }

        Assert.Fail("No order action was observed within the step budget.");
    }



    [Fact]
    public void Telemetry_never_reveals_another_players_hidden_configuration()
    {
        using var session = CreateTelemetrySession(seed: 59);
        var p0 = TelemetryCollector.Collect(session, ViewerScope.Player0);
        var p1 = TelemetryCollector.Collect(session, ViewerScope.Player1);
        var spectator = TelemetryCollector.Collect(session);

        Assert.True(p0.AssemblyChanges >= 3);
        Assert.Equal(0, p1.AssemblyChanges);
        Assert.Equal(0, spectator.AssemblyChanges);

        var p1Json = AuthorityFixtures.Json(p1);
        var spectatorJson = AuthorityFixtures.Json(spectator);
        foreach (var marker in new[] { OrderMarker, ProducerMarker, ReserveMarker })
        {
            Assert.DoesNotContain(marker, p1Json, StringComparison.Ordinal);
            Assert.DoesNotContain(marker, spectatorJson, StringComparison.Ordinal);
        }

        Assert.Equal(0, session.Revision);
        Assert.Equal(AuthoritySessionStatus.Setup, session.Status);
    }
}

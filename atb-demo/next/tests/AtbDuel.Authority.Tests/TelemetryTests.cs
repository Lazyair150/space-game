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
                    var readout = own.Domain.Readouts.FirstOrDefault(r => r.Feasible);
                    if (readout is not null)
                    {
                        steps =
                        [
                            new ActionPlanStep
                            {
                                ActionId = "combat.order",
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
    public void Telemetry_is_projection_derived_and_never_mutates_state()
    {
        using var session = CreateTelemetrySession();
        DriveUntilOrderAction(session);
        Assert.Equal(AuthoritySessionStatus.Active, session.Status);

        var beforeRevision = session.Revision;
        var beforeDigest = session.ExportReplayDigest();
        var viewers = Enum.GetValues<ViewerScope>();
        var beforeViews = viewers.ToDictionary(v => v, v => AuthorityFixtures.Json(session.GetView(v)));
        var beforeEvents = viewers.ToDictionary(v => v, v => AuthorityFixtures.Json(session.GetEventsAfter(v, 0)));

        var spectator = TelemetryCollector.Collect(session);
        var spectatorAgain = TelemetryCollector.Collect(session);
        var p0 = TelemetryCollector.Collect(session, ViewerScope.Player0);
        var p1 = TelemetryCollector.Collect(session, ViewerScope.Player1);

        // Observing (repeatedly, from any scope) never changes state, revision, views or digest.
        Assert.Equal(AuthorityFixtures.Json(spectator), AuthorityFixtures.Json(spectatorAgain));
        Assert.Equal(beforeRevision, session.Revision);
        Assert.Equal(beforeDigest, session.ExportReplayDigest());
        foreach (var viewer in viewers)
        {
            Assert.Equal(beforeViews[viewer], AuthorityFixtures.Json(session.GetView(viewer)));
            Assert.Equal(beforeEvents[viewer], AuthorityFixtures.Json(session.GetEventsAfter(viewer, 0)));
        }

        var spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Equal(AtbDuelApi.Version, spectator.ApiVersion);
        Assert.Equal(ViewerScope.Spectator, spectator.Viewer);
        Assert.Equal(beforeRevision, spectator.PublicRevision);
        Assert.Equal(spectatorEvents.Count, spectator.EventCount);
        Assert.Equal(spectatorEvents.Count(e => e.Kind == ProjectedEventKind.TickAdvanced), spectator.TickCount);
        Assert.Equal(spectatorEvents.Count(e => e.Kind == ProjectedEventKind.ActionStepExecuted), spectator.ActionStepsExecuted);
        Assert.Equal(spectatorEvents.Count(e => e.Kind == ProjectedEventKind.OrderActionResolved), spectator.OrderActions);
        Assert.Equal(spectator.EventCount, spectator.EventsByKind.Values.Sum());
        Assert.Equal(spectator.ActionStepsExecuted, spectator.ActionsByKind.Values.Sum());
        Assert.True(spectator.OrderActions > 0, "Baseline PvE should execute at least one order action for telemetry coverage.");
        Assert.Equal(session.PeekAudit.Count, spectator.PeekAuditCount);
        Assert.Equal(0, spectator.AssemblyChanges);

        // Public-scope telemetry never contains hidden configuration markers.
        var spectatorJson = AuthorityFixtures.Json(spectator);
        Assert.DoesNotContain(OrderMarker, spectatorJson, StringComparison.Ordinal);
        Assert.DoesNotContain(ProducerMarker, spectatorJson, StringComparison.Ordinal);
        Assert.DoesNotContain(ReserveMarker, spectatorJson, StringComparison.Ordinal);

        // Owner-scope telemetry only reflects events present in that owner's projection.
        Assert.True(p0.AssemblyChanges >= 3);
        Assert.Equal(0, p1.AssemblyChanges);
        Assert.Equal(p0.EventCount, session.GetEventsAfter(ViewerScope.Player0, 0).Count);
    }

    [Fact]
    public void Telemetry_reports_are_deterministic_across_identical_sessions()
    {
        static string Run(ulong seed)
        {
            using var session = CreateTelemetrySession(seed);
            var setup = TelemetryCollector.Collect(session);
            DriveUntilOrderAction(session);
            var active = TelemetryCollector.Collect(session);
            var p0 = TelemetryCollector.Collect(session, ViewerScope.Player0);
            var p1 = TelemetryCollector.Collect(session, ViewerScope.Player1);
            return AuthorityFixtures.Json(new { setup, active, p0, p1 });
        }

        var first = Run(seed: 53);
        var second = Run(seed: 53);
        Assert.Equal(first, second);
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

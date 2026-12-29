using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Transport;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ControllerAndPveTests
{
    private static (AuthoritySession Session, bool Peeked) RunScriptedPeekProbe(bool allowPeek)
    {
        var session = AuthorityFixtures.NewSession(seed: 11);
        AuthorityFixtures.InstallOrder(session, 1, "order-secret-p0");
        var observedOpponentPrivate = false;
        var driver = new ScriptedDriver("probe");
        session.BindController(
            PlayerSide.Player0,
            new RemoteHumanController("remote-p0"));
        session.BindController(
            PlayerSide.Player1,
            new ScriptedController(
                "probe-p1",
                context =>
                {
                    if (context.PeekAtOpponent is { OwnUnits: not null } peek
                        && AuthorityFixtures.Json(peek).Contains("order-secret-p0", StringComparison.Ordinal))
                    {
                        observedOpponentPrivate = true;
                    }

                    return driver.Decide(context);
                },
                ControllerKind.Ai),
            allowPeek);
        AuthorityFixtures.Begin(session);
        session.InvokeController(PlayerSide.Player1);
        return (session, observedOpponentPrivate);
    }

    [Fact]
    public void Peek_requires_explicit_binding_is_audited_and_does_not_alter_rules()
    {
        var noPeekResult = RunScriptedPeekProbe(allowPeek: false);
        using var noPeekSession = noPeekResult.Session;
        Assert.Empty(noPeekSession.PeekAudit);
        Assert.False(noPeekResult.Peeked);

        var peekResult = RunScriptedPeekProbe(allowPeek: true);
        using var peekSession = peekResult.Session;
        Assert.True(peekResult.Peeked);
        var audit = Assert.Single(peekSession.PeekAudit);
        Assert.Equal(PlayerSide.Player1, audit.Seat);
        Assert.Equal("probe-p1", audit.ControllerId);
        Assert.True(audit.Sequence > 0);

        // Explicit peeking is observability only: same public start state and same digest.
        Assert.Equal(noPeekSession.Revision, peekSession.Revision);
        Assert.Equal(noPeekSession.ExportReplayDigest(), peekSession.ExportReplayDigest());
    }

    [Fact]
    public void Baseline_ai_uses_only_legal_projection_and_pve_completes_on_same_kernel()
    {
        string RunDeterministicPve(ulong seed)
        {
            using var session = AuthorityFixtures.NewSession(
                seed,
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4));
            var humanDriver = new ScriptedDriver("human");
            session.BindController(
                PlayerSide.Player0,
                new ScriptedController("human-scripted", humanDriver.Decide, ControllerKind.Scripted));
            session.BindController(PlayerSide.Player1, new BaselineAiController());
            AuthorityFixtures.Begin(session);

            AuthorityPlay.PlayUntilCompleted(session);
            Assert.Equal(AuthoritySessionStatus.Completed, session.Status);
            Assert.Equal("GameOver", session.GetView(ViewerScope.Spectator).Battle.Phase);
            Assert.NotEqual(MatchOutcome.Ongoing, session.GetView(ViewerScope.Spectator).Battle.Outcome);
            Assert.Empty(session.PeekAudit);
            return session.ExportReplayDigest();
        }

        var first = RunDeterministicPve(seed: 17);
        var second = RunDeterministicPve(seed: 17);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Baseline_ai_advances_into_a_legal_adjacent_cell_when_no_enemy_is_in_range()
    {
        using var session = AuthorityFixtures.NewSession(
            seed: 31,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 1, baseTick: 2, maxHp: 20),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 6, baseTick: 5, maxHp: 20));
        session.BindController(PlayerSide.Player0, new LocalHumanController());
        session.BindController(PlayerSide.Player1, new BaselineAiController("ai-advance"));
        AuthorityFixtures.Begin(session);

        var advanced = false;
        for (var i = 0; i < 40 && !advanced; i++)
        {
            var view = session.GetView(ViewerScope.Spectator);
            if (view.Battle.PendingUnitId == 2)
            {
                var invocation = session.InvokeController(PlayerSide.Player1);
                Assert.NotNull(invocation.Ack);
                Assert.True(invocation.Ack.Accepted, $"{invocation.Ack.Reject}/{invocation.Ack.ActionReject?.Code}");
                advanced = invocation.Intent?.Plan?.Steps.Any(step =>
                    step.ActionId == "prep.swap" && step.TargetPositionId == "P1-2") == true;
                continue;
            }

            if (view.Battle.PendingUnitId is int pending)
            {
                var side = view.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(
                    side,
                    AuthorityFixtures.PlanIntent(session, side, [], id: $"ai-advance-pass-{i}")).Accepted);
            }
            else
            {
                Assert.True(session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, $"ai-advance-tick-{i}")).Accepted);
            }
        }

        Assert.True(advanced, "Baseline AI did not advance toward the enemy through a legal adjacent empty cell.");
        Assert.Equal(5, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Cell);
    }

    [Fact]
    public void Rebind_controller_is_allowed_only_in_setup_and_does_not_alter_roster_or_revision()
    {
        using var session = AuthorityFixtures.NewSession(
            seed: 19,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4));
        session.BindController(PlayerSide.Player0, new LocalHumanController());
        session.BindController(PlayerSide.Player1, new LocalHumanController("external-p1"));
        var revision = session.Revision;
        var digest = session.ExportReplayDigest();

        session.RebindController(PlayerSide.Player1, new BaselineAiController("host-p1"));
        Assert.IsType<BaselineAiController>(session.GetControllerBinding(PlayerSide.Player1)!.Controller);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(digest, session.ExportReplayDigest());

        AuthorityFixtures.Begin(session);
        Assert.Throws<InvalidOperationException>(
            () => session.RebindController(PlayerSide.Player1, new LocalHumanController("too-late-p1")));
        Assert.IsType<BaselineAiController>(session.GetControllerBinding(PlayerSide.Player1)!.Controller);
    }

    [Fact]
    public void Swapping_controllers_does_not_change_rules_or_outcomes()
    {
        string RunWith(string mode)
        {
            using var session = AuthorityFixtures.NewSession(
                seed: 23,
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4));
            var drivers = new Dictionary<PlayerSide, ScriptedDriver>
            {
                [PlayerSide.Player0] = new("p0"),
                [PlayerSide.Player1] = new("p1"),
            };

            if (mode == "direct")
            {
                session.BindController(PlayerSide.Player0, new LocalHumanController());
                session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));
            }
            else if (mode == "scripted")
            {
                session.BindController(
                    PlayerSide.Player0,
                    new ScriptedController("scripted-p0", drivers[PlayerSide.Player0].Decide, ControllerKind.Scripted));
                session.BindController(
                    PlayerSide.Player1,
                    new ScriptedController("scripted-p1", drivers[PlayerSide.Player1].Decide, ControllerKind.Scripted));
            }
            else
            {
                session.BindController(PlayerSide.Player0, new RemoteHumanController("remote-p0"));
                session.BindController(PlayerSide.Player1, new RemoteHumanController("remote-p1"));
            }

            AuthorityFixtures.Begin(session);

            ITransportListener? listener = null;
            if (mode == "remote")
            {
                var gateway = new AuthorityTransportGateway(session);
                gateway.RegisterPlayerToken("token-p0", PlayerSide.Player0);
                gateway.RegisterPlayerToken("token-p1", PlayerSide.Player1);
                listener = gateway;
            }

            var hub = listener is null ? null : new InMemoryTransportHub { Listener = listener };
            var clients = new Dictionary<PlayerSide, InMemoryTransportClient>();
            if (hub is not null)
            {
                foreach (var (seat, token) in new[] { (PlayerSide.Player0, "token-p0"), (PlayerSide.Player1, "token-p1") })
                {
                    var client = hub.Connect();
                    client.Send(new ClientMessage
                    {
                        ProtocolVersion = TransportProtocol.Version,
                        Kind = ClientMessageKind.Hello,
                        SessionToken = token,
                    });
                    Assert.Equal(ServerMessageKind.HelloAccepted, client.Received[^1].Kind);
                    clients[seat] = client;
                }
            }

            for (var step = 0; step < 300 && session.Status != AuthoritySessionStatus.Completed; step++)
            {
                var spectator = session.GetView(ViewerScope.Spectator);
                var seat = PlayerSide.Player0;
                if (spectator.Battle.PendingUnitId is int pending)
                {
                    seat = spectator.Battle.Units.First(u => u.UnitId == pending).Side;
                }

                if (mode == "direct")
                {
                    var view = session.GetView(seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1);
                    var intent = drivers[seat].Decide(new ControllerDecisionContext(seat, view, null, 0));
                    Assert.NotNull(intent);
                    var ack = session.SubmitIntent(seat, intent!);
                    Assert.True(ack.Accepted, $"{seat}: {ack.Reject}/{ack.ActionReject?.Code}");
                }
                else if (mode == "scripted")
                {
                    var invocation = session.InvokeController(seat);
                    Assert.True(invocation.Ack!.Accepted, $"{seat}: {invocation.Ack.Reject}/{invocation.Ack.ActionReject?.Code}");
                }
                else
                {
                    var client = clients[seat];
                    client.ClearReceived();
                    var view = session.GetView(seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1);
                    var intent = drivers[seat].Decide(new ControllerDecisionContext(seat, view, null, 0));
                    Assert.NotNull(intent);
                    client.Send(new ClientMessage
                    {
                        ProtocolVersion = TransportProtocol.Version,
                        Kind = ClientMessageKind.Intent,
                        Intent = intent,
                    });
                    var response = Assert.Single(client.Received);
                    Assert.Equal(ServerMessageKind.IntentAck, response.Kind);
                    Assert.True(response.Ack!.Accepted, $"{seat}: {response.Ack.Reject}/{response.Ack.ActionReject?.Code}");
                }
            }

            Assert.Equal(AuthoritySessionStatus.Completed, session.Status);
            var finalView = AuthorityFixtures.Json(session.GetView(ViewerScope.Player0));
            var finalEvents = AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player0, 0));
            return $"{session.ExportReplayDigest()}|{finalView}|{finalEvents}";
        }

        var direct = RunWith("direct");
        var scripted = RunWith("scripted");
        var remote = RunWith("remote");
        Assert.Equal(direct, scripted);
        Assert.Equal(direct, remote);
    }

    [Fact]
    public void Hotseat_seats_share_one_authority_but_receive_only_their_own_views()
    {
        using var session = AuthorityFixtures.NewSession(seed: 29);
        AuthorityFixtures.InstallOrder(session, 1, "order-secret-p0");
        AuthorityFixtures.InstallOrder(session, 2, "order-secret-p1");
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);

        var p0 = session.GetView(ViewerScope.Player0);
        var p1 = session.GetView(ViewerScope.Player1);
        var spectator = session.GetView(ViewerScope.Spectator);

        Assert.NotNull(p0.OwnUnits);
        Assert.NotNull(p1.OwnUnits);
        Assert.Null(spectator.OwnUnits);
        Assert.Equal([1], p0.OwnUnits!.Select(u => u.UnitId).ToArray());
        Assert.Equal([2], p1.OwnUnits!.Select(u => u.UnitId).ToArray());

        var p0Json = AuthorityFixtures.Json(p0);
        var p1Json = AuthorityFixtures.Json(p1);
        var spectatorJson = AuthorityFixtures.Json(spectator);
        Assert.Contains("order-secret-p0", p0Json, StringComparison.Ordinal);
        Assert.DoesNotContain("order-secret-p1", p0Json, StringComparison.Ordinal);
        Assert.Contains("order-secret-p1", p1Json, StringComparison.Ordinal);
        Assert.DoesNotContain("order-secret-p0", p1Json, StringComparison.Ordinal);
        Assert.DoesNotContain("order-secret-p0", spectatorJson, StringComparison.Ordinal);
        Assert.DoesNotContain("order-secret-p1", spectatorJson, StringComparison.Ordinal);

        // Same public battlefield facts and same public revision for all viewers.
        Assert.Equal(AuthorityFixtures.Json(p0.Battle), AuthorityFixtures.Json(p1.Battle));
        Assert.Equal(AuthorityFixtures.Json(p0.Battle), AuthorityFixtures.Json(spectator.Battle));
        Assert.Equal(
            AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player0, 0)
                .Where(e => e.Kind != ProjectedEventKind.AssemblyChanged)
                .Select(e => e.Kind)),
            AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player1, 0)
                .Where(e => e.Kind != ProjectedEventKind.AssemblyChanged)
                .Select(e => e.Kind)));
    }
}

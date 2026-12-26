using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.Transport;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class TransportTests
{
    private const string P0Secret = "secret-order-p0";
    private const string P0Reserve = "secret-reserve-p0";

    private static (AuthoritySession Session, AuthorityTransportGateway Gateway, InMemoryTransportHub Hub) CreateStack(
        ulong seed = 47,
        bool bindControllers = true)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(
                1,
                PlayerSide.Player0,
                3,
                baseTick: 2,
                maxHp: 10,
                reserveWeaponId: P0Reserve),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.InstallOrder(session, 1, P0Secret);
        if (bindControllers)
        {
            session.BindController(PlayerSide.Player0, new RemoteHumanController("remote-p0"))
                   .BindController(PlayerSide.Player1, new RemoteHumanController("remote-p1"));
        }

        var gateway = new AuthorityTransportGateway(session);
        gateway.RegisterPlayerToken("token-p0", PlayerSide.Player0);
        gateway.RegisterPlayerToken("token-p1", PlayerSide.Player1);
        gateway.RegisterSpectatorToken("token-spectator");
        var hub = new InMemoryTransportHub { Listener = gateway };
        return (session, gateway, hub);
    }

    private static ClientMessage Hello(string token, string? version = null)
        => new()
        {
            ProtocolVersion = version ?? TransportProtocol.Version,
            Kind = ClientMessageKind.Hello,
            SessionToken = token,
        };

    private static ClientMessage IntentMessage(IntentEnvelope intent, string? token = null)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Intent,
            Intent = intent,
            SessionToken = token,
        };

    private static ClientMessage Resync(long afterSequence = 0)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Resync,
            AfterSequence = afterSequence,
        };

    private static ServerMessage Send(InMemoryTransportClient client, ClientMessage message)
    {
        client.ClearReceived();
        client.Send(message);
        return Assert.Single(client.Received);
    }

    private static InMemoryTransportClient ConnectPlayer(InMemoryTransportHub hub, string token)
    {
        var client = hub.Connect();
        var response = Send(client, Hello(token));
        Assert.Equal(ServerMessageKind.HelloAccepted, response.Kind);
        return client;
    }

    [Fact]
    public void Handshake_validates_protocol_version_token_and_single_binding()
    {
        var (session, gateway, hub) = CreateStack();
        using var _ = session;

        Assert.Throws<ArgumentException>(() => gateway.RegisterPlayerToken("token-p0", PlayerSide.Player0));
        Assert.Throws<ArgumentException>(() => gateway.RegisterSpectatorToken("token-spectator"));

        var client = hub.Connect();
        var notBound = Send(client, Resync());
        Assert.Equal(ServerMessageKind.Rejected, notBound.Kind);
        Assert.Equal(TransportRejectCode.NotBound, notBound.Reject);

        var badVersion = Send(client, Hello("token-p0", version: "0.0.0-bad"));
        Assert.Equal(ServerMessageKind.HandshakeRejected, badVersion.Kind);
        Assert.Equal(TransportRejectCode.VersionMismatch, badVersion.Reject);
        Assert.Equal(TransportProtocol.Version, badVersion.ProtocolVersion);

        var badToken = Send(client, Hello("token-unknown"));
        Assert.Equal(ServerMessageKind.HandshakeRejected, badToken.Kind);
        Assert.Equal(TransportRejectCode.InvalidToken, badToken.Reject);

        var accepted = Send(client, Hello("token-p0"));
        Assert.Equal(ServerMessageKind.HelloAccepted, accepted.Kind);
        Assert.Equal(PlayerSide.Player0, accepted.Seat);
        Assert.Equal(ViewerScope.Player0, accepted.Viewer);
        Assert.Equal(TransportProtocol.Version, accepted.ProtocolVersion);

        var second = hub.Connect();
        var duplicateBinding = Send(second, Hello("token-p0"));
        Assert.Equal(ServerMessageKind.HandshakeRejected, duplicateBinding.Kind);
        Assert.Equal(TransportRejectCode.AlreadyBound, duplicateBinding.Reject);

        var rehello = Send(client, Hello("token-p0"));
        Assert.Equal(ServerMessageKind.HandshakeRejected, rehello.Kind);
        Assert.Equal(TransportRejectCode.AlreadyBound, rehello.Reject);

        var heartbeat = Send(client, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Heartbeat,
            Nonce = 42,
        });
        Assert.Equal(ServerMessageKind.HeartbeatAccepted, heartbeat.Kind);
        Assert.Equal(42, heartbeat.Nonce);
        Assert.Equal(TransportProtocol.Version, heartbeat.ProtocolVersion);

        var staleProtocol = Send(client, new ClientMessage
        {
            ProtocolVersion = "0.0.0-old",
            Kind = ClientMessageKind.Heartbeat,
            Nonce = 43,
        });
        Assert.Equal(ServerMessageKind.Rejected, staleProtocol.Kind);
        Assert.Equal(TransportRejectCode.VersionMismatch, staleProtocol.Reject);
        Assert.Equal(AuthoritySessionStatus.Setup, session.Status);
    }

    [Fact]
    public void Remote_clients_can_only_submit_own_intents_and_tampering_is_rejected()
    {
        var (session, _, hub) = CreateStack();
        using var _ = session;
        var p0 = ConnectPlayer(hub, "token-p0");
        var p1 = ConnectPlayer(hub, "token-p1");
        var spectator = ConnectPlayer(hub, "token-spectator");

        var spectatorAck = Send(
            spectator,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "spec-start")));
        Assert.Equal(ServerMessageKind.IntentAck, spectatorAck.Kind);
        Assert.False(spectatorAck.Ack!.Accepted);
        Assert.Equal(AuthorityRejectCode.NotAuthorized, spectatorAck.Ack.Reject);
        Assert.Equal(0, session.Revision);

        var impersonation = Send(
            p1,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "p1-as-p0")));
        Assert.False(impersonation.Ack!.Accepted);
        Assert.Equal(AuthorityRejectCode.NotAuthorized, impersonation.Ack.Reject);
        Assert.Equal(0, session.Revision);

        var wrongApi = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "wrong-api",
                apiVersion: "0.0.0")));
        Assert.Equal(AuthorityRejectCode.VersionMismatch, wrongApi.Ack!.Reject);
        Assert.Equal(0, session.Revision);

        var p1ReceivedBefore = p1.Received.ToArray();
        var startAck = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "start")));
        Assert.True(startAck.Ack!.Accepted);
        Assert.Equal(1, session.Revision);
        // Responses are delivered only to the requesting connection.
        Assert.Equal(p1ReceivedBefore.Length, p1.Received.Count);
        Assert.DoesNotContain(p1.Received, m => m.Ack?.IntentId == "start");

        var stale = Send(
            p1,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player1,
                IntentKind.AdvanceTick,
                id: "stale-advance",
                expectedRevision: 0)));
        Assert.Equal(AuthorityRejectCode.StaleRevision, stale.Ack!.Reject);
        Assert.Equal(1, session.Revision);

        var advance = Send(
            p1,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player1,
                IntentKind.AdvanceTick,
                id: "advance-1")));
        Assert.True(advance.Ack!.Accepted);
        Assert.Equal(2, session.Revision);

        var tokenTamper = Send(
            p1,
            IntentMessage(
                AuthorityFixtures.Intent(
                    session,
                    PlayerSide.Player1,
                    IntentKind.AdvanceTick,
                    id: "token-tamper"),
                token: "token-p0"));
        Assert.Equal(ServerMessageKind.Rejected, tokenTamper.Kind);
        Assert.Equal(TransportRejectCode.NotAuthorized, tokenTamper.Reject);

        var missingIntent = Send(
            p0,
            new ClientMessage
            {
                ProtocolVersion = TransportProtocol.Version,
                Kind = ClientMessageKind.Intent,
            });
        Assert.Equal(ServerMessageKind.Rejected, missingIntent.Kind);
        Assert.Equal(TransportRejectCode.MalformedMessage, missingIntent.Reject);

        var unknownKind = Send(
            p0,
            new ClientMessage
            {
                ProtocolVersion = TransportProtocol.Version,
                Kind = (ClientMessageKind)99,
            });
        Assert.Equal(ServerMessageKind.Rejected, unknownKind.Kind);
        Assert.Equal(TransportRejectCode.UnknownMessage, unknownKind.Reject);

        var badResync = Send(
            p0,
            new ClientMessage
            {
                ProtocolVersion = TransportProtocol.Version,
                Kind = ClientMessageKind.Resync,
                AfterSequence = -1,
            });
        Assert.Equal(ServerMessageKind.Rejected, badResync.Kind);
        Assert.Equal(TransportRejectCode.MalformedMessage, badResync.Reject);

        var p1Sync = Send(p1, Resync());
        Assert.Equal(ServerMessageKind.Sync, p1Sync.Kind);
        Assert.Equal(ViewerScope.Player1, p1Sync.Viewer);
        Assert.Null(p1Sync.View!.OwnUnits!.Single(u => u.UnitId == 2).Domain!.FrozenReason);
        var p1SyncJson = AuthorityFixtures.Json(p1Sync);
        Assert.DoesNotContain(P0Secret, p1SyncJson, StringComparison.Ordinal);
        Assert.DoesNotContain(P0Reserve, p1SyncJson, StringComparison.Ordinal);

        var spectatorSync = Send(spectator, Resync());
        Assert.Equal(ServerMessageKind.Sync, spectatorSync.Kind);
        Assert.Null(spectatorSync.View!.OwnUnits);
        Assert.DoesNotContain(P0Secret, AuthorityFixtures.Json(spectatorSync), StringComparison.Ordinal);

        var p0Sync = Send(p0, Resync());
        Assert.Contains(P0Secret, AuthorityFixtures.Json(p0Sync), StringComparison.Ordinal);
        Assert.Equal(2, session.Revision);
    }

    [Fact]
    public void Reconnect_resync_and_spectator_streams_stay_consistent_and_leak_free()
    {
        var (session, _, hub) = CreateStack(seed: 53);
        using var _ = session;
        var p0 = ConnectPlayer(hub, "token-p0");
        var p1 = ConnectPlayer(hub, "token-p1");
        var spectator = ConnectPlayer(hub, "token-spectator");

        var start = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "start")));
        Assert.True(start.Ack!.Accepted);

        var tickMessage = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.AdvanceTick,
                id: "tick-1")));
        Assert.True(tickMessage.Ack!.Accepted);

        var p1Full = Send(p1, Resync());
        Assert.Equal(ServerMessageKind.Sync, p1Full.Kind);
        var firstEvents = p1Full.Events!;
        var lastSequence = p1Full.View!.LastEventSequence;
        Assert.Equal(firstEvents.Count, lastSequence);
        Assert.Equal(
            Enumerable.Range(1, firstEvents.Count).Select(i => (long)i).ToArray(),
            firstEvents.Select(e => e.Sequence).ToArray());
        Assert.DoesNotContain(P0Secret, AuthorityFixtures.Json(p1Full), StringComparison.Ordinal);

        var noNew = Send(p1, Resync(lastSequence));
        Assert.Empty(noNew.Events!);

        // Disconnect P1, advance the authority while it is offline, then reconnect with the same token.
        var oldConnectionId = p1.ConnectionId;
        p1.Disconnect();
        Assert.Throws<InvalidOperationException>(() => p1.Send(Resync(lastSequence)));

        var advanceOffline = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.AdvanceTick,
                id: "tick-2")));
        Assert.True(advanceOffline.Ack!.Accepted);
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);

        var switchPlan = Send(
            p0,
            IntentMessage(AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "prep.switch" }])));
        Assert.True(switchPlan.Ack!.Accepted, switchPlan.Ack.Reject?.ToString());

        var reconnected = hub.Connect();
        Assert.NotEqual(oldConnectionId, reconnected.ConnectionId);
        var hello = Send(reconnected, Hello("token-p1"));
        Assert.Equal(ServerMessageKind.HelloAccepted, hello.Kind);
        Assert.Equal(ViewerScope.Player1, hello.Viewer);
        var delta = Send(reconnected, Resync(lastSequence));
        Assert.Equal(ServerMessageKind.Sync, delta.Kind);
        Assert.NotEmpty(delta.Events!);
        Assert.Equal(lastSequence + 1, delta.Events![0].Sequence);
        Assert.DoesNotContain(P0Secret, AuthorityFixtures.Json(delta), StringComparison.Ordinal);
        // The reserve weapon became public current weapon through the switch action (revealed).
        Assert.Contains(delta.Events!, e => e.Kind == ProjectedEventKind.WeaponSwitched && e.WeaponId == P0Reserve);

        var combined = firstEvents.Concat(delta.Events!).ToArray();
        Assert.Equal(
            AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player1, 0)),
            AuthorityFixtures.Json(combined));
        Assert.Equal(
            AuthorityFixtures.Json(session.GetView(ViewerScope.Player1)),
            AuthorityFixtures.Json(delta.View));

        var spectatorSync = Send(spectator, Resync());
        Assert.Equal(ViewerScope.Spectator, spectatorSync.Viewer);
        Assert.Null(spectatorSync.View!.OwnUnits);
        Assert.Equal(
            AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Spectator, 0)),
            AuthorityFixtures.Json(spectatorSync.Events));
        var spectatorJson = AuthorityFixtures.Json(spectatorSync);
        Assert.DoesNotContain(P0Secret, spectatorJson, StringComparison.Ordinal);
        // The switch revealed the promoted weapon publicly (allowed), but the hidden order stays hidden.
        Assert.Contains(P0Reserve, spectatorJson, StringComparison.Ordinal);

        var heartbeat = Send(spectator, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Heartbeat,
            Nonce = 99,
        });
        Assert.Equal(ServerMessageKind.HeartbeatAccepted, heartbeat.Kind);
        Assert.Equal(99, heartbeat.Nonce);

        // A second live binding for the same token is refused until the old connection disconnects.
        var blockedSpectator = hub.Connect();
        var blockedHello = Send(blockedSpectator, Hello("token-spectator"));
        Assert.Equal(ServerMessageKind.HandshakeRejected, blockedHello.Kind);
        Assert.Equal(TransportRejectCode.AlreadyBound, blockedHello.Reject);
        spectator.Disconnect();
        blockedSpectator.Disconnect();

        // Spectator tokens remain read-only after reconnect as well.
        var spectatorAgain = hub.Connect();
        Assert.Equal(ServerMessageKind.HelloAccepted, Send(spectatorAgain, Hello("token-spectator")).Kind);
        var forbidden = Send(
            spectatorAgain,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.AdvanceTick,
                id: "spectator-intent")));
        Assert.Equal(AuthorityRejectCode.NotAuthorized, forbidden.Ack!.Reject);
    }
}

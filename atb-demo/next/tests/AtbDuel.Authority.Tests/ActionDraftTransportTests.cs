using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.Transport;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ActionDraftTransportTests
{
    private const string P0Reserve = "secret-reserve-p0";

    private static (AuthoritySession Session, AuthorityTransportGateway Gateway, InMemoryTransportHub Hub) CreateStack(
        ulong seed = 47,
        bool withOrder = false)
    {
        var maxHp = withOrder ? 6 : 10;
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(
                1,
                PlayerSide.Player0,
                3,
                baseTick: 2,
                maxHp: maxHp,
                reserveWeaponId: P0Reserve),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: maxHp));
        if (withOrder)
        {
            AuthorityFixtures.InstallProducer(session, 1, "draft-producer");
            AuthorityFixtures.InstallWorkbench(session, 1, "draft-workbench");
            AuthorityFixtures.InstallOrder(session, 1, "draft-order");
        }

        session.BindController(PlayerSide.Player0, new RemoteHumanController("remote-p0"))
               .BindController(PlayerSide.Player1, new RemoteHumanController("remote-p1"));
        var gateway = new AuthorityTransportGateway(session);
        gateway.RegisterPlayerToken("token-p0", PlayerSide.Player0);
        gateway.RegisterPlayerToken("token-p1", PlayerSide.Player1);
        gateway.RegisterSpectatorToken("token-spectator");
        var hub = new InMemoryTransportHub { Listener = gateway };
        return (session, gateway, hub);
    }

    private static ClientMessage Hello(string token)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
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

    private static ClientMessage DraftMessage(DraftRequest draft, string? token = null)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Draft,
            Draft = draft,
            SessionToken = token,
        };

    private static ServerMessage Send(InMemoryTransportClient client, ClientMessage message)
    {
        client.ClearReceived();
        client.Send(message);
        return Assert.Single(client.Received);
    }

    private static DraftResponse SendDraft(InMemoryTransportClient client, DraftRequest request)
    {
        var response = Send(client, DraftMessage(request));
        Assert.Equal(ServerMessageKind.Draft, response.Kind);
        Assert.Equal(TransportProtocol.Version, response.ProtocolVersion);
        Assert.NotNull(response.Draft);
        return response.Draft!;
    }

    private static InMemoryTransportClient Connect(InMemoryTransportHub hub, string token)
    {
        var client = hub.Connect();
        var response = Send(client, Hello(token));
        Assert.Equal(ServerMessageKind.HelloAccepted, response.Kind);
        return client;
    }

    private static void ReachPendingPlayer0(AuthoritySession session, InMemoryTransportClient p0)
    {
        var start = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "wire-start")));
        Assert.True(start.Ack!.Accepted, start.Ack.Reject?.ToString());
        for (var i = 0; i < 10; i++)
        {
            var pending = session.GetView(ViewerScope.Spectator).Battle.PendingUnitId;
            if (pending == 1)
            {
                return;
            }

            Assert.Null(pending);
            var advance = Send(
                p0,
                IntentMessage(AuthorityFixtures.Intent(
                    session,
                    PlayerSide.Player0,
                    IntentKind.AdvanceTick,
                    id: $"wire-advance-{i}")));
            Assert.True(advance.Ack!.Accepted, advance.Ack.Reject?.ToString());
        }

        Assert.Fail("Player0 never became the pending actor.");
    }

    private static ReadoutProjection ReachFeasibleOrder(AuthoritySession session, InMemoryTransportClient p0)
    {
        var start = Send(
            p0,
            IntentMessage(AuthorityFixtures.Intent(
                session,
                PlayerSide.Player0,
                IntentKind.BeginBattle,
                id: "order-wire-start")));
        Assert.True(start.Ack!.Accepted, start.Ack.Reject?.ToString());
        for (var step = 0; step < 80; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                if (pending == 1)
                {
                    var readout = session.GetView(ViewerScope.Player0)
                        .OwnUnits!.Single(u => u.UnitId == 1)
                        .Domain.Readouts.FirstOrDefault(r => r.Feasible);
                    if (readout is not null)
                    {
                        return readout;
                    }
                }

                var seat = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                var pass = Send(
                    p0,
                    IntentMessage(AuthorityFixtures.PlanIntent(session, seat, [], id: $"order-wire-pass-{step}")));
                Assert.True(pass.Ack!.Accepted, $"{seat} pass: {pass.Ack.Reject}/{pass.Ack.ActionReject?.Code}");
            }
            else
            {
                var advance = Send(
                    p0,
                    IntentMessage(AuthorityFixtures.Intent(
                        session,
                        PlayerSide.Player0,
                        IntentKind.AdvanceTick,
                        id: $"order-wire-tick-{step}")));
                Assert.True(advance.Ack!.Accepted, $"advance: {advance.Ack.Reject}");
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

    private static readonly ActionPlanStep Attack = new() { ActionId = "combat.attack", TargetUnitId = 2 };

    [Fact]
    public void Wire_draft_round_trip_stays_private_until_atomic_confirm()
    {
        var (session, _, hub) = CreateStack();
        using var _ = session;
        var p0 = Connect(hub, "token-p0");
        var p1 = Connect(hub, "token-p1");
        var spectator = Connect(hub, "token-spectator");
        ReachPendingPlayer0(session, p0);

        var revisionBefore = session.Revision;
        var baseline = PublicSnapshot(session);
        var p1Received = p1.Received.Count;
        var spectatorReceived = spectator.Received.Count;

        var opened = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Open });
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        Assert.Equal(DraftOperationKind.Open, opened.Operation);
        Assert.Null(opened.Reject);
        Assert.Null(opened.ActionReject);
        Assert.Null(opened.Ack);
        var draft = opened.Draft!;
        Assert.Equal(PlayerSide.Player0, draft.Owner);
        Assert.Equal(revisionBefore, draft.BaseRevision);
        Assert.Equal(0, draft.Depth);
        Assert.Empty(draft.Steps);
        Assert.Equal(1, draft.View.Battle.PendingUnitId);
        Assert.Equal(baseline, PublicSnapshot(session));
        Assert.Equal(p1Received, p1.Received.Count);
        Assert.Equal(spectatorReceived, spectator.Received.Count);

        var switched = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draft.DraftId,
            Step = new ActionPlanStep { ActionId = "prep.switch" },
        });
        Assert.True(switched.Accepted, switched.ActionReject?.Code.ToString() ?? switched.Reject?.ToString());
        Assert.NotNull(switched.Draft);
        Assert.Equal(1, switched.Draft!.Depth);
        Assert.Equal(P0Reserve, switched.Draft.View.OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId);
        Assert.Equal(baseline, PublicSnapshot(session));

        var attacked = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draft.DraftId,
            Step = Attack,
        });
        Assert.True(attacked.Accepted, attacked.ActionReject?.Code.ToString() ?? attacked.Reject?.ToString());
        Assert.NotNull(attacked.Draft);
        Assert.Equal(2, attacked.Draft!.Depth);
        Assert.Equal(7, attacked.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(2, attacked.Draft.Steps.Count);
        Assert.Equal(baseline, PublicSnapshot(session));
        Assert.Equal(p1Received, p1.Received.Count);
        Assert.Equal(spectatorReceived, spectator.Received.Count);

        // Another player cannot even learn that the id exists; a spectator has no draft channel at all.
        var p1View = SendDraft(p1, new DraftRequest { Operation = DraftOperationKind.View, DraftId = draft.DraftId });
        Assert.False(p1View.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOpen, p1View.Reject);
        Assert.Null(p1View.Draft);
        var spectatorView = SendDraft(spectator, new DraftRequest
        {
            Operation = DraftOperationKind.View,
            DraftId = draft.DraftId,
        });
        Assert.False(spectatorView.Accepted);
        Assert.Equal(DraftRejectCode.NotAuthorized, spectatorView.Reject);
        Assert.Null(spectatorView.Draft);
        var spectatorOpen = SendDraft(spectator, new DraftRequest { Operation = DraftOperationKind.Open });
        Assert.False(spectatorOpen.Accepted);
        Assert.Equal(DraftRejectCode.NotAuthorized, spectatorOpen.Reject);
        Assert.Null(spectatorOpen.Draft);

        var rolledBack = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draft.DraftId,
            Depth = 1,
        });
        Assert.True(rolledBack.Accepted, rolledBack.ActionReject?.Code.ToString() ?? rolledBack.Reject?.ToString());
        Assert.NotNull(rolledBack.Draft);
        Assert.Equal(1, rolledBack.Draft!.Depth);
        Assert.Equal("prep.switch", Assert.Single(rolledBack.Draft.Steps).ActionId);
        Assert.Equal(10, rolledBack.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(baseline, PublicSnapshot(session));

        var reselected = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draft.DraftId,
            Step = Attack,
        });
        Assert.True(reselected.Accepted, reselected.ActionReject?.Code.ToString() ?? reselected.Reject?.ToString());
        Assert.Equal(2, reselected.Draft!.Depth);
        Assert.Equal(7, reselected.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(baseline, PublicSnapshot(session));
        Assert.Equal(p1Received, p1.Received.Count);
        Assert.Equal(spectatorReceived, spectator.Received.Count);

        var confirmed = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Confirm,
            DraftId = draft.DraftId,
            IntentId = "confirm-wire-plan",
            ExpectedRevision = revisionBefore,
        });
        Assert.True(confirmed.Accepted, confirmed.Ack?.Reject?.ToString() ?? confirmed.Reject?.ToString());
        Assert.Equal(DraftOperationKind.Confirm, confirmed.Operation);
        Assert.Null(confirmed.Reject);
        Assert.Null(confirmed.ActionReject);
        Assert.Null(confirmed.Draft);
        Assert.NotNull(confirmed.Ack);
        Assert.True(confirmed.Ack!.Accepted);
        Assert.Equal("confirm-wire-plan", confirmed.Ack.IntentId);
        Assert.Equal(revisionBefore + 1, confirmed.Ack.Revision);
        Assert.False(confirmed.Ack.Replayed);

        Assert.Equal(revisionBefore + 1, session.Revision);
        Assert.Equal(7, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1 && e.TargetUnitId == 2 && e.Amount == 3);
        // A private draft response is never broadcast; other connections observe through the public surface.
        Assert.Equal(p1Received, p1.Received.Count);
        Assert.Equal(spectatorReceived, spectator.Received.Count);

        var closed = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.View, DraftId = draft.DraftId });
        Assert.False(closed.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOpen, closed.Reject);
        Assert.Null(closed.Draft);

        var p1Sync = Send(p1, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Resync,
            AfterSequence = 0,
        });
        Assert.Equal(ServerMessageKind.Sync, p1Sync.Kind);
        Assert.Equal(7, p1Sync.View!.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Contains(p1Sync.Events!, e => e.Kind == ProjectedEventKind.DamageDealt && e.Amount == 3);
        Assert.Equal(AuthorityFixtures.Json(session.GetView(ViewerScope.Player1)), AuthorityFixtures.Json(p1Sync.View));
    }

    [Fact]
    public void Draft_wire_enforces_ownership_and_structured_rejections_without_corrupting_the_frame()
    {
        var (session, _, hub) = CreateStack();
        using var _ = session;
        var p0 = Connect(hub, "token-p0");
        var p1 = Connect(hub, "token-p1");
        var spectator = Connect(hub, "token-spectator");
        ReachPendingPlayer0(session, p0);
        var baseline = PublicSnapshot(session);

        var opened = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Open });
        Assert.True(opened.Accepted);
        var draftId = opened.Draft!.DraftId;

        // Connection identity selects the seat; the payload cannot claim another player's draft.
        var p1Open = SendDraft(p1, new DraftRequest { Operation = DraftOperationKind.Open });
        Assert.False(p1Open.Accepted);
        Assert.Equal(DraftRejectCode.NotYourTurn, p1Open.Reject);
        Assert.Null(p1Open.Draft);
        var p1Append = SendDraft(p1, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = Attack,
        });
        Assert.False(p1Append.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOwned, p1Append.Reject);
        Assert.Null(p1Append.Draft);
        var p1Rollback = SendDraft(p1, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draftId,
            Depth = 0,
        });
        Assert.False(p1Rollback.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOwned, p1Rollback.Reject);
        var p1Cancel = SendDraft(p1, new DraftRequest { Operation = DraftOperationKind.Cancel, DraftId = draftId });
        Assert.False(p1Cancel.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOwned, p1Cancel.Reject);
        var p1Confirm = SendDraft(p1, new DraftRequest
        {
            Operation = DraftOperationKind.Confirm,
            DraftId = draftId,
            IntentId = "p1-confirm",
            ExpectedRevision = session.Revision,
        });
        Assert.False(p1Confirm.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOwned, p1Confirm.Reject);
        Assert.Null(p1Confirm.Ack);
        Assert.Null(p1Confirm.Draft);
        Assert.Equal(baseline, PublicSnapshot(session));

        var tampered = Send(p1, DraftMessage(
            new DraftRequest { Operation = DraftOperationKind.View, DraftId = draftId },
            token: "token-p0"));
        Assert.Equal(ServerMessageKind.Rejected, tampered.Kind);
        Assert.Equal(TransportRejectCode.NotAuthorized, tampered.Reject);

        var missingDraft = Send(p0, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Draft,
        });
        Assert.Equal(ServerMessageKind.Rejected, missingDraft.Kind);
        Assert.Equal(TransportRejectCode.MalformedMessage, missingDraft.Reject);

        var unknownOperation = SendDraft(p0, new DraftRequest
        {
            Operation = (DraftOperationKind)99,
            DraftId = draftId,
        });
        Assert.False(unknownOperation.Accepted);
        Assert.Equal(DraftRejectCode.UnknownOperation, unknownOperation.Reject);
        Assert.Null(unknownOperation.Draft);

        var noDraftId = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.AppendStep, Step = Attack });
        Assert.False(noDraftId.Accepted);
        Assert.Equal(DraftRejectCode.MalformedRequest, noDraftId.Reject);
        Assert.Null(noDraftId.Draft);
        var noDepth = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Rollback, DraftId = draftId });
        Assert.False(noDepth.Accepted);
        Assert.Equal(DraftRejectCode.MalformedRequest, noDepth.Reject);
        var blankId = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.View, DraftId = "  " });
        Assert.False(blankId.Accepted);
        Assert.Equal(DraftRejectCode.MalformedRequest, blankId.Reject);

        var emptyConfirm = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Confirm,
            DraftId = draftId,
            IntentId = "confirm-empty",
            ExpectedRevision = session.Revision,
        });
        Assert.False(emptyConfirm.Accepted);
        Assert.Equal(DraftRejectCode.EmptyDraft, emptyConfirm.Reject);
        Assert.Null(emptyConfirm.Ack);
        Assert.Equal(0, emptyConfirm.Draft!.Depth);

        var nullStep = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = null,
        });
        Assert.False(nullStep.Accepted);
        Assert.Equal(DraftRejectCode.MalformedStep, nullStep.Reject);
        Assert.Null(nullStep.ActionReject);
        Assert.Equal(0, nullStep.Draft!.Depth);

        var blankStep = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = new ActionPlanStep { ActionId = "   " },
        });
        Assert.False(blankStep.Accepted);
        Assert.Equal(DraftRejectCode.MalformedStep, blankStep.Reject);
        Assert.Equal(0, blankStep.Draft!.Depth);
        Assert.Empty(blankStep.Draft.Steps);

        var badDepth = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draftId,
            Depth = -1,
        });
        Assert.False(badDepth.Accepted);
        Assert.Equal(DraftRejectCode.InvalidDepth, badDepth.Reject);
        Assert.Equal(0, badDepth.Draft!.Depth);

        var tooDeep = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draftId,
            Depth = 1,
        });
        Assert.False(tooDeep.Accepted);
        Assert.Equal(DraftRejectCode.InvalidDepth, tooDeep.Reject);
        Assert.Equal(0, tooDeep.Draft!.Depth);

        var badTarget = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 },
        });
        Assert.False(badTarget.Accepted);
        Assert.Null(badTarget.Reject);
        Assert.NotNull(badTarget.ActionReject);
        Assert.Equal(ActionRejectCode.TargetNotFound, badTarget.ActionReject!.Code);
        Assert.Equal(0, badTarget.ActionReject.StepIndex);
        Assert.Equal(0, badTarget.Draft!.Depth);
        Assert.Equal(baseline, PublicSnapshot(session));

        var accepted = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = Attack,
        });
        Assert.True(accepted.Accepted, accepted.ActionReject?.Code.ToString() ?? accepted.Reject?.ToString());
        Assert.Equal(1, accepted.Draft!.Depth);
        Assert.Equal(8, accepted.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        // A rejected second step never partially applies, and the previous accepted frame stays usable.
        var invalidSecond = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 },
        });
        Assert.False(invalidSecond.Accepted);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, invalidSecond.ActionReject!.Code);
        Assert.Equal(1, invalidSecond.ActionReject.StepIndex);
        Assert.Equal(1, invalidSecond.Draft!.Depth);
        Assert.Equal(8, invalidSecond.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var badDepthAfterStep = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draftId,
            Depth = 99,
        });
        Assert.False(badDepthAfterStep.Accepted);
        Assert.Equal(DraftRejectCode.InvalidDepth, badDepthAfterStep.Reject);
        Assert.Equal(1, badDepthAfterStep.Draft!.Depth);
        Assert.Equal(8, badDepthAfterStep.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var nullStepAfterStep = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = null,
        });
        Assert.False(nullStepAfterStep.Accepted);
        Assert.Equal(DraftRejectCode.MalformedStep, nullStepAfterStep.Reject);
        Assert.Equal(1, nullStepAfterStep.Draft!.Depth);
        Assert.Equal(8, nullStepAfterStep.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(baseline, PublicSnapshot(session));

        var cancelled = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Cancel, DraftId = draftId });
        Assert.True(cancelled.Accepted);
        Assert.Null(cancelled.Reject);
        Assert.Null(cancelled.ActionReject);
        Assert.Null(cancelled.Ack);
        Assert.Null(cancelled.Draft);
        var afterCancel = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.View, DraftId = draftId });
        Assert.False(afterCancel.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOpen, afterCancel.Reject);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draftId));
        Assert.Equal(baseline, PublicSnapshot(session));
    }

    [Fact]
    public void Wire_draft_is_owner_private_across_reconnect_and_keeps_its_base_revision_for_stale_confirm()
    {
        var (session, _, hub) = CreateStack();
        using var _ = session;
        var p0 = Connect(hub, "token-p0");
        var p1 = Connect(hub, "token-p1");
        var spectator = Connect(hub, "token-spectator");
        ReachPendingPlayer0(session, p0);
        var revisionBefore = session.Revision;
        var baseline = PublicSnapshot(session);

        var opened = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Open });
        var draftId = opened.Draft!.DraftId;
        var appended = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = Attack,
        });
        Assert.True(appended.Accepted);
        Assert.Equal(1, appended.Draft!.Depth);
        Assert.Equal(8, appended.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var oldConnectionId = p0.ConnectionId;
        p0.Disconnect();
        Assert.Throws<InvalidOperationException>(() => p0.Send(new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Draft,
            Draft = new DraftRequest { Operation = DraftOperationKind.View, DraftId = draftId },
        }));
        var p1ViewWhileOffline = SendDraft(p1, new DraftRequest
        {
            Operation = DraftOperationKind.View,
            DraftId = draftId,
        });
        Assert.False(p1ViewWhileOffline.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOpen, p1ViewWhileOffline.Reject);
        var p1Count = p1.Received.Count;
        var spectatorCount = spectator.Received.Count;

        // The old binding is released on disconnect; the same token reconnects to the same owner draft.
        var reconnected = hub.Connect();
        Assert.NotEqual(oldConnectionId, reconnected.ConnectionId);
        var hello = Send(reconnected, Hello("token-p0"));
        Assert.Equal(ServerMessageKind.HelloAccepted, hello.Kind);
        Assert.Equal(PlayerSide.Player0, hello.Seat);

        var recovered = SendDraft(reconnected, new DraftRequest
        {
            Operation = DraftOperationKind.View,
            DraftId = draftId,
        });
        Assert.True(recovered.Accepted, recovered.Reject?.ToString());
        Assert.NotNull(recovered.Draft);
        Assert.Equal(draftId, recovered.Draft!.DraftId);
        Assert.Equal(1, recovered.Draft.Depth);
        Assert.Equal(8, recovered.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(Attack.ActionId, Assert.Single(recovered.Draft.Steps).ActionId);
        Assert.Equal(Attack.TargetUnitId, Assert.Single(recovered.Draft.Steps).TargetUnitId);
        Assert.Equal(revisionBefore, session.Revision);
        Assert.Equal(baseline, PublicSnapshot(session));

        var reset = SendDraft(reconnected, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draftId,
            Depth = 0,
        });
        Assert.True(reset.Accepted);
        Assert.Equal(0, reset.Draft!.Depth);
        Assert.Equal(10, reset.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        var reattack = SendDraft(reconnected, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = Attack,
        });
        Assert.True(reattack.Accepted, reattack.ActionReject?.Code.ToString() ?? reattack.Reject?.ToString());
        Assert.Equal(1, reattack.Draft!.Depth);
        Assert.Equal(8, reattack.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(baseline, PublicSnapshot(session));
        Assert.Equal(p1Count, p1.Received.Count);
        Assert.Equal(spectatorCount, spectator.Received.Count);

        // A stale confirm returns the authority rejection and leaves the private frame at the same revision.
        var stale = SendDraft(reconnected, new DraftRequest
        {
            Operation = DraftOperationKind.Confirm,
            DraftId = draftId,
            IntentId = "wire-stale-confirm",
            ExpectedRevision = revisionBefore - 1,
        });
        Assert.False(stale.Accepted);
        Assert.Null(stale.Reject);
        Assert.Null(stale.ActionReject);
        Assert.NotNull(stale.Ack);
        Assert.False(stale.Ack!.Accepted);
        Assert.Equal(AuthorityRejectCode.StaleRevision, stale.Ack.Reject);
        Assert.Equal(revisionBefore, stale.Ack.Revision);
        Assert.False(stale.Ack.Replayed);
        Assert.NotNull(stale.Draft);
        Assert.Equal(1, stale.Draft!.Depth);
        Assert.Equal(8, stale.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(revisionBefore, session.Revision);
        Assert.Equal(baseline, PublicSnapshot(session));
        Assert.Equal(p1Count, p1.Received.Count);
        Assert.Equal(spectatorCount, spectator.Received.Count);

        var confirmed = SendDraft(reconnected, new DraftRequest
        {
            Operation = DraftOperationKind.Confirm,
            DraftId = draftId,
            IntentId = "wire-confirm-after-reconnect",
            ExpectedRevision = revisionBefore,
        });
        Assert.True(confirmed.Accepted, confirmed.Ack?.Reject?.ToString() ?? confirmed.Reject?.ToString());
        Assert.Null(confirmed.Reject);
        Assert.Null(confirmed.Draft);
        Assert.NotNull(confirmed.Ack);
        Assert.True(confirmed.Ack!.Accepted);
        Assert.Equal("wire-confirm-after-reconnect", confirmed.Ack.IntentId);
        Assert.Equal(revisionBefore + 1, confirmed.Ack.Revision);
        Assert.Equal(revisionBefore + 1, session.Revision);
        Assert.Equal(8, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);

        // Other connections were never pushed a draft response; resync reveals only the public consequence.
        Assert.Equal(p1Count, p1.Received.Count);
        Assert.Equal(spectatorCount, spectator.Received.Count);
        var ownerSync = Send(reconnected, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Resync,
            AfterSequence = 0,
        });
        Assert.Equal(ServerMessageKind.Sync, ownerSync.Kind);
        Assert.Equal(
            AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)),
            AuthorityFixtures.Json(ownerSync.View));
        var p1Sync = Send(p1, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Resync,
            AfterSequence = 0,
        });
        Assert.Equal(ServerMessageKind.Sync, p1Sync.Kind);
        Assert.Equal(8, p1Sync.View!.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Contains(p1Sync.Events!, e => e.Kind == ProjectedEventKind.DamageDealt && e.Amount == 2);
        var staleView = SendDraft(reconnected, new DraftRequest
        {
            Operation = DraftOperationKind.View,
            DraftId = draftId,
        });
        Assert.False(staleView.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOpen, staleView.Reject);
        Assert.Null(staleView.Draft);
    }

    [Fact]
    public void Public_authority_change_invalidates_wire_draft_without_partial_commit()
    {
        var (session, _, hub) = CreateStack();
        using var _ = session;
        var p0 = Connect(hub, "token-p0");
        ReachPendingPlayer0(session, p0);

        var opened = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Open });
        var draftId = opened.Draft!.DraftId;
        var appended = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = Attack,
        });
        Assert.True(appended.Accepted);
        Assert.Equal(1, appended.Draft!.Depth);
        Assert.Equal(8, appended.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var revisionBefore = session.Revision;
        // A normal public intent on the same connection is not routed through the draft: it consumes
        // the action window and invalidates the private frame instead of committing its Attack step.
        var pass = Send(
            p0,
            IntentMessage(AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [],
                id: "interleave-public-pass")));
        Assert.Equal(ServerMessageKind.IntentAck, pass.Kind);
        Assert.True(pass.Ack!.Accepted, pass.Ack.Reject?.ToString());
        Assert.Equal(revisionBefore + 1, session.Revision);
        var afterPublic = PublicSnapshot(session);
        Assert.NotEqual(revisionBefore, session.Revision);
        Assert.Equal(10, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);

        foreach (var op in new[]
                 {
                     DraftOperationKind.View,
                     DraftOperationKind.AppendStep,
                     DraftOperationKind.Rollback,
                     DraftOperationKind.Cancel,
                     DraftOperationKind.Confirm,
                 })
        {
            var request = new DraftRequest
            {
                Operation = op,
                DraftId = draftId,
                Step = Attack,
                Depth = 0,
                IntentId = "wire-confirm-after-invalidation",
                ExpectedRevision = session.Revision,
            };
            var result = SendDraft(p0, request);
            Assert.False(result.Accepted, op.ToString());
            Assert.Equal(DraftRejectCode.DraftNotOpen, result.Reject);
            Assert.Null(result.Draft);
            Assert.Null(result.ActionReject);
            Assert.Null(result.Ack);
        }

        Assert.Equal(revisionBefore + 1, session.Revision);
        Assert.Equal(afterPublic, PublicSnapshot(session));
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draftId));
    }

    [Fact]
    public void V3_order_draft_travels_over_wire_without_changing_public_state_until_confirm()
    {
        var (session, _, hub) = CreateStack(seed: 47, withOrder: true);
        using var _ = session;
        var p0 = Connect(hub, "token-p0");
        var p1 = Connect(hub, "token-p1");
        var readout = ReachFeasibleOrder(session, p0);

        var revisionBefore = session.Revision;
        var baseline = PublicSnapshot(session);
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

        var opened = SendDraft(p0, new DraftRequest { Operation = DraftOperationKind.Open });
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draftId = opened.Draft!.DraftId;
        Assert.Equal(revisionBefore, opened.Draft.BaseRevision);
        Assert.Equal(
            AuthorityFixtures.Json(ownerBefore),
            AuthorityFixtures.Json(opened.Draft.View.OwnUnits!.Single(u => u.UnitId == 1)));

        var appended = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = orderStep,
        });
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        Assert.NotNull(appended.Draft);
        Assert.Equal(1, appended.Draft!.Depth);
        var sent = Assert.Single(appended.Draft.Steps);
        Assert.Equal("combat.order", sent.ActionId);
        Assert.Equal(readout.ModuleId, sent.OptionId);
        Assert.Equal(readout.Token, sent.OptionVersion);
        var branchOwner = appended.Draft.View.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(domainBefore.JarCount - 1, branchOwner.Domain.JarCount);
        Assert.True(branchOwner.Domain.BackendVersion > domainBefore.BackendVersion);
        Assert.Equal(revisionBefore, session.Revision);
        Assert.Equal(baseline, PublicSnapshot(session));

        var p1View = SendDraft(p1, new DraftRequest { Operation = DraftOperationKind.View, DraftId = draftId });
        Assert.False(p1View.Accepted);
        Assert.Equal(DraftRejectCode.DraftNotOpen, p1View.Reject);
        Assert.Null(p1View.Draft);

        var rolledBack = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Rollback,
            DraftId = draftId,
            Depth = 0,
        });
        Assert.True(rolledBack.Accepted, rolledBack.ActionReject?.Code.ToString() ?? rolledBack.Reject?.ToString());
        Assert.Equal(0, rolledBack.Draft!.Depth);
        Assert.Equal(
            AuthorityFixtures.Json(session.GetView(ViewerScope.Player0)),
            AuthorityFixtures.Json(rolledBack.Draft.View));
        Assert.Equal(baseline, PublicSnapshot(session));

        var reselected = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.AppendStep,
            DraftId = draftId,
            Step = orderStep,
        });
        Assert.True(reselected.Accepted, reselected.ActionReject?.Code.ToString() ?? reselected.Reject?.ToString());
        Assert.Equal(1, reselected.Draft!.Depth);
        Assert.Equal(domainBefore.JarCount - 1, reselected.Draft.View.OwnUnits!.Single(u => u.UnitId == 1).Domain.JarCount);
        Assert.Equal(baseline, PublicSnapshot(session));

        var confirmed = SendDraft(p0, new DraftRequest
        {
            Operation = DraftOperationKind.Confirm,
            DraftId = draftId,
            IntentId = "wire-confirm-v3-order",
            ExpectedRevision = revisionBefore,
        });
        Assert.True(confirmed.Accepted, confirmed.Ack?.Reject?.ToString() ?? confirmed.Reject?.ToString());
        Assert.Null(confirmed.Reject);
        Assert.Null(confirmed.Draft);
        Assert.NotNull(confirmed.Ack);
        Assert.True(confirmed.Ack!.Accepted);
        Assert.Equal(revisionBefore + 1, confirmed.Ack.Revision);
        Assert.Equal(revisionBefore + 1, session.Revision);

        var ownerAfter = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(branchOwner.Domain.JarCount, ownerAfter.Domain.JarCount);
        Assert.Equal(branchOwner.Domain.BackendVersion, ownerAfter.Domain.BackendVersion);
        Assert.True(ownerAfter.Domain.JarCount < domainBefore.JarCount);
        Assert.Equal(1, TelemetryCollector.Collect(session).OrderActions);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.OrderActionResolved && e.UnitId == 1);
        Assert.NotEqual(baseline, PublicSnapshot(session));

        var p1Sync = Send(p1, new ClientMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ClientMessageKind.Resync,
            AfterSequence = 0,
        });
        Assert.Equal(ServerMessageKind.Sync, p1Sync.Kind);
        Assert.Contains(p1Sync.Events!, e => e.Kind == ProjectedEventKind.OrderActionResolved && e.UnitId == 1);
        Assert.Equal(AuthorityFixtures.Json(session.GetView(ViewerScope.Player1)), AuthorityFixtures.Json(p1Sync.View));
    }
}

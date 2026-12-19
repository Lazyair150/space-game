using AtbDuel.Contracts;
using AtbDuel.Transport;

namespace AtbDuel.Authority;

/// <summary>
/// Server-side transport endpoint (R4.5/R4.6). It authenticates connection tokens, validates
/// protocol version on every message, binds each connection to exactly one viewer, rejects
/// impersonation and forwards only intents into the authority's single intent path.
/// Spectator tokens can only resync/heartbeat; they can never submit intents. A player
/// connection receives only its own acknowledgements and viewer-scoped state/events.
/// </summary>
public sealed class AuthorityTransportGateway : ITransportListener
{
    private readonly AuthoritySession _session;
    private readonly Dictionary<string, ViewerBinding> _tokens = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConnectionBinding> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _activeTokenConnections = new(StringComparer.Ordinal);

    private sealed record ViewerBinding(ViewerScope Scope, PlayerSide? Seat);

    private sealed record ConnectionBinding(string Token, ViewerBinding Viewer);

    public AuthorityTransportGateway(AuthoritySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    public void RegisterPlayerToken(string token, PlayerSide seat)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Session token is required.", nameof(token));
        }

        if (_tokens.ContainsKey(token))
        {
            throw new ArgumentException("Session token is already registered.", nameof(token));
        }

        var scope = seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;
        _tokens.Add(token, new ViewerBinding(scope, seat));
    }

    public void RegisterSpectatorToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Session token is required.", nameof(token));
        }

        if (_tokens.ContainsKey(token))
        {
            throw new ArgumentException("Session token is already registered.", nameof(token));
        }

        _tokens.Add(token, new ViewerBinding(ViewerScope.Spectator, null));
    }

    public void UnregisterToken(string token)
    {
        _tokens.Remove(token);
        if (_activeTokenConnections.Remove(token, out var connectionId))
        {
            _connections.Remove(connectionId);
        }
    }

    public ServerMessage? OnMessage(string connectionId, ClientMessage message)
    {
        if (message is null)
        {
            return Rejected(TransportRejectCode.MalformedMessage);
        }

        if (!string.Equals(message.ProtocolVersion, TransportProtocol.Version, StringComparison.Ordinal))
        {
            return message.Kind == ClientMessageKind.Hello
                ? new ServerMessage
                {
                    ProtocolVersion = TransportProtocol.Version,
                    Kind = ServerMessageKind.HandshakeRejected,
                    Reject = TransportRejectCode.VersionMismatch,
                }
                : Rejected(TransportRejectCode.VersionMismatch);
        }

        if (message.Kind == ClientMessageKind.Hello)
        {
            return HandleHello(connectionId, message);
        }

        if (!_connections.TryGetValue(connectionId, out var binding))
        {
            return Rejected(TransportRejectCode.NotBound);
        }

        switch (message.Kind)
        {
            case ClientMessageKind.Heartbeat:
                return new ServerMessage
                {
                    ProtocolVersion = TransportProtocol.Version,
                    Kind = ServerMessageKind.HeartbeatAccepted,
                    Nonce = message.Nonce,
                };

            case ClientMessageKind.Resync:
                if (message.AfterSequence is not long afterSequence || afterSequence < 0)
                {
                    return Rejected(TransportRejectCode.MalformedMessage);
                }

                return new ServerMessage
                {
                    ProtocolVersion = TransportProtocol.Version,
                    Kind = ServerMessageKind.Sync,
                    Viewer = binding.Viewer.Scope,
                    View = _session.GetView(binding.Viewer.Scope),
                    Events = _session.GetEventsAfter(binding.Viewer.Scope, afterSequence),
                };

            case ClientMessageKind.Intent:
                if (message.Intent is null)
                {
                    return Rejected(TransportRejectCode.MalformedMessage);
                }

                if (message.SessionToken is not null
                    && !string.Equals(message.SessionToken, binding.Token, StringComparison.Ordinal))
                {
                    return Rejected(TransportRejectCode.NotAuthorized);
                }

                if (binding.Viewer.Seat is not PlayerSide seat)
                {
                    return new ServerMessage
                    {
                        ProtocolVersion = TransportProtocol.Version,
                        Kind = ServerMessageKind.IntentAck,
                        Ack = new IntentAck
                        {
                            IntentId = message.Intent.IntentId ?? string.Empty,
                            Accepted = false,
                            Reject = AuthorityRejectCode.NotAuthorized,
                            Revision = _session.Revision,
                            Replayed = false,
                        },
                    };
                }

                if (message.Intent.PlayerSlot is PlayerSide claimed && claimed != seat)
                {
                    return new ServerMessage
                    {
                        ProtocolVersion = TransportProtocol.Version,
                        Kind = ServerMessageKind.IntentAck,
                        Ack = new IntentAck
                        {
                            IntentId = message.Intent.IntentId ?? string.Empty,
                            Accepted = false,
                            Reject = AuthorityRejectCode.NotAuthorized,
                            Revision = _session.Revision,
                            Replayed = false,
                        },
                    };
                }

                var ack = _session.SubmitIntent(seat, message.Intent);
                return new ServerMessage
                {
                    ProtocolVersion = TransportProtocol.Version,
                    Kind = ServerMessageKind.IntentAck,
                    Ack = ack,
                };

            case ClientMessageKind.Draft:
                if (message.Draft is null)
                {
                    return Rejected(TransportRejectCode.MalformedMessage);
                }

                if (message.SessionToken is not null
                    && !string.Equals(message.SessionToken, binding.Token, StringComparison.Ordinal))
                {
                    return Rejected(TransportRejectCode.NotAuthorized);
                }

                return HandleDraft(binding.Viewer, message.Draft);

            default:
                return Rejected(TransportRejectCode.UnknownMessage);
        }
    }

    public void OnDisconnected(string connectionId)
    {
        if (!_connections.Remove(connectionId, out var binding))
        {
            return;
        }

        if (_activeTokenConnections.TryGetValue(binding.Token, out var active)
            && string.Equals(active, connectionId, StringComparison.Ordinal))
        {
            _activeTokenConnections.Remove(binding.Token);
        }
    }

    private ServerMessage HandleHello(string connectionId, ClientMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.SessionToken)
            || !_tokens.TryGetValue(message.SessionToken, out var viewer))
        {
            return HandshakeRejected(TransportRejectCode.InvalidToken);
        }

        if (_connections.ContainsKey(connectionId) || _activeTokenConnections.ContainsKey(message.SessionToken))
        {
            return HandshakeRejected(TransportRejectCode.AlreadyBound);
        }

        _connections[connectionId] = new ConnectionBinding(message.SessionToken, viewer);
        _activeTokenConnections[message.SessionToken] = connectionId;
        return new ServerMessage
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ServerMessageKind.HelloAccepted,
            Seat = viewer.Seat,
            Viewer = viewer.Scope,
        };
    }

    private static ServerMessage HandshakeRejected(TransportRejectCode code)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ServerMessageKind.HandshakeRejected,
            Reject = code,
        };

    private static ServerMessage Rejected(TransportRejectCode code)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ServerMessageKind.Rejected,
            Reject = code,
        };

    private ServerMessage HandleDraft(ViewerBinding viewer, DraftRequest request)
    {
        var operation = request.Operation;
        if (viewer.Seat is not PlayerSide seat)
        {
            return DraftRejected(operation, DraftRejectCode.NotAuthorized);
        }

        switch (operation)
        {
            case DraftOperationKind.Open:
                return DraftResult(operation, _session.OpenActionDraft(seat));

            case DraftOperationKind.AppendStep:
                if (!HasDraftId(request))
                {
                    return DraftRejected(operation, DraftRejectCode.MalformedRequest);
                }

                return DraftResult(
                    operation,
                    _session.TryAppendActionDraftStep(seat, request.DraftId!, request.Step!));

            case DraftOperationKind.Rollback:
                if (!HasDraftId(request) || request.Depth is not int depth)
                {
                    return DraftRejected(operation, DraftRejectCode.MalformedRequest);
                }

                return DraftResult(operation, _session.RollbackActionDraft(seat, request.DraftId!, depth));

            case DraftOperationKind.Cancel:
                if (!HasDraftId(request))
                {
                    return DraftRejected(operation, DraftRejectCode.MalformedRequest);
                }

                return DraftResult(operation, _session.CancelActionDraft(seat, request.DraftId!));

            case DraftOperationKind.Confirm:
                if (!HasDraftId(request))
                {
                    return DraftRejected(operation, DraftRejectCode.MalformedRequest);
                }

                return ConfirmDraft(seat, request.DraftId!, request);

            case DraftOperationKind.View:
                if (!HasDraftId(request))
                {
                    return DraftRejected(operation, DraftRejectCode.MalformedRequest);
                }

                var projection = _session.GetActionDraftView(seat, request.DraftId!);
                if (projection is null)
                {
                    // Nonexistent and foreign drafts are indistinguishable on the read path.
                    return DraftRejected(operation, DraftRejectCode.DraftNotOpen);
                }

                return DraftAccepted(operation, projection);

            default:
                return DraftRejected(operation, DraftRejectCode.UnknownOperation);
        }
    }

    private ServerMessage ConfirmDraft(PlayerSide seat, string draftId, DraftRequest request)
    {
        var reject = _session.PeekActionDraftReject(seat, draftId);
        if (reject is not null)
        {
            return DraftRejected(DraftOperationKind.Confirm, MapDraftReject(reject.Value));
        }

        var current = _session.GetActionDraftView(seat, draftId);
        if (current is null)
        {
            return DraftRejected(DraftOperationKind.Confirm, DraftRejectCode.DraftNotOpen);
        }

        if (current.Depth == 0)
        {
            return DraftRejected(
                DraftOperationKind.Confirm,
                DraftRejectCode.EmptyDraft,
                MapDraftProjection(current));
        }

        var ack = _session.ConfirmActionDraft(seat, draftId, request.IntentId, request.ExpectedRevision);
        var remaining = ack.Accepted ? null : _session.GetActionDraftView(seat, draftId);
        return DraftMessage(new DraftResponse
        {
            Operation = DraftOperationKind.Confirm,
            Accepted = ack.Accepted,
            Ack = ack,
            Draft = remaining is null ? null : MapDraftProjection(remaining),
        });
    }

    private static bool HasDraftId(DraftRequest request)
        => !string.IsNullOrWhiteSpace(request.DraftId);

    private static ServerMessage DraftResult(DraftOperationKind operation, ActionDraftResult result)
    {
        var response = new DraftResponse
        {
            Operation = operation,
            Accepted = result.Accepted,
            Reject = result.Reject is ActionDraftRejectCode code ? MapDraftReject(code) : null,
            ActionReject = result.ActionReject,
            Draft = result.Draft is null ? null : MapDraftProjection(result.Draft),
        };
        return DraftMessage(response);
    }

    private static ServerMessage DraftAccepted(DraftOperationKind operation, ActionDraftProjection projection)
        => DraftMessage(new DraftResponse
        {
            Operation = operation,
            Accepted = true,
            Draft = MapDraftProjection(projection),
        });

    private static ServerMessage DraftRejected(
        DraftOperationKind operation,
        DraftRejectCode code,
        DraftProjection? draft = null)
        => DraftMessage(new DraftResponse
        {
            Operation = operation,
            Accepted = false,
            Reject = code,
            Draft = draft,
        });

    private static ServerMessage DraftMessage(DraftResponse response)
        => new()
        {
            ProtocolVersion = TransportProtocol.Version,
            Kind = ServerMessageKind.Draft,
            Draft = response,
        };

    private static DraftRejectCode MapDraftReject(ActionDraftRejectCode code)
        => code switch
        {
            ActionDraftRejectCode.SessionNotActive => DraftRejectCode.SessionNotActive,
            ActionDraftRejectCode.NoPendingActor => DraftRejectCode.NoPendingActor,
            ActionDraftRejectCode.NotYourTurn => DraftRejectCode.NotYourTurn,
            ActionDraftRejectCode.DraftNotOpen => DraftRejectCode.DraftNotOpen,
            ActionDraftRejectCode.DraftNotOwned => DraftRejectCode.DraftNotOwned,
            ActionDraftRejectCode.InvalidDepth => DraftRejectCode.InvalidDepth,
            ActionDraftRejectCode.MalformedStep => DraftRejectCode.MalformedStep,
            ActionDraftRejectCode.SeatNotBound => DraftRejectCode.SeatNotBound,
            _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown action draft reject code."),
        };

    private static DraftProjection MapDraftProjection(ActionDraftProjection projection)
        => new()
        {
            DraftId = projection.DraftId,
            Owner = projection.Owner,
            BaseRevision = projection.BaseRevision,
            Depth = projection.Depth,
            Steps = projection.Steps.Select(step => new ActionPlanStep
            {
                ActionId = step.ActionId,
                TargetUnitId = step.TargetUnitId,
                OptionId = step.OptionId,
                OptionVersion = step.OptionVersion,
            }).ToArray(),
            View = projection.View,
        };
}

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
}

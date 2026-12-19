using AtbDuel.Contracts;

namespace AtbDuel.Transport;

/// <summary>
/// Transport wire version (R4 preview contract). It is intentionally separate from rule
/// rulesets and content versions: the authority validates it on every handshake/message.
/// </summary>
public static class TransportProtocol
{
    public const string Version = AtbDuelApi.Version;
}

/// <summary>
/// Client-to-server message kinds. Clients can submit intents, drive their own private action
/// draft, or read public state; rules never run here.
/// </summary>
public enum ClientMessageKind
{
    Hello = 0,
    Intent = 1,
    Resync = 2,
    Heartbeat = 3,
    Draft = 4,
}

public enum ServerMessageKind
{
    HelloAccepted = 0,
    HandshakeRejected = 1,
    IntentAck = 2,
    Sync = 3,
    HeartbeatAccepted = 4,
    Rejected = 5,
    Draft = 6,
}

public enum TransportRejectCode
{
    VersionMismatch = 0,
    InvalidToken = 1,
    AlreadyBound = 2,
    NotBound = 3,
    NotAuthorized = 4,
    SessionClosed = 5,
    MalformedMessage = 6,
    UnknownMessage = 7,
}

/// <summary>
/// One transport request envelope. A connection binds to a session token during Hello;
/// after binding, clients only send intents, resync pulls and heartbeats.
/// </summary>
public sealed record ClientMessage
{
    public required string ProtocolVersion { get; init; }
    public required ClientMessageKind Kind { get; init; }
    public string? SessionToken { get; init; }
    public IntentEnvelope? Intent { get; init; }
    public DraftRequest? Draft { get; init; }
    public long? AfterSequence { get; init; }
    public long? Nonce { get; init; }
}

/// <summary>
/// One transport response envelope, delivered only to the requesting connection. Projected
/// state/events are scoped to the connection's viewer; a peer never receives another
/// connection's acknowledgement or projection.
/// </summary>
public sealed record ServerMessage
{
    public required string ProtocolVersion { get; init; }
    public required ServerMessageKind Kind { get; init; }
    public PlayerSide? Seat { get; init; }
    public ViewerScope? Viewer { get; init; }
    public IntentAck? Ack { get; init; }
    public DraftResponse? Draft { get; init; }
    public PlayerView? View { get; init; }
    public IReadOnlyList<ProjectedEvent>? Events { get; init; }
    public TransportRejectCode? Reject { get; init; }
    public long? Nonce { get; init; }
}

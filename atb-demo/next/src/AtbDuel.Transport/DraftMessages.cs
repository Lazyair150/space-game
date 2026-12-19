using AtbDuel.Contracts;

namespace AtbDuel.Transport;

/// <summary>The caller-owned action draft operations carried by a <see cref="ClientMessageKind.Draft"/> envelope.</summary>
public enum DraftOperationKind
{
    Open = 0,
    AppendStep = 1,
    Rollback = 2,
    Cancel = 3,
    Confirm = 4,
    View = 5,
}

/// <summary>
/// Draft-path outcomes. Codes 0-7 mirror the authority draft rejection vocabulary; the
/// remaining values are transport-level rejections of the draft request itself.
/// </summary>
public enum DraftRejectCode
{
    SessionNotActive = 0,
    NoPendingActor = 1,
    NotYourTurn = 2,
    DraftNotOpen = 3,
    DraftNotOwned = 4,
    InvalidDepth = 5,
    MalformedStep = 6,
    SeatNotBound = 7,
    NotAuthorized = 8,
    MalformedRequest = 9,
    UnknownOperation = 10,
    EmptyDraft = 11,
}

/// <summary>
/// One owner-scoped draft command. Identity and seat never travel here: the gateway uses the
/// authenticated connection binding. A confirm may carry an intent id and expected public
/// revision so the authorization and idempotency checks match a regular intent submission.
/// </summary>
public sealed record DraftRequest
{
    public required DraftOperationKind Operation { get; init; }
    public string? DraftId { get; init; }
    public ActionPlanStep? Step { get; init; }
    public int? Depth { get; init; }
    public string? IntentId { get; init; }
    public long? ExpectedRevision { get; init; }
}

/// <summary>A private draft view returned only to the owner connection.</summary>
public sealed record DraftProjection
{
    public required string DraftId { get; init; }
    public required PlayerSide Owner { get; init; }
    public required long BaseRevision { get; init; }
    public required int Depth { get; init; }
    public required IReadOnlyList<ActionPlanStep> Steps { get; init; }
    public required PlayerView View { get; init; }
}

/// <summary>
/// Result of one draft command, delivered only to the requesting connection. Reject is set
/// for a draft-path rejection; ActionReject carries a rule rejection of a step; Ack is set
/// for a confirm (accepted or rejected by the public authority path) and Draft is the
/// resulting private frame when one remains.
/// </summary>
public sealed record DraftResponse
{
    public required DraftOperationKind Operation { get; init; }
    public required bool Accepted { get; init; }
    public DraftRejectCode? Reject { get; init; }
    public ActionReject? ActionReject { get; init; }
    public DraftProjection? Draft { get; init; }
    public IntentAck? Ack { get; init; }
}

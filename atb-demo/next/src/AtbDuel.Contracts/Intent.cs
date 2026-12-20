namespace AtbDuel.Contracts;

/// <summary>Player intent kinds accepted by the authority runtime (R4.1).</summary>
public enum IntentKind
{
    BeginBattle = 0,
    AdvanceTick = 1,
    SubmitPlan = 2,
    RescheduleTarget = 3,
}

/// <summary>
/// Structured authority-level rejections. Action-level rejections are carried separately in
/// <see cref="IntentAck.ActionReject"/>; never include hidden entity ids or details here.
/// </summary>
public enum AuthorityRejectCode
{
    VersionMismatch = 0,
    MalformedIntent = 1,
    UnknownIntent = 2,
    SeatNotBound = 3,
    NotAuthorized = 4,
    SessionClosed = 5,
    SessionPaused = 6,
    StaleRevision = 7,
    DuplicateConflict = 8,
    WrongPhase = 9,
    AlreadyStarted = 10,
    NoPendingActor = 11,
    NotYourTurn = 12,
    ActionWindowOpen = 13,
    KernelRejected = 14,
    SessionFaulted = 15,
}

/// <summary>
/// One intent submitted by (or on behalf of) a seat. The authority verifies version,
/// seat authorization, optimistic expected public revision, idempotency key and phase
/// before any state change. All state modifications pass through this envelope path.
/// </summary>
public sealed record IntentEnvelope
{
    public required string IntentId { get; init; }
    public required string ApiVersion { get; init; }
    public required IntentKind Kind { get; init; }
    public required long ExpectedRevision { get; init; }
    public PlayerSide? PlayerSlot { get; init; }
    public ActionPlan? Plan { get; init; }
    public int? UnitId { get; init; }
    public int? NewTarget { get; init; }
}

/// <summary>
/// Result of one processed intent. Identical intent ids are idempotent: a repeat returns the
/// cached acknowledgement with <see cref="Replayed"/> set and executes nothing again.
/// </summary>
public sealed record IntentAck
{
    public required string IntentId { get; init; }
    public required bool Accepted { get; init; }
    public AuthorityRejectCode? Reject { get; init; }
    public ActionReject? ActionReject { get; init; }
    public required long Revision { get; init; }
    public required bool Replayed { get; init; }
}

using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Structured rejections for the owner-private, reversible action draft surface.
/// Rule-level rejections of an actual draft step stay in <see cref="ActionDraftResult.ActionReject"/>.
/// </summary>
public enum ActionDraftRejectCode
{
    SessionNotActive = 0,
    NoPendingActor = 1,
    NotYourTurn = 2,
    DraftNotOpen = 3,
    DraftNotOwned = 4,
    InvalidDepth = 5,
    MalformedStep = 6,
    SeatNotBound = 7,
}

/// <summary>
/// Owner-private projection of an unconfirmed draft branch. It is only returned to the owner
/// seat through an explicit draft call; public views/events/replays never include it.
/// The nested <see cref="View"/> is the tentative branch view (its battle revision is the
/// branch revision); <see cref="BaseRevision"/> is the public authority revision it forked from.
/// </summary>
public sealed record ActionDraftProjection(
    string DraftId,
    PlayerSide Owner,
    int? ActorUnitId,
    long BaseRevision,
    int Depth,
    IReadOnlyList<ActionPlanStep> Steps,
    PlayerView View);

/// <summary>Result of opening, extending, rolling back or abandoning a draft.</summary>
public sealed record ActionDraftResult(
    bool Accepted,
    ActionDraftRejectCode? Reject,
    ActionReject? ActionReject,
    ActionDraftProjection? Draft);

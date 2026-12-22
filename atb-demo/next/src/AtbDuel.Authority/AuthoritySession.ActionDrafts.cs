using AtbDuel.Contracts;
using AtbDuel.Kernel;
using System.Text.Json;
using ActionReject = AtbDuel.Contracts.ActionReject;

namespace AtbDuel.Authority;

public sealed partial class AuthoritySession
{
    private ActionDraftState? _draft;

    /// <summary>
    /// Opens (or returns) the pending actor's private draft. The draft forks the whole authority
    /// from the last confirmed state: ATB kernel, character domains and embedded v3 backends.
    /// Nothing public changes here.
    /// </summary>
    public ActionDraftResult OpenActionDraft(PlayerSide seat)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(seat))
        {
            throw new ArgumentOutOfRangeException(nameof(seat));
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectDraft(ActionDraftRejectCode.SessionNotActive);
        }

        if (!_controllers.ContainsKey(seat))
        {
            return RejectDraft(ActionDraftRejectCode.SeatNotBound);
        }

        if (_match.State.Battle.PendingUnitId is not UnitId pending)
        {
            return RejectDraft(ActionDraftRejectCode.NoPendingActor);
        }

        if (_sides[pending] != (KernelSide)(int)seat)
        {
            return RejectDraft(ActionDraftRejectCode.NotYourTurn);
        }

        if (_draft is not null)
        {
            return _draft.Owner == seat
                ? AcceptedDraft(_draft)
                : RejectDraft(ActionDraftRejectCode.DraftNotOwned);
        }

        var working = RebuildConfirmedState();
        try
        {
            var draft = new ActionDraftState
            {
                DraftId = Guid.NewGuid().ToString("N"),
                Owner = seat,
                ActorUnitId = pending.Value,
                BaseRevision = _publicRevision,
                Steps = [],
                Working = working,
            };
            _draft = draft;
            return AcceptedDraft(draft);
        }
        catch
        {
            working.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Executes one additional real step on the owner's private branch. The whole confirmed
    /// prefix is rebuilt from the authority's accepted-operation log, then the extended plan is
    /// run as a genuine SubmitPlan on the fresh branch (including v3 order execution).
    /// A rejected step leaves the previous draft frame and the public authority untouched.
    /// </summary>
    public ActionDraftResult TryAppendActionDraftStep(PlayerSide seat, string draftId, ActionPlanStep step)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out var found);
        if (reject is not null)
        {
            return RejectDraft(reject.Value);
        }

        var draft = found!;
        if (step is null || string.IsNullOrWhiteSpace(step.ActionId))
        {
            return RejectDraft(ActionDraftRejectCode.MalformedStep, draft);
        }

        var nextSteps = new List<ActionPlanStep>(draft.Steps.Count + 1);
        nextSteps.AddRange(draft.Steps);
        nextSteps.Add(CloneStep(step));
        var outcome = ExecuteDraftSteps(seat, nextSteps);
        if (outcome.Session is null)
        {
            if (outcome.ActionReject is null)
            {
                throw new InvalidOperationException("A draft step was rejected without an action rejection.");
            }

            return new ActionDraftResult(false, null, outcome.ActionReject, BuildDraftProjection(draft));
        }

        var previous = draft.Working;
        draft.Working = outcome.Session;
        draft.Steps = nextSteps;
        previous.Dispose();
        return AcceptedDraft(draft);
    }

    /// <summary>
    /// Rebuilds a fresh branch containing only the first <paramref name="depth"/> draft steps.
    /// Depth zero is the confirmed root. Discarded draft effects are never undone in place;
    /// they cease to exist because the retained branch is executed from the confirmed history.
    /// </summary>
    public ActionDraftResult RollbackActionDraft(PlayerSide seat, string draftId, int depth)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out var found);
        if (reject is not null)
        {
            return RejectDraft(reject.Value);
        }

        var draft = found!;
        if (depth < 0 || depth > draft.Steps.Count)
        {
            return RejectDraft(ActionDraftRejectCode.InvalidDepth, draft);
        }

        if (depth == draft.Steps.Count)
        {
            return AcceptedDraft(draft);
        }

        var prefix = draft.Steps.Take(depth).Select(CloneStep).ToList();
        var outcome = ExecuteDraftSteps(seat, prefix);
        if (outcome.Session is null)
        {
            throw new InvalidOperationException(
                $"An accepted draft prefix could not be replayed ({outcome.ActionReject?.Code.ToString() ?? "unknown"}).");
        }

        var previous = draft.Working;
        draft.Working = outcome.Session;
        draft.Steps = prefix;
        previous.Dispose();
        return AcceptedDraft(draft);
    }

    /// <summary>Owner-only lookup of the private draft projection. Other seats get null.</summary>
    public ActionDraftProjection? GetActionDraftView(PlayerSide seat, string draftId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_draft is null
            || _draft.Owner != seat
            || !string.Equals(_draft.DraftId, draftId, StringComparison.Ordinal))
        {
            return null;
        }

        return BuildDraftProjection(_draft);
    }

    /// <summary>Discards the owner's draft. The public authority never saw it.</summary>
    public ActionDraftResult CancelActionDraft(PlayerSide seat, string draftId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out _);
        if (reject is not null)
        {
            return RejectDraft(reject.Value);
        }

        InvalidateActionDraft();
        return new ActionDraftResult(true, null, null, null);
    }

    /// <summary>
    /// Atomically confirms the current draft through the normal public SubmitPlan path. On any
    /// rejection (for example a stale expected revision) the draft remains open and unchanged.
    /// A null <paramref name="intentId"/> generates a fresh id; a null revision uses the current
    /// public revision.
    /// </summary>
    public IntentAck ConfirmActionDraft(
        PlayerSide seat,
        string draftId,
        string? intentId = null,
        long? expectedRevision = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out var found);
        if (reject is not null)
        {
            throw new InvalidOperationException($"Action draft cannot be confirmed: {reject.Value}.");
        }

        var draft = found!;
        if (draft.Steps.Count == 0)
        {
            throw new InvalidOperationException("Cannot confirm an empty action draft.");
        }

        var envelope = new IntentEnvelope
        {
            IntentId = intentId ?? "draft-confirm-" + Guid.NewGuid().ToString("N"),
            ApiVersion = AtbDuelApi.Version,
            Kind = IntentKind.SubmitPlan,
            ExpectedRevision = expectedRevision ?? _publicRevision,
            PlayerSlot = seat,
            Plan = new ActionPlan { Steps = draft.Steps.Select(CloneStep).ToArray() },
        };

        // Detach before the public command so OnPublicCommandAccepted does not dispose the
        // draft we are about to promote; restore it if the authority rejects the confirmation.
        _draft = null;
        IntentAck ack;
        try
        {
            ack = SubmitIntent(seat, envelope);
        }
        catch
        {
            if (_draft is null)
            {
                _draft = draft;
            }

            throw;
        }

        if (!ack.Accepted)
        {
            if (ack.Reject == AuthorityRejectCode.SessionFaulted)
            {
                // The canonical command path already invalidated the draft and quarantined the
                // session. Never resurrect a working branch onto a terminal authority.
                draft.Working.Dispose();
                return ack;
            }

            _draft = draft;
            return ack;
        }

        draft.Working.Dispose();
        return ack;
    }

    /// <summary>
    /// Non-mutating draft validation for the transport gateway. A non-active session still
    /// invalidates an existing draft, exactly as a regular draft operation would.
    /// </summary>
    internal ActionDraftRejectCode? PeekActionDraftReject(PlayerSide seat, string draftId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ValidateActionDraft(seat, draftId, out _);
    }

    private ActionDraftRejectCode? ValidateActionDraft(
        PlayerSide seat,
        string draftId,
        out ActionDraftState? found)
    {
        found = _draft;
        if (found is null)
        {
            return ActionDraftRejectCode.DraftNotOpen;
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            InvalidateActionDraft();
            found = null;
            return ActionDraftRejectCode.SessionNotActive;
        }

        if (found.Owner != seat)
        {
            found = null;
            return ActionDraftRejectCode.DraftNotOwned;
        }

        if (!string.Equals(found.DraftId, draftId, StringComparison.Ordinal))
        {
            found = null;
            return ActionDraftRejectCode.DraftNotOpen;
        }

        return null;
    }

    private void InvalidateActionDraft()
    {
        var draft = _draft;
        if (draft is null)
        {
            return;
        }

        _draft = null;
        draft.Working.Dispose();
    }

    private ActionDraftResult RejectDraft(ActionDraftRejectCode code, ActionDraftState? draft = null)
        => new(false, code, null, draft is null ? null : BuildDraftProjection(draft));

    private ActionDraftResult AcceptedDraft(ActionDraftState draft)
        => new(true, null, null, BuildDraftProjection(draft));

    private ActionDraftProjection BuildDraftProjection(ActionDraftState draft)
        => new(
            draft.DraftId,
            draft.Owner,
            draft.ActorUnitId,
            draft.BaseRevision,
            draft.Steps.Count,
            draft.Steps.Select(CloneStep).ToArray(),
            draft.Working.GetView(SeatViewer(draft.Owner)));

    /// <summary>
    /// Builds an unobserved authority at the current confirmed state by replaying the accepted
    /// public operation log onto a fresh composition. Controller bindings are not game state,
    /// so each seat the real authority admits is bound to an inert local controller here.
    /// </summary>
    private AuthoritySession RebuildConfirmedState()
    {
        var root = new AuthoritySession(_setup);
        try
        {
            foreach (var seat in _controllers.Keys.ToArray())
            {
                root.BindController(seat, new LocalHumanController());
            }

            foreach (var operation in _history)
            {
                operation(root);
            }

            if (!string.Equals(
                    CaptureConfirmedFingerprint(),
                    root.CaptureConfirmedFingerprint(),
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Confirmed-state history replay diverged from the live authority; " +
                    "an accepted state change was not recorded for rollback.");
            }

            return root;
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Captures the deterministic, authority-owned state that a confirmed-state replay must
    /// reproduce. Controller bindings and private drafts are deliberately absent: neither is
    /// confirmed game state. This is a fail-closed integrity check, not a way to repair a
    /// missing history entry.
    /// </summary>
    private string CaptureConfirmedFingerprint()
        => JsonSerializer.Serialize(new
        {
            Revision = _publicRevision,
            _status,
            GlobalTick = _globalTick,
            ReplayDigest = ExportReplayDigest(),
            Player0 = ExportProjectedReplay(ViewerScope.Player0),
            Player1 = ExportProjectedReplay(ViewerScope.Player1),
            Spectator = ExportProjectedReplay(ViewerScope.Spectator),
        });

    private (AuthoritySession? Session, ActionReject? ActionReject) ExecuteDraftSteps(
        PlayerSide seat,
        IReadOnlyList<ActionPlanStep> steps)
    {
        var candidate = RebuildConfirmedState();
        try
        {
            if (steps.Count == 0)
            {
                return (candidate, null);
            }

            var envelope = new IntentEnvelope
            {
                IntentId = "draft-step-" + Guid.NewGuid().ToString("N"),
                ApiVersion = AtbDuelApi.Version,
                Kind = IntentKind.SubmitPlan,
                ExpectedRevision = candidate.Revision,
                PlayerSlot = seat,
                Plan = new ActionPlan { Steps = steps.Select(CloneStep).ToArray() },
            };
            var ack = candidate.SubmitIntent(seat, envelope);
            if (ack.Accepted)
            {
                return (candidate, null);
            }

            var actionReject = ack.ActionReject;
            candidate.Dispose();
            if (actionReject is not null)
            {
                return (null, actionReject);
            }

            throw new InvalidOperationException(
                $"Draft branch could not be executed against the confirmed root ({ack.Reject}).");
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    private static ActionPlanStep CloneStep(ActionPlanStep step)
        => new()
        {
            ActionId = step.ActionId,
            TargetUnitId = step.TargetUnitId,
            OptionId = step.OptionId,
            OptionVersion = step.OptionVersion,
        };

    private static IntentEnvelope CloneEnvelope(IntentEnvelope envelope)
        => new()
        {
            IntentId = envelope.IntentId,
            ApiVersion = envelope.ApiVersion,
            Kind = envelope.Kind,
            ExpectedRevision = envelope.ExpectedRevision,
            PlayerSlot = envelope.PlayerSlot,
            UnitId = envelope.UnitId,
            NewTarget = envelope.NewTarget,
            Plan = envelope.Plan is null
                ? null
                : new ActionPlan { Steps = envelope.Plan.Steps.Select(CloneStep).ToArray() },
        };

    private sealed class ActionDraftState
    {
        public required string DraftId { get; init; }
        public required PlayerSide Owner { get; init; }
        public required int ActorUnitId { get; init; }
        public required long BaseRevision { get; init; }
        public required List<ActionPlanStep> Steps { get; set; }
        public required AuthoritySession Working { get; set; }
    }
}

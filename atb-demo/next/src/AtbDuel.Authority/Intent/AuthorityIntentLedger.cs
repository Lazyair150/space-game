using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

public enum IntentReplayLookup
{
    New = 0,
    Replayed = 1,
    DuplicateConflict = 2,
}

/// <summary>
/// Owns the accepted-intent deduplication keys, per-seat fingerprints and deterministic
/// replay log. Intent ids are unique within one seat's command stream, never across seats.
/// Replay operations are executed against an authority branch by <see cref="ReplayOnto"/>;
/// no other component records accepted state mutations for rollback.
/// </summary>
internal sealed class AuthorityIntentLedger
{
    private readonly Dictionary<string, IntentAck> _processedIntents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _intentFingerprints = new(StringComparer.Ordinal);
    private readonly List<Action<AuthoritySession>> _history = [];

    public IntentReplayLookup TryResolve(
        PlayerSide seat,
        IntentEnvelope envelope,
        string fingerprint,
        out IntentAck? prior)
    {
        var intentKey = SeatIntentKey(seat, envelope.IntentId);
        if (!_processedIntents.TryGetValue(intentKey, out prior))
        {
            return IntentReplayLookup.New;
        }

        if (!_intentFingerprints.TryGetValue(intentKey, out var oldFingerprint)
            || !string.Equals(oldFingerprint, fingerprint, StringComparison.Ordinal))
        {
            return IntentReplayLookup.DuplicateConflict;
        }

        return IntentReplayLookup.Replayed;
    }

    /// <summary>
    /// Caches the acknowledgement for idempotent replay of the same seat+intent id, including
    /// rejections. Only accepted intents append a replay operation to the confirmed log.
    /// </summary>
    public void Record(
        PlayerSide seat,
        IntentEnvelope envelope,
        IntentAck ack,
        Action<AuthoritySession>? replayOperation = null)
    {
        var intentKey = SeatIntentKey(seat, envelope.IntentId);
        _processedIntents[intentKey] = ack;
        _intentFingerprints[intentKey] = Fingerprint(envelope);
        if (replayOperation is not null)
        {
            _history.Add(replayOperation);
        }
    }

    /// <summary>
    /// Records a host-level configuration/admin operation for confirmed-state rebuild. It is
    /// not an intent and has no dedup key, but it is part of the deterministic command stream.
    /// </summary>
    public void RecordReplay(Action<AuthoritySession> operation) => _history.Add(operation);

    public void ReplayOnto(AuthoritySession root)
    {
        foreach (var operation in _history)
        {
            operation(root);
        }
    }

    /// <summary>
    /// Produces a deterministic match-local operation identity. Intent ids are seat-scoped,
    /// so the seat is part of the root identity and cannot collide with the other command stream.
    /// </summary>
    public static OperationId CreateOperationId(PlayerSide seat, string intentId)
    {
        if (string.IsNullOrWhiteSpace(intentId))
            throw new ArgumentException("Intent id is required.", nameof(intentId));
        return new OperationId($"intent:{(int)seat}:{intentId}");
    }

    public static string Fingerprint(IntentEnvelope envelope)
    {
        var steps = envelope.Plan is null || envelope.Plan.Steps is null
            ? "-"
            : string.Join(
                ";",
                envelope.Plan.Steps.Select(s => s is null
                    ? "<null>"
                    : $"{s.ActionId},{s.TargetUnitId?.ToString() ?? "-"},{s.OptionId?.ToString() ?? "-"},{s.OptionVersion ?? "-"},{s.SkillInstanceId ?? "-"},{s.SkillOrderPlanId ?? "-"}"));
        return string.Join(
            "|",
            envelope.ApiVersion,
            envelope.Kind,
            envelope.ExpectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            envelope.PlayerSlot?.ToString() ?? "-",
            envelope.UnitId?.ToString() ?? "-",
            envelope.NewTarget?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            steps);
    }

    public static IntentEnvelope CloneEnvelope(IntentEnvelope envelope)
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

    public static ActionPlanStep CloneStep(ActionPlanStep step)
        => new()
        {
            ActionId = step.ActionId,
            TargetUnitId = step.TargetUnitId,
            OptionId = step.OptionId,
            OptionVersion = step.OptionVersion,
            SkillInstanceId = step.SkillInstanceId,
            SkillOrderPlanId = step.SkillOrderPlanId,
        };

    private static string SeatIntentKey(PlayerSide seat, string intentId)
        => ((int)seat).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + intentId;
}

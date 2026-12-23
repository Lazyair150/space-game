namespace AtbDuel.Kernel;

/// <summary>
/// Read-only, value-shaped view of one unit's public parameters at a point in a hypothetical
/// trail. No mutable references escape: the weapon is identified by its profile id and reveal
/// bit, never by the live <see cref="WeaponState"/>. Stable ids, never list indexes.
/// </summary>
internal sealed record SimulationUnitSnapshot(
    UnitId Id,
    KernelSide Side,
    int Cell,
    int Hp,
    int MaxHp,
    bool Dead,
    bool Acted,
    int Progress,
    int TickTarget,
    string? CurrentWeaponId,
    bool CurrentRevealed,
    string? ReserveWeaponId,
    bool ReserveRevealed,
    int? CurrentWeaponInstanceOrdinal = null,
    string PositionId = "");

/// <summary>Immutable snapshot of the public battle parameters after one simulated step.</summary>
internal sealed record SimulationPositionSnapshot(string Id, KernelSide Side, int Slot, int Cell, UnitId? OccupantUnitId, IReadOnlyList<string> AdjacentPositionIds);

internal sealed record SimulationSnapshot(
    KernelPhase Phase,
    int Round,
    int WorldTick,
    UnitId? PendingUnitId,
    IReadOnlyList<SimulationUnitSnapshot> Units,
    IReadOnlyList<SimulationPositionSnapshot> Positions)
{
    public static SimulationSnapshot Capture(MatchState state)
    {
        var battle = state.Battle;
        var units = battle.Units
            .OrderBy(u => u.Id)
            .Select(u => new SimulationUnitSnapshot(
                u.Id,
                u.Side,
                battle.PositionFor(u.Id)?.Cell ?? u.Cell,
                u.Hp,
                u.MaxHp,
                state.Facts.Query(StateSubjects.Unit(u.Id)).Dead,
                u.Acted,
                u.Progress,
                u.TickTarget,
                u.Current?.Profile.Id,
                u.Current?.Revealed ?? false,
                u.Reserve?.Profile.Id,
                u.Reserve?.Revealed ?? false,
                u.Current?.InstanceId.Ordinal,
                u.PositionId))
            .ToArray();
        var positions = battle.Positions.OrderBy(position => position.Cell)
            .Select(position => new SimulationPositionSnapshot(position.Id, position.Side, position.Slot, position.Cell,
                position.OccupantUnitId, position.AdjacentPositionIds.ToArray())).ToArray();
        return new SimulationSnapshot(battle.Phase, battle.Round, battle.WorldTick, battle.PendingUnitId, units, positions);
    }
}

/// <summary>
/// One simulated step: the same reject/effects fields as <see cref="ActionStepPreview"/> plus
/// the AFTER snapshot. A rejected step carries its reject code but its AFTER equals the
/// previous frame's — legality failure never advances the hypothetical state.
/// </summary>
internal sealed record SimulationFrame(
    int StepIndex,
    string ActionId,
    ActionLockSlot? LockSlot,
    ActionReject? Reject,
    IReadOnlyList<PreviewEffect> Effects,
    SimulationSnapshot After);

/// <summary>Pure trace result: the projected steps and their per-step frames from ONE Simulate.</summary>
internal sealed record SimulationTrace(
    IReadOnlyList<ActionStepPreview> Steps,
    IReadOnlyList<SimulationFrame> Frames,
    MatchState AfterState);

/// <summary>
/// G3 interactive simulation base (kernel-internal, owner-private by construction — it never
/// enters any public projection). A trail is an immutable function of (root state, actor,
/// accepted step prefix): every Advance/Rollback rebuilds a fresh session by replaying the prefix
/// on the SAME G2 Simulate. Rejected appends expose a rejection frame without extending the prefix.
///
/// No UI, no public contract, no version bump: the host can later map <see cref="Frames"/> and
/// <see cref="Snapshot"/> into an owner-only readout in a separate ADR.
/// </summary>
internal sealed class SimulationSession
{
    private readonly MatchState _root;
    private readonly UnitId _actorId;
    private readonly ActionPipeline _pipeline;
    private readonly PlanStep[] _steps;

    private SimulationSession(
        MatchState root,
        ActionPipeline pipeline,
        UnitId actorId,
        PlanStep[] steps,
        IReadOnlyList<SimulationFrame>? frameOverride = null,
        MatchState? afterStateOverride = null)
    {
        _root = root;           // already an isolated clone; immutable by convention
        _pipeline = pipeline;
        _actorId = actorId;
        _steps = steps;

        var trace = pipeline.SimulateTrace(_root, actorId, new KernelPlan(steps));
        Frames = frameOverride ?? trace.Frames;
        var afterState = afterStateOverride ?? trace.AfterState;
        Sources = pipeline.DeriveSources(afterState, actorId);
        Snapshot = Frames.Count > 0
            ? Frames[^1].After
            : SimulationSnapshot.Capture(afterState);
    }

    /// <summary>Open a trail on an isolated clone of the authoritative state for the pending actor.</summary>
    internal static SimulationSession Begin(MatchState state, UnitId actorId, ActionPipeline pipeline)
        => new(state.Clone(), pipeline, actorId, []);

    public UnitId ActorId => _actorId;

    /// <summary>Chosen step prefix (immutable); indexes are positions, never identities.</summary>
    public IReadOnlyList<PlanStep> Steps => _steps;

    public IReadOnlyList<SimulationFrame> Frames { get; }

    /// <summary>Push-registered candidate sources after this trail's accepted step prefix.</summary>
    internal IReadOnlyList<DerivedActionSource> Sources { get; }

    /// <summary>Public-parameter state after the last step (or the root state on an empty trail).</summary>
    public SimulationSnapshot Snapshot { get; }

    /// <summary>Append one step: a NEW session, leaving this one unchanged.</summary>
    public SimulationSession Advance(PlanStep step)
    {
        var next = new PlanStep[_steps.Length + 1];
        Array.Copy(_steps, next, _steps.Length);
        next[^1] = step;
        var candidate = new SimulationSession(_root, _pipeline, _actorId, next);
        if (candidate.Frames.Count > 0 && candidate.Frames[^1].Reject is not null)
        {
            // Keep the accepted prefix and its post-state, but expose the rejected attempted
            // frame as the latest result. This lets callers report the exact shared pipeline
            // rejection without appending the failed step to the trail.
            var prefix = _pipeline.SimulateTrace(_root, _actorId, new KernelPlan(_steps));
            var after = prefix.Frames.Count > 0
                ? prefix.Frames[^1].After
                : SimulationSnapshot.Capture(prefix.AfterState);
            var rejected = candidate.Frames[^1] with { After = after };
            return new SimulationSession(_root, _pipeline, _actorId, _steps, [rejected], prefix.AfterState);
        }

        return candidate;
    }

    /// <summary>Truncate the last N steps: a NEW session replayed from the same root.</summary>
    public SimulationSession Rollback(int steps = 1)
    {
        if (steps < 0 || steps > _steps.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(steps));
        }

        var kept = new PlanStep[_steps.Length - steps];
        Array.Copy(_steps, kept, kept.Length);
        return new SimulationSession(_root, _pipeline, _actorId, kept);
    }

    /// <summary>Branch from an earlier depth (0 = root): a NEW session with that prefix.</summary>
    public SimulationSession Branch(int depth)
    {
        if (depth < 0 || depth > _steps.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(depth));
        }

        var kept = new PlanStep[depth];
        Array.Copy(_steps, kept, depth);
        return new SimulationSession(_root, _pipeline, _actorId, kept);
    }
}

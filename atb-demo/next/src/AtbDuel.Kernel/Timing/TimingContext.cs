namespace AtbDuel.Kernel;

internal enum TimingChangeReason
{
    RoundStarted,
    TickAdvanced,
    ActionResolved,
    UnitDied,
    TargetChanged,
    PendingInvalidated,
}

internal enum RoundSettlementStage
{
    TickStopped = 0,
    DefeatCleanup = 1,
    Compaction = 2,
    VictoryResolution = 3,
    NextRoundStart = 4,
}

/// <summary>
/// One kernel event emitted under a command with its deterministic global id and the id of
/// the event that directly caused it (the previous emitted event in the same command).
/// </summary>
internal sealed record PendingKernelEvent(int EventId, int? CauseEventId, KernelEvent Event);

/// <summary>Working context for one command; all changes happen on a cloned state.</summary>
internal sealed class TimingContext
{
    private readonly List<PendingKernelEvent> _pending = [];
    private readonly int _eventIdBase;
    private int? _lastEventId;

    internal TimingContext(
        MatchState state,
        DeterministicRng rng,
        TimingPolicySet policies,
        int eventIdBase = 0,
        OperationId? rootOperationId = null)
    {
        State = state;
        Rng = rng;
        Policies = policies;
        _eventIdBase = eventIdBase;
        RootOperationId = rootOperationId;
    }

    public MatchState State { get; }
    public BattleState Battle => State.Battle;
    public StateFactLedger Facts => State.Facts;
    public DeterministicRng Rng { get; }
    public TimingPolicySet Policies { get; }
    /// <summary>Stable root identity shared by every kernel event emitted for this operation.</summary>
    public OperationId? RootOperationId { get; }
    public IReadOnlyList<PendingKernelEvent> PendingEvents => _pending;
    /// <summary>Global id of the most recently emitted event in this command (fact causal anchor).</summary>
    public int? CurrentEventId => _lastEventId;

    /// <summary>
    /// Emits one event with a deterministic id derived from the command's base id. Ids are
    /// provisional until commit: a rejected command never publishes them or consumes ids.
    /// </summary>
    public int Emit(KernelEvent kernelEvent)
    {
        var eventId = _eventIdBase + _pending.Count;
        _pending.Add(new PendingKernelEvent(eventId, _lastEventId, kernelEvent));
        _lastEventId = eventId;
        return eventId;
    }
}

internal interface ITickParticipantPolicy
{
    bool IsEligible(TimingContext ctx, UnitState unit);
    bool CanEnterPending(TimingContext ctx, UnitState unit);
    bool HasEligible(TimingContext ctx);
}

internal sealed class DefaultTickParticipantPolicy : ITickParticipantPolicy
{
    public bool IsEligible(TimingContext ctx, UnitState unit) =>
        ctx.Facts.Query(StateSubjects.Unit(unit.Id)) is { Exists: true, Dead: false, Frozen: false }
        && !unit.Acted;

    public bool CanEnterPending(TimingContext ctx, UnitState unit) => IsEligible(ctx, unit);

    public bool HasEligible(TimingContext ctx) => ctx.Battle.Units.Any(u => IsEligible(ctx, u));
}

internal interface ITickProgressPolicy
{
    void OnRoundStarted(TimingContext ctx);
    void Advance(TimingContext ctx);
    int ProjectedReadyTick(TimingContext ctx, UnitState unit);
    bool TryReschedule(TimingContext ctx, UnitState unit, int newTarget);
}

internal sealed class DefaultTickProgressPolicy : ITickProgressPolicy
{
    public void OnRoundStarted(TimingContext ctx)
    {
        foreach (var unit in ctx.Battle.Units)
        {
            if (ctx.Facts.Query(StateSubjects.Unit(unit.Id)).Dead)
            {
                continue;
            }

            unit.Acted = false;
            unit.Progress = 0;
            unit.TickTarget = unit.BaseTick + unit.WeaponTickModifier;
        }
    }

    public void Advance(TimingContext ctx)
    {
        foreach (var unit in ctx.Battle.Units)
        {
            if (!ctx.Policies.Participant.IsEligible(ctx, unit))
            {
                continue;
            }

            unit.Progress = Math.Min(unit.Progress + 1, unit.TickTarget);
        }
    }

    public int ProjectedReadyTick(TimingContext ctx, UnitState unit) => unit.TickTarget;

    // Default rules lock the round target; no implicit mid-round reschedule.
    public bool TryReschedule(TimingContext ctx, UnitState unit, int newTarget) => false;
}

internal interface IReadySelectionPolicy
{
    IReadOnlyList<UnitId> GetReady(TimingContext ctx);
    UnitId SelectPending(TimingContext ctx, IReadOnlyList<UnitId> ready);
}

internal sealed class DefaultReadySelectionPolicy : IReadySelectionPolicy
{
    public IReadOnlyList<UnitId> GetReady(TimingContext ctx)
    {
        return ctx.Battle.Units
            .Where(u => ctx.Policies.Participant.IsEligible(ctx, u) && u.Progress >= u.TickTarget)
            .Select(u => u.Id)
            .OrderBy(id => id)
            .ToArray();
    }

    public UnitId SelectPending(TimingContext ctx, IReadOnlyList<UnitId> ready)
    {
        if (ready.Count == 0)
        {
            throw new InvalidOperationException("Cannot select pending unit from an empty ready set.");
        }

        UnitId picked;
        bool randomTie;
        if (ready.Count == 1)
        {
            picked = ready[0];
            randomTie = false;
        }
        else
        {
            var index = ctx.Rng.NextInt(ready.Count);
            picked = ready[index];
            randomTie = true;
            ctx.Emit(new RandomResolved("ReadyTieBreak", ready.Count, index, picked));
        }

        ctx.Emit(new ReadySelected(picked, ready.ToArray(), randomTie));
        return picked;
    }
}

internal interface IActionConsumptionPolicy
{
    void CompleteAction(TimingContext ctx, UnitState actor);
}

internal sealed class DefaultActionConsumptionPolicy : IActionConsumptionPolicy
{
    public void CompleteAction(TimingContext ctx, UnitState actor)
    {
        actor.Acted = true;
        actor.Progress = actor.TickTarget;
    }
}

internal interface IRoundOutcomePolicy
{
    KernelOutcome Resolve(TimingContext ctx);
}

/// <summary>Per-round victory rule (02 §11.3/§11.4): both sides alive continue; one side wins; none draws.</summary>
internal sealed class DefaultRoundOutcomePolicy : IRoundOutcomePolicy
{
    public KernelOutcome Resolve(TimingContext ctx)
    {
        var p0Alive = ctx.Battle.Units.Any(u =>
            u.Side == KernelSide.Player0 && !ctx.Facts.Query(StateSubjects.Unit(u.Id)).Dead);
        var p1Alive = ctx.Battle.Units.Any(u =>
            u.Side == KernelSide.Player1 && !ctx.Facts.Query(StateSubjects.Unit(u.Id)).Dead);
        if (p0Alive && p1Alive)
        {
            return KernelOutcome.Ongoing;
        }

        if (!p0Alive && !p1Alive)
        {
            return KernelOutcome.Draw;
        }

        return p0Alive ? KernelOutcome.Player0Win : KernelOutcome.Player1Win;
    }
}

internal sealed class RoundSettlementContext
{
    internal RoundSettlementContext(TimingContext timing, int stopTick)
    {
        Timing = timing;
        StopTick = stopTick;
    }

    public TimingContext Timing { get; }
    public int StopTick { get; }
    public KernelOutcome Outcome { get; set; } = KernelOutcome.Ongoing;
}

internal interface IRoundSettlementHook
{
    RoundSettlementStage Stage { get; }
    int Order { get; }
    void Execute(RoundSettlementContext ctx);
}

internal sealed class TimingPolicySet
{
    private static readonly TimingPolicySet DefaultInstance = new();

    public ITickParticipantPolicy Participant { get; init; } = new DefaultTickParticipantPolicy();
    public ITickProgressPolicy Progress { get; init; } = new DefaultTickProgressPolicy();
    public IReadySelectionPolicy ReadySelection { get; init; } = new DefaultReadySelectionPolicy();
    public IActionConsumptionPolicy Consumption { get; init; } = new DefaultActionConsumptionPolicy();
    public IRoundOutcomePolicy Outcome { get; init; } = new DefaultRoundOutcomePolicy();
    public IReadOnlyList<IRoundSettlementHook> Hooks { get; init; } = [];

    public static TimingPolicySet Default => DefaultInstance;
}

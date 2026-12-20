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

/// <summary>Working context for one command; all changes happen on a cloned state.</summary>
internal sealed class TimingContext
{
    internal TimingContext(MatchState state, DeterministicRng rng, TimingPolicySet policies, List<KernelEvent> events)
    {
        State = state;
        Rng = rng;
        Policies = policies;
        Events = events;
    }

    public MatchState State { get; }
    public BattleState Battle => State.Battle;
    public StateFactLedger Facts => State.Facts;
    public DeterministicRng Rng { get; }
    public TimingPolicySet Policies { get; }
    public List<KernelEvent> Events { get; }

    public void Emit(KernelEvent kernelEvent) => Events.Add(kernelEvent);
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
        !unit.Dead && !unit.Acted && !ctx.Facts.Query(StateSubjects.Unit(unit.Id)).Frozen;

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
            if (unit.Dead)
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
        var p0Alive = ctx.Battle.Units.Any(u => !u.Dead && u.Side == KernelSide.Player0);
        var p1Alive = ctx.Battle.Units.Any(u => !u.Dead && u.Side == KernelSide.Player1);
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

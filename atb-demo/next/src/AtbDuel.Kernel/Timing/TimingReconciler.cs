namespace AtbDuel.Kernel;

internal sealed class TimingReconciler
{
    private readonly TimingPolicySet _policies;
    private readonly RoundSettlementPipeline _pipeline;
    private readonly BattlefieldLayout _battlefield;

    public TimingReconciler(TimingPolicySet policies, BattlefieldLayout battlefield)
    {
        _policies = policies;
        _battlefield = battlefield ?? throw new ArgumentNullException(nameof(battlefield));
        _pipeline = new RoundSettlementPipeline(policies, StartRound, battlefield);
    }

    /// <summary>Starts a round on the working state; callers reconcile afterwards.</summary>
    public void StartRound(TimingContext ctx)
    {
        var battle = ctx.Battle;
        battle.WorldTick = 0;
        battle.StopTick = null;
        battle.PendingUnitId = null;
        battle.Units.Sort((a, b) => a.Id.CompareTo(b.Id));
        _policies.Progress.OnRoundStarted(ctx);
        var targets = battle.Units
            .OrderBy(u => u.Id)
            .Select(u => new UnitTickView(u.Id, u.TickTarget))
            .ToArray();
        ctx.Emit(new RoundStarted(battle.Round, targets));
    }

    /// <summary>
    /// Single reconciliation entry. Every state change that can affect eligibility,
    /// targets, progress or pending must pass through here.
    /// </summary>
    public void Reconcile(TimingContext ctx, TimingChangeReason reason, bool allowSettlement = true)
    {
        var battle = ctx.Battle;
        if (!battle.PhaseAllows(KernelPhaseCapability.Combat))
        {
            return;
        }

        if (battle.PendingUnitId is UnitId pendingId)
        {
            var pending = battle.Find(pendingId);
            if (pending is null || !_policies.Participant.IsEligible(ctx, pending))
            {
                battle.PendingUnitId = null;
                ctx.Emit(new PendingCancelled(pendingId, reason));
            }
            else
            {
                return;
            }
        }

        if (_policies.Participant.HasEligible(ctx))
        {
            var ready = _policies.ReadySelection.GetReady(ctx);
            if (ready.Count > 0)
            {
                var selected = _policies.ReadySelection.SelectPending(ctx, ready);
                battle.PendingUnitId = selected;
            }

            return;
        }

        if (!allowSettlement)
        {
            return;
        }

        StopTickAndSettleRound(ctx);
    }

    private void StopTickAndSettleRound(TimingContext ctx)
    {
        var battle = ctx.Battle;
        battle.StopTick = battle.WorldTick;
        var nextRoundStarted = _pipeline.Execute(ctx, battle.WorldTick);
        if (nextRoundStarted)
        {
            // New round: select pending once if someone is ready, but never chain another settlement.
            Reconcile(ctx, TimingChangeReason.RoundStarted, allowSettlement: false);
        }
    }

    public int? ComputeHorizon(TimingContext ctx)
    {
        int? horizon = null;
        foreach (var unit in ctx.Battle.Units)
        {
            if (!_policies.Participant.IsEligible(ctx, unit))
            {
                continue;
            }

            var projected = _policies.Progress.ProjectedReadyTick(ctx, unit);
            horizon = horizon is null ? projected : Math.Max(horizon.Value, projected);
        }

        return horizon;
    }
}

internal sealed class RoundSettlementPipeline
{
    private readonly TimingPolicySet _policies;
    private readonly Action<TimingContext> _startRound;
    private readonly BattlefieldLayout _battlefield;

    public RoundSettlementPipeline(TimingPolicySet policies, Action<TimingContext> startRound, BattlefieldLayout battlefield)
    {
        _policies = policies;
        _startRound = startRound;
        _battlefield = battlefield ?? throw new ArgumentNullException(nameof(battlefield));
    }

    /// <summary>Runs the fixed five stages; returns true when a next round was started.</summary>
    public bool Execute(TimingContext ctx, int stopTick)
    {
        var battle = ctx.Battle;
        bool IsDead(UnitState unit) => ctx.Facts.Query(StateSubjects.Unit(unit.Id)).Dead;
        var p0Fallen = battle.Units.Any(u => u.Side == KernelSide.Player0 && IsDead(u));
        var p1Fallen = battle.Units.Any(u => u.Side == KernelSide.Player1 && IsDead(u));
        var settlement = new RoundSettlementContext(ctx, stopTick, p0Fallen, p1Fallen);

        // 1. TickStopped: core fact first, then stage hooks.
        ctx.Emit(new RoundEnded(battle.Round, stopTick));
        RunHooks(RoundSettlementStage.TickStopped, settlement);

        // 2. DefeatCleanup: remove dead units (still occupied space until now).
        var deadIds = battle.Units
            .Where(IsDead)
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .ToArray();
        foreach (var id in deadIds)
        {
            battle.RemoveUnit(id);
            ctx.Emit(new UnitRemoved(id));
        }

        RunHooks(RoundSettlementStage.DefeatCleanup, settlement);

        // 3. Compaction: the injected movement strategy decides how survivors are arranged.
        //    The front-first policy consumes the battlefield concept's home order and cells.
        _policies.Compaction.Compact(ctx, _battlefield);

        RunHooks(RoundSettlementStage.Compaction, settlement);

        // 4. VictoryResolution: outcome policy decides; GameOver terminates the pipeline.
        var outcome = _policies.Outcome.Resolve(settlement);
        if (outcome == KernelOutcome.Ongoing
            && !battle.Units.Any(u => ctx.Facts.Query(StateSubjects.Unit(u.Id)) is
                { Exists: true, Dead: false, Frozen: false }))
        {
            // No unfrozen survivor remains, so no future tick can ever select a pending actor.
            // Terminate as a draw instead of leaving the match stuck in an unplayable round.
            outcome = KernelOutcome.Draw;
        }

        battle.Outcome = outcome;
        settlement.Outcome = outcome;
        var gameOver = outcome != KernelOutcome.Ongoing;
        if (gameOver)
        {
            // The phase graph concept owns where a decided encounter moves; a combat phase must
            // declare an OutcomeDecided transition to a terminal phase.
            if (!battle.PhaseGraph.TryTransition(battle.PhaseId, KernelPhaseTrigger.OutcomeDecided, out var terminalPhase))
            {
                throw new InvalidOperationException(
                    $"Phase graph '{battle.PhaseGraph.Id}' has no {KernelPhaseTrigger.OutcomeDecided} transition from phase '{battle.PhaseId}'.");
            }

            battle.PhaseId = terminalPhase;
            ctx.Emit(new GameEnded(outcome));
        }

        RunHooks(RoundSettlementStage.VictoryResolution, settlement);
        if (gameOver)
        {
            return false;
        }

        // 5. NextRoundStart: increment round, start it, then stage hooks. Caller reconciles once.
        battle.Round++;
        _startRound(ctx);
        RunHooks(RoundSettlementStage.NextRoundStart, settlement);
        return true;
    }

    private void RunHooks(RoundSettlementStage stage, RoundSettlementContext ctx)
    {
        var ordered = _policies.Hooks
            .Select((hook, registrationIndex) => (hook, registrationIndex))
            .Where(x => x.hook.Stage == stage)
            .OrderBy(x => x.hook.Order)
            .ThenBy(x => x.registrationIndex);
        foreach (var (hook, _) in ordered)
        {
            hook.Execute(ctx);
        }
    }
}

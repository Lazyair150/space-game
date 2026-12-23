namespace AtbDuel.Kernel;

internal sealed class TimingReconciler
{
    private readonly TimingPolicySet _policies;
    private readonly RoundSettlementPipeline _pipeline;
    private readonly int _cellsPerSide;

    public TimingReconciler(TimingPolicySet policies, int cellsPerSide = 3)
    {
        if (cellsPerSide <= 0) throw new ArgumentOutOfRangeException(nameof(cellsPerSide));
        _policies = policies;
        _cellsPerSide = cellsPerSide;
        _pipeline = new RoundSettlementPipeline(policies, StartRound, cellsPerSide);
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
        if (battle.Phase != KernelPhase.Battle)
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
    private readonly int _cellsPerSide;

    public RoundSettlementPipeline(TimingPolicySet policies, Action<TimingContext> startRound, int cellsPerSide = 3)
    {
        _policies = policies;
        _startRound = startRound;
        _cellsPerSide = cellsPerSide;
    }

    /// <summary>Runs the fixed five stages; returns true when a next round was started.</summary>
    public bool Execute(TimingContext ctx, int stopTick)
    {
        var battle = ctx.Battle;
        var settlement = new RoundSettlementContext(ctx, stopTick);
        bool IsDead(UnitState unit) => ctx.Facts.Query(StateSubjects.Unit(unit.Id)).Dead;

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

        // 3. Compaction: after dead removal, survivors move toward the enemy and fill the
        //    front cells while preserving relative order (02 §11.3):
        //    player 0 (cells 1-3, enemy direction increasing) -> cells 3, 2, 1 in front-first order;
        //    player 1 (cells 4-6, enemy direction decreasing) -> cells 4, 5, 6 in front-first order.
        foreach (var side in new[] { KernelSide.Player0, KernelSide.Player1 })
        {
            var ordered = side == KernelSide.Player0
                ? battle.Units.Where(u => !IsDead(u) && u.Side == side).OrderByDescending(u => battle.PositionFor(u.Id)!.Slot).ThenBy(u => u.Id).ToList()
                : battle.Units.Where(u => !IsDead(u) && u.Side == side).OrderBy(u => battle.PositionFor(u.Id)!.Slot).ThenBy(u => u.Id).ToList();
            var targets = side == KernelSide.Player0
                ? Enumerable.Range(1, _cellsPerSide).Reverse().ToArray()
                : Enumerable.Range(_cellsPerSide + 1, _cellsPerSide).ToArray();
            var previousCells = ordered.ToDictionary(unit => unit.Id, unit => battle.PositionFor(unit.Id)!.Cell);
            battle.CompactSide(side, ordered, targets.Take(ordered.Count).ToArray());
            foreach (var unit in ordered)
            {
                var fromCell = previousCells[unit.Id];
                var toCell = battle.PositionFor(unit.Id)!.Cell;
                if (fromCell != toCell)
                    ctx.Emit(new UnitAdvanced(unit.Id, fromCell, toCell));
            }
        }

        RunHooks(RoundSettlementStage.Compaction, settlement);

        // 4. VictoryResolution: outcome policy decides; GameOver terminates the pipeline.
        var outcome = _policies.Outcome.Resolve(ctx);
        battle.Outcome = outcome;
        settlement.Outcome = outcome;
        var gameOver = outcome != KernelOutcome.Ongoing;
        if (gameOver)
        {
            battle.Phase = KernelPhase.GameOver;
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

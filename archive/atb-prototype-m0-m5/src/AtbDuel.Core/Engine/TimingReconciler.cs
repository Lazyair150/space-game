using System.Collections.Immutable;
using AtbDuel.Core.Content;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;

namespace AtbDuel.Core.Engine;

internal enum TimingChangeReason
{
    RoundStarted,
    TickAdvanced,
    ActionResolved,
}

internal enum RoundSettlementStage
{
    TickStopped,
    DefeatCleanup,
    Compaction,
    VictoryResolution,
    NextRoundStart,
}

/// <summary>开放点 6：回合结算阶段的扩展处理器；同一阶段按 Order、再按注册顺序执行。</summary>
internal interface IRoundSettlementHook
{
    RoundSettlementStage Stage { get; }

    int Order { get; }

    void Execute(RoundSettlementContext context);
}

internal sealed class RoundSettlementContext
{
    public RoundSettlementContext(TimingContext timing, int stopTick, TimingChangeReason reason)
    {
        Timing = timing;
        StopTick = stopTick;
        Reason = reason;
    }

    public TimingContext Timing { get; }

    public DuelContent Content => Timing.Content;

    public DuelState State => Timing.State;

    public int Revision => Timing.Revision;

    public List<DuelEvent> Events => Timing.Events;

    public int StopTick { get; }

    public TimingChangeReason Reason { get; }

    public void Emit(DuelEvent evt) => Timing.Emit(evt);
}

/// <summary>
/// 固定分阶段回合结算管线：TickStopped → DefeatCleanup → Compaction → VictoryResolution → NextRoundStart。
/// 每阶段先执行核心默认处理器，再按策略顺序执行该阶段钩子；GameOver 时终止，不进入下一回合。
/// </summary>
internal static class RoundSettlementPipeline
{
    public static bool Execute(
        TimingContext timing,
        int stopTick,
        TimingChangeReason reason,
        Action<TimingContext> startRound)
    {
        var context = new RoundSettlementContext(timing, stopTick, reason);
        var state = timing.State;
        var events = timing.Events;
        var revision = timing.Revision;
        var hooks = timing.Policies.SettlementHooks;

        // 1. TickStopped：发出停止事实；回合末触发效果在此后、死亡清理前结算。
        events.Add(new RoundEndedEvent(revision, state.Round));
        RunHooks(hooks, RoundSettlementStage.TickStopped, context);

        // 2. DefeatCleanup：移除本回合已死亡单位。
        var dead = state.Units
            .Where(u => u.Dead)
            .OrderBy(u => u.Id.Value, StringComparer.Ordinal)
            .ToList();
        foreach (var unit in dead)
        {
            events.Add(new UnitRemovedEvent(revision, unit.Id, unit.Cell));
            state.Units.Remove(unit);
        }

        RunHooks(hooks, RoundSettlementStage.DefeatCleanup, context);

        // 3. Compaction：存活者向敌方前移压缩，保持相对顺序。
        var ruleset = timing.Content.Ruleset;
        foreach (var side in new[] { Side.Player0, Side.Player1 })
        {
            var survivors = state.Units
                .Where(u => u.Owner == side && !u.Dead)
                .OrderBy(u => side == Side.Player0 ? -u.Cell : u.Cell)
                .ToList();
            for (var i = 0; i < survivors.Count; i++)
            {
                var targetCell = side == Side.Player0
                    ? ruleset.CellsPerSide - 1 - i
                    : ruleset.CellsPerSide + i;
                var unit = survivors[i];
                if (unit.Cell == targetCell)
                    continue;

                var fromCell = unit.Cell;
                unit.Cell = targetCell;
                events.Add(new UnitAdvancedEvent(revision, unit.Id, fromCell, targetCell));
            }
        }

        RunHooks(hooks, RoundSettlementStage.Compaction, context);

        // 4. VictoryResolution：核心判定胜负/平局/继续；GameOver 则终止管线。
        var alive0 = state.Units.Count(u => u.Owner == Side.Player0 && !u.Dead);
        var alive1 = state.Units.Count(u => u.Owner == Side.Player1 && !u.Dead);
        if (alive0 == 0 || alive1 == 0)
        {
            state.Winner = alive0 == 0 && alive1 == 0
                ? Winner.Draw
                : alive0 == 0 ? Winner.Player1 : Winner.Player0;
            state.Phase = Phase.GameOver;
            state.PendingAction = null;
            events.Add(new GameEndedEvent(revision, state.Winner));
            RunHooks(hooks, RoundSettlementStage.VictoryResolution, context);
            return false;
        }

        RunHooks(hooks, RoundSettlementStage.VictoryResolution, context);

        // 5. NextRoundStart：进入下一回合，重置时间轴并发布 RoundStarted，再执行该阶段钩子。
        state.Round++;
        startRound(timing);
        RunHooks(hooks, RoundSettlementStage.NextRoundStart, context);
        return true;
    }

    private static void RunHooks(
        ImmutableArray<IRoundSettlementHook> hooks,
        RoundSettlementStage stage,
        RoundSettlementContext context)
    {
        foreach (var hook in hooks)
        {
            if (hook.Stage == stage)
                hook.Execute(context);
        }
    }
}

/// <summary>
/// 唯一时间轴收束入口：统一处理 pending 失效、就绪选人、空集合停止 tick 与回合结算，
/// 并在进入下一回合后重新经过收束逻辑（新回合只做选人就绪，避免同一命令内递归结算）。
/// </summary>
internal sealed class TimingReconciler
{
    private readonly DuelContent _content;
    private readonly TimingPolicySet _policies;

    public TimingReconciler(DuelContent content, TimingPolicySet policies)
    {
        _content = content;
        _policies = policies;
    }

    public TimingPolicySet Policies => _policies;

    public TimingContext CreateContext(DuelState state, int revision, List<DuelEvent> events) =>
        new(_content, state, revision, events, _policies);

    public int? ComputeHorizon(TimingContext context)
    {
        int? horizon = null;
        foreach (var unit in context.State.Units)
        {
            if (!_policies.Participant.IsEligible(context, unit))
                continue;

            var projected = _policies.Progress.ProjectedReadyTick(context, unit);
            if (projected is null)
                continue;
            if (horizon is null || projected.Value > horizon.Value)
                horizon = projected;
        }

        return horizon;
    }

    public bool TryRescheduleTarget(TimingContext context, UnitState unit)
    {
        if (!_policies.Progress.TryReschedule(context, unit, out var newTarget))
            return false;
        unit.TickCap = newTarget;
        return true;
    }

    public void StartRound(TimingContext context)
    {
        var state = context.State;
        state.TickCount = 0;
        _policies.Progress.OnRoundStarted(context);

        var caps = ImmutableArray.CreateBuilder<UnitTickCap>();
        foreach (var unit in state.Units.Where(u => !u.Dead))
            caps.Add(new UnitTickCap(unit.Id, unit.TickCap));

        context.Events.Add(new RoundStartedEvent(context.Revision, state.Round, caps.ToImmutable()));
    }

    public void ReconcileTiming(TimingContext context, TimingChangeReason reason) =>
        ReconcileCore(context, reason, allowSettlement: true);

    private void ReconcileCore(TimingContext context, TimingChangeReason reason, bool allowSettlement)
    {
        var state = context.State;
        var participant = _policies.Participant;

        if (state.PendingAction is { } pendingId)
        {
            var pending = state.FindUnit(pendingId);
            if (pending is not null &&
                participant.IsEligible(context, pending) &&
                participant.CanEnterPending(context, pending))
            {
                return;
            }

            state.PendingAction = null;
        }

        if (!participant.HasEligible(context))
        {
            if (allowSettlement)
                StopTickAndSettleRound(context, reason);
            return;
        }

        var ready = _policies.ReadySelection.GetReady(context);
        if (ready.Length == 0)
            return;

        var candidates = ready
            .Where(id =>
            {
                var unit = state.FindUnit(id);
                return unit is not null &&
                       participant.IsEligible(context, unit) &&
                       participant.CanEnterPending(context, unit);
            })
            .ToImmutableArray();
        if (candidates.Length == 0)
            return;

        state.PendingAction = _policies.ReadySelection.SelectPending(context, candidates);
    }

    private void StopTickAndSettleRound(TimingContext context, TimingChangeReason reason)
    {
        var state = context.State;
        var stopTick = state.TickCount;
        var startedNextRound = RoundSettlementPipeline.Execute(context, stopTick, reason, StartRound);
        if (!startedNextRound)
            return;

        var nextContext = CreateContext(state, context.Revision, context.Events);
        ReconcileCore(nextContext, TimingChangeReason.RoundStarted, allowSettlement: false);
    }
}

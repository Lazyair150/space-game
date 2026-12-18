using System.Collections.Immutable;
using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Engine;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

public sealed class TimingBaseTests
{
    private static readonly UnitId AId = new("a");
    private static readonly UnitId BId = new("b");
    private static readonly UnitId CId = new("c");

    [Fact]
    public void DefaultHorizonIsDerivedFromCurrentEligibleUnits()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 1)
            .Unit("a", Side.Player0, "c05", 2, "w15") // base 8 - 2 = 6
            .Unit("b", Side.Player1, "c06", 3, "w03") // base 7 + 0 = 7
            .Unit("c", Side.Player1, "c01", 4, "w07") // base 10 + 2 = 12
            .Build();

        Assert.Equal(6, match.State.FindUnit(AId)!.TickCap);
        Assert.Equal(7, match.State.FindUnit(BId)!.TickCap);
        Assert.Equal(12, match.State.FindUnit(CId)!.TickCap);
        Assert.Equal(12, match.CurrentHorizon);

        match.State.FindUnit(CId)!.Dead = true;
        Assert.Equal(7, match.CurrentHorizon);

        match.State.FindUnit(BId)!.Acted = true;
        Assert.Equal(6, match.CurrentHorizon);

        match.State.FindUnit(AId)!.Acted = true;
        Assert.Null(match.CurrentHorizon);
    }

    [Fact]
    public void DynamicHorizonShrinksAndRoundStopsOnLastActionTick()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 11)
            .Unit("a", Side.Player0, "c05", 2, "w15")
            .Unit("b", Side.Player1, "c06", 4, "w03")
            .Unit("c", Side.Player1, "c01", 3, "w07", hp: 1)
            .Build();

        Assert.Equal(12, match.CurrentHorizon);
        for (var i = 0; i < 6; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());

        Assert.Equal(6, match.State.TickCount);
        Assert.Equal(AId, match.State.PendingAction);

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack(CId)));
        TestSupport.AssertSuccess(result);
        Assert.True(match.State.FindUnit(CId)!.Dead);
        Assert.True(match.State.FindUnit(AId)!.Acted);
        Assert.Null(match.State.PendingAction);
        Assert.Equal(6, match.State.TickCount);
        Assert.Equal(7, match.CurrentHorizon);

        TestSupport.AssertSuccess(match.AdvanceTick());
        Assert.Equal(7, match.State.TickCount);
        Assert.Equal(BId, match.State.PendingAction);

        var lastAction = match.SubmitPlan(Side.Player1, ActionPlan.Empty);
        TestSupport.AssertSuccess(lastAction);
        Assert.Contains(lastAction.Events, e => e is RoundEndedEvent { Round: 1 });
        Assert.Contains(lastAction.Events, e => e is UnitRemovedEvent removed && removed.Unit == CId);
        Assert.Contains(lastAction.Events, e => e is RoundStartedEvent { Round: 2 });
        Assert.DoesNotContain(lastAction.Events, e => e is TickAdvancedEvent);
        Assert.Equal(2, match.State.Round);
        Assert.Equal(0, match.State.TickCount);
        Assert.Null(match.State.FindUnit(CId));
    }

    [Fact]
    public void LastEligibleUnitRemovalOrActionStopsTimelineWithoutEmptyTicks()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 12)
            .Unit("a", Side.Player0, "c05", 2, "w15")
            .Unit("b", Side.Player1, "c06", 3, "w03", hp: 1)
            .Build();

        for (var i = 0; i < 6; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());

        Assert.Equal(6, match.State.TickCount);
        Assert.Equal(AId, match.State.PendingAction);

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack(BId)));
        TestSupport.AssertSuccess(result);

        Assert.Equal(Phase.GameOver, match.State.Phase);
        Assert.Equal(Winner.Player0, match.State.Winner);
        Assert.Equal(6, match.State.TickCount);
        Assert.Null(match.State.PendingAction);
        Assert.Contains(result.Events, e => e is RoundEndedEvent { Round: 1 });
        Assert.Contains(result.Events, e => e is UnitRemovedEvent removed && removed.Unit == BId);
        Assert.Contains(result.Events, e => e is GameEndedEvent ended && ended.Winner == Winner.Player0);
        Assert.DoesNotContain(result.Events, e => e is RoundStartedEvent);
        Assert.DoesNotContain(result.Events, e => e is TickAdvancedEvent);
        TestSupport.AssertFailure(match.AdvanceTick(), DuelErrorCode.InvalidPhase);
    }

    [Fact]
    public void CustomParticipantPolicyDefinesTimelineMembershipAndSettlementTiming()
    {
        var policies = new TimingPolicySet(participant: new WoundedSkippedParticipantPolicy());
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 13)
            .Unit("a", Side.Player0, "c05", 2, "w15")
            .Unit("b", Side.Player1, "c06", 3, "w03", hp: 1)
            .Unit("c", Side.Player1, "c01", 4, "w07", hp: 1)
            .Build(policies);

        Assert.Equal(6, match.CurrentHorizon);
        for (var i = 0; i < 6; i++)
        {
            var tick = match.AdvanceTick();
            TestSupport.AssertSuccess(tick);
            var advanced = Assert.IsType<TickAdvancedEvent>(tick.Events[0]);
            Assert.Equal(new[] { AId }, advanced.Progress.Select(p => p.UnitId).ToArray());
        }

        Assert.Equal(AId, match.State.PendingAction);
        Assert.Equal(0, match.State.FindUnit(BId)!.Progress);
        Assert.Equal(0, match.State.FindUnit(CId)!.Progress);

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack(BId)));
        TestSupport.AssertSuccess(result);
        Assert.Contains(result.Events, e => e is RoundEndedEvent { Round: 1 });
        Assert.Contains(result.Events, e => e is RoundStartedEvent { Round: 2 });
        Assert.Equal(2, match.State.Round);
        Assert.Equal(0, match.State.TickCount);
        Assert.NotNull(match.State.FindUnit(CId));
        Assert.Null(match.State.PendingAction);
    }

    [Fact]
    public void CustomReadySelectionControlsSameTickQueueWithoutConsumingRandom()
    {
        var policies = new TimingPolicySet(readySelection: new PreferLastReadyPolicy());
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 3)
            .Unit("a", Side.Player0, "c06", 2, "w05") // cap 4
            .Unit("b", Side.Player1, "c06", 3, "w05") // cap 4
            .Build(policies);

        var rngBefore = match.State.Rng.State;
        CoreResult fourth = CoreResult.Fail(DuelErrorCode.InvalidPhase);
        for (var i = 0; i < 4; i++)
        {
            fourth = match.AdvanceTick();
            TestSupport.AssertSuccess(fourth);
        }

        Assert.Equal(4, match.State.TickCount);
        Assert.Equal(BId, match.State.PendingAction);
        Assert.Equal(rngBefore, match.State.Rng.State);
        Assert.DoesNotContain(fourth.Events, e => e is RandomResolvedEvent);
        var ready = Assert.IsType<ReadySelectedEvent>(fourth.Events[1]);
        Assert.Equal(BId, ready.Unit);
        Assert.False(ready.RandomTieBreak);
        Assert.Equal(new[] { AId, BId }, ready.ReadyUnits);

        var afterB = match.SubmitPlan(Side.Player1, ActionPlan.Empty);
        TestSupport.AssertSuccess(afterB);
        Assert.Equal(4, match.State.TickCount);
        Assert.Equal(AId, match.State.PendingAction);
        Assert.Equal(rngBefore, match.State.Rng.State);
        var nextReady = Assert.IsType<ReadySelectedEvent>(afterB.Events[^1]);
        Assert.Equal(AId, nextReady.Unit);
        Assert.False(nextReady.RandomTieBreak);
        Assert.Equal(new[] { AId }, nextReady.ReadyUnits);

        var afterA = match.SubmitPlan(Side.Player0, ActionPlan.Empty);
        TestSupport.AssertSuccess(afterA);
        Assert.Equal(2, match.State.Round);
        Assert.Contains(afterA.Events, e => e is RoundStartedEvent { Round: 2 });
    }

    [Fact]
    public void ReconcileCancelsPendingWhenActorBecomesIneligible()
    {
        var policies = new TimingPolicySet(participant: new WoundedSkippedParticipantPolicy());
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 14)
            .Unit("a", Side.Player0, "c06", 2, "w05", progress: 4)
            .Unit("b", Side.Player1, "c06", 3, "w05", progress: 4)
            .Pending("a")
            .Build(policies);

        // 模拟外部效果使待指派单位失去资格（例如失能）。
        match.State.FindUnit(AId)!.Hp = 1;
        var events = new List<DuelEvent>();
        var context = match.Timing.CreateContext(match.State, match.State.Revision, events);
        match.Timing.ReconcileTiming(context, TimingChangeReason.ActionResolved);

        Assert.Equal(BId, match.State.PendingAction);
        Assert.DoesNotContain(events, e => e is RandomResolvedEvent);
        var ready = Assert.IsType<ReadySelectedEvent>(Assert.Single(events));
        Assert.Equal(BId, ready.Unit);
        Assert.Equal(new[] { BId }, ready.ReadyUnits);
        Assert.False(ready.RandomTieBreak);

        // 若失效导致可 tick 集合为空，则立即在当前时刻停止并进入结算。
        match.State.FindUnit(BId)!.Hp = 1;
        var settleEvents = new List<DuelEvent>();
        var settleContext = match.Timing.CreateContext(match.State, match.State.Revision, settleEvents);
        match.Timing.ReconcileTiming(settleContext, TimingChangeReason.ActionResolved);
        Assert.Null(match.State.PendingAction);
        Assert.Contains(settleEvents, e => e is RoundEndedEvent { Round: 1 });
        Assert.Contains(settleEvents, e => e is RoundStartedEvent { Round: 2 });
        Assert.DoesNotContain(settleEvents, e => e is GameEndedEvent);
        Assert.Equal(2, match.State.Round);
        Assert.Null(match.State.PendingAction);
    }

    [Fact]
    public void CustomConsumptionPolicyAllowsExtraActionWithinSameRound()
    {
        var policies = new TimingPolicySet(consumption: new ResetProgressConsumptionPolicy());
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 15)
            .Unit("a", Side.Player0, "c05", 2, "w15") // cap 6
            .Unit("b", Side.Player1, "c01", 3, "w01") // base 10 + 3 = 13
            .Build(policies);

        for (var i = 0; i < 6; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());
        Assert.Equal(AId, match.State.PendingAction);

        var firstAction = match.SubmitPlan(Side.Player0, ActionPlan.Empty);
        TestSupport.AssertSuccess(firstAction);
        Assert.DoesNotContain(firstAction.Events, e => e is RoundEndedEvent);
        Assert.False(match.State.FindUnit(AId)!.Acted);
        Assert.Equal(0, match.State.FindUnit(AId)!.Progress);
        Assert.Null(match.State.PendingAction);
        Assert.Equal(1, match.State.Round);

        for (var i = 0; i < 6; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());

        Assert.Equal(12, match.State.TickCount);
        Assert.Equal(1, match.State.Round);
        Assert.Equal(AId, match.State.PendingAction);
        Assert.Equal(12, match.State.FindUnit(BId)!.Progress);
    }

    [Fact]
    public void RoundSettlementPipelineRunsFixedStagesAndSkipsNextRoundOnGameOver()
    {
        var log = new List<string>();
        var hooks = new IRoundSettlementHook[]
        {
            new RecordingHook(RoundSettlementStage.NextRoundStart, 0, _ => log.Add("NextRoundStart")),
            new RecordingHook(
                RoundSettlementStage.VictoryResolution,
                0,
                c => log.Add($"VictoryResolution:{c.State.Phase}:{c.State.Winner}")),
            new RecordingHook(
                RoundSettlementStage.Compaction,
                0,
                c => log.Add($"Compaction:aCell={c.State.FindUnit(AId)!.Cell}")),
            new RecordingHook(RoundSettlementStage.TickStopped, 20, _ => log.Add("TickStopped#20")),
            new RecordingHook(
                RoundSettlementStage.DefeatCleanup,
                0,
                c => log.Add($"DefeatCleanup:dead={c.State.Units.Count(u => u.Dead)}:units={c.State.Units.Count}")),
            new RecordingHook(
                RoundSettlementStage.TickStopped,
                10,
                c => log.Add($"TickStopped#10:dead={c.State.Units.Count(u => u.Dead)}:ended={c.Events.OfType<RoundEndedEvent>().Any()}")),
        };
        var policies = new TimingPolicySet(settlementHooks: hooks);
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 16)
            .Unit("a", Side.Player0, "c05", 2, "w15")
            .Unit("b", Side.Player1, "c06", 3, "w03", hp: 1)
            .Build(policies);

        for (var i = 0; i < 6; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());
        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack(BId)));
        TestSupport.AssertSuccess(result);

        Assert.Equal(new[]
        {
            "TickStopped#10:dead=1:ended=True",
            "TickStopped#20",
            "DefeatCleanup:dead=0:units=1",
            "Compaction:aCell=2",
            "VictoryResolution:GameOver:Player0",
        }, log);
        Assert.Contains(result.Events, e => e is GameEndedEvent);
        Assert.DoesNotContain(result.Events, e => e is RoundStartedEvent);

        var eventList = result.Events.ToList();
        var roundEnded = eventList.FindIndex(e => e is RoundEndedEvent);
        var removed = eventList.FindIndex(e => e is UnitRemovedEvent);
        var gameEnded = eventList.FindIndex(e => e is GameEndedEvent);
        Assert.True(roundEnded >= 0 && roundEnded < removed && removed < gameEnded);
    }

    [Fact]
    public void TickStoppedHookCanKillBeforeCleanupAndNextRoundStartSeesResetState()
    {
        var log = new List<string>();
        var hooks = new IRoundSettlementHook[]
        {
            new RecordingHook(RoundSettlementStage.TickStopped, 0, c =>
            {
                var cUnit = c.State.FindUnit(CId)!;
                log.Add($"TickStopped:cAlive={!cUnit.Dead}:ended={c.Events.OfType<RoundEndedEvent>().Any()}:tick={c.StopTick}:reason={c.Reason}");
                cUnit.Hp = 0;
                cUnit.Dead = true;
            }),
            new RecordingHook(
                RoundSettlementStage.DefeatCleanup,
                0,
                c => log.Add($"DefeatCleanup:units={string.Join(",", c.State.Units.Select(u => u.Id.Value))}")),
            new RecordingHook(
                RoundSettlementStage.NextRoundStart,
                0,
                c => log.Add($"NextRoundStart:round={c.State.Round}:tick={c.State.TickCount}:reset={c.State.Units.All(u => !u.Acted && u.Progress == 0)}:started={c.Events.OfType<RoundStartedEvent>().Any(e => e.Round == 2)}")),
        };
        var policies = new TimingPolicySet(settlementHooks: hooks);
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 17)
            .Unit("a", Side.Player0, "c06", 2, "w05") // cap 4
            .Unit("b", Side.Player1, "c06", 4, "w03") // cap 7
            .Unit("c", Side.Player1, "c06", 3, "w03") // cap 7
            .Build(policies);

        for (var i = 0; i < 4; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());

        Assert.Equal(AId, match.State.PendingAction);
        TestSupport.AssertSuccess(match.SubmitPlan(Side.Player0, ActionPlan.Empty));

        for (var i = 0; i < 3; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());
        Assert.Equal(7, match.State.TickCount);
        Assert.NotNull(match.State.PendingAction);

        TestSupport.AssertSuccess(match.SubmitPlan(Side.Player1, ActionPlan.Empty));
        Assert.NotNull(match.State.PendingAction);
        Assert.Equal(7, match.State.TickCount);

        var lastAction = match.SubmitPlan(Side.Player1, ActionPlan.Empty);
        TestSupport.AssertSuccess(lastAction);

        Assert.Equal(new[]
        {
            "TickStopped:cAlive=True:ended=True:tick=7:reason=ActionResolved",
            "DefeatCleanup:units=a,b",
            "NextRoundStart:round=2:tick=0:reset=True:started=True",
        }, log);
        Assert.Equal(2, match.State.Round);
        Assert.Equal(0, match.State.TickCount);
        Assert.Null(match.State.FindUnit(CId));
        Assert.Contains(lastAction.Events, e => e is RoundEndedEvent { Round: 1 });
        Assert.Contains(lastAction.Events, e => e is UnitRemovedEvent removed && removed.Unit == CId);
        Assert.Contains(lastAction.Events, e => e is RoundStartedEvent { Round: 2 });
        Assert.DoesNotContain(lastAction.Events, e => e is GameEndedEvent);
    }

    [Fact]
    public void DefaultProgressPolicyExposesLockedTargetAndRejectsImplicitReschedule()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 18)
            .Unit("a", Side.Player0, "c05", 2, "w15") // 8 - 2 = 6
            .Build();
        var unit = match.State.FindUnit(AId)!;
        var events = new List<DuelEvent>();
        var context = match.Timing.CreateContext(match.State, match.State.Revision, events);
        var progress = match.Timing.Policies.Progress;

        Assert.Equal(6, progress.ResolveTarget(context, unit));
        Assert.Equal(6, progress.ProjectedReadyTick(context, unit));
        Assert.False(progress.TryReschedule(context, unit, out var newTarget));
        Assert.Equal(6, newTarget);
    }

    private sealed class WoundedSkippedParticipantPolicy : DefaultTickParticipantPolicy
    {
        public override bool IsEligible(TimingContext context, UnitState unit) =>
            base.IsEligible(context, unit) && unit.Hp > 1;
    }

    private sealed class PreferLastReadyPolicy : DefaultReadySelectionPolicy
    {
        public override UnitId SelectPending(TimingContext context, IReadOnlyList<UnitId> ready)
        {
            var chosen = ready[^1];
            context.Events.Add(new ReadySelectedEvent(context.Revision, chosen, ready.ToImmutableArray(), false));
            return chosen;
        }
    }

    private sealed class ResetProgressConsumptionPolicy : DefaultActionConsumptionPolicy
    {
        public override void CompleteAction(TimingContext context, UnitState actor, ActionPlan plan)
        {
            actor.Acted = false;
            actor.Progress = 0;
        }
    }

    private sealed class RecordingHook : IRoundSettlementHook
    {
        private readonly Action<RoundSettlementContext> _onExecute;

        public RecordingHook(RoundSettlementStage stage, int order, Action<RoundSettlementContext> onExecute)
        {
            Stage = stage;
            Order = order;
            _onExecute = onExecute;
        }

        public RoundSettlementStage Stage { get; }

        public int Order { get; }

        public void Execute(RoundSettlementContext context) => _onExecute(context);
    }
}

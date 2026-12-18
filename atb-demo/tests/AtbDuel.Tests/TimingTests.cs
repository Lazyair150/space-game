using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

public sealed class TimingTests
{
    [Fact]
    public void TickAdvancesCapsAtTickCapPausesAndEndsRoundAfterAllActions()
    {
        // c05: baseTick 8；w05 tick -3 -> cap 5；w03 tick 0 -> cap 8。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 1)
            .Unit("a", Side.Player0, "c05", 2, "w05")
            .Unit("b", Side.Player1, "c05", 3, "w03")
            .Build();

        var aId = new UnitId("a");
        var bId = new UnitId("b");
        Assert.Equal(5, match.State.FindUnit(aId)!.TickCap);
        Assert.Equal(8, match.State.FindUnit(bId)!.TickCap);

        for (var tick = 1; tick <= 4; tick++)
        {
            var result = match.AdvanceTick();
            TestSupport.AssertSuccess(result);
            var advanced = Assert.IsType<TickAdvancedEvent>(Assert.Single(result.Events));
            Assert.Equal(tick, advanced.TickNumber);
            Assert.Equal(tick, match.State.FindUnit(aId)!.Progress);
            Assert.Equal(tick, match.State.FindUnit(bId)!.Progress);
            Assert.Null(match.State.PendingAction);
        }

        var rngBefore = match.State.Rng.State;
        var fifth = match.AdvanceTick();
        TestSupport.AssertSuccess(fifth);
        Assert.Equal(5, match.State.TickCount);
        Assert.Equal(aId, match.State.PendingAction);
        Assert.Equal(rngBefore, match.State.Rng.State);
        var tickEvent = Assert.IsType<TickAdvancedEvent>(fifth.Events[0]);
        Assert.Equal(5, tickEvent.TickNumber);
        var ready = Assert.IsType<ReadySelectedEvent>(fifth.Events[1]);
        Assert.Equal(aId, ready.Unit);
        Assert.False(ready.RandomTieBreak);
        Assert.Equal(new[] { aId }, ready.ReadyUnits);

        TestSupport.AssertFailure(match.AdvanceTick(), DuelErrorCode.InvalidPhase);

        var actA = match.SubmitPlan(Side.Player0, ActionPlan.Empty);
        TestSupport.AssertSuccess(actA);
        Assert.True(match.State.FindUnit(aId)!.Acted);
        Assert.Equal(5, match.State.FindUnit(aId)!.Progress);
        Assert.Null(match.State.PendingAction);
        Assert.Contains(actA.Events, e => e is ActionCommittedEvent);
        Assert.Contains(actA.Events, e => e is ActionEndedEvent);

        for (var tick = 6; tick <= 7; tick++)
        {
            TestSupport.AssertSuccess(match.AdvanceTick());
            Assert.Equal(5, match.State.FindUnit(aId)!.Progress);
            Assert.Equal(tick, match.State.FindUnit(bId)!.Progress);
        }

        var eighth = match.AdvanceTick();
        TestSupport.AssertSuccess(eighth);
        Assert.Equal(bId, match.State.PendingAction);
        Assert.Equal(bId, Assert.IsType<ReadySelectedEvent>(eighth.Events[1]).Unit);

        var actB = match.SubmitPlan(Side.Player1, ActionPlan.Empty);
        TestSupport.AssertSuccess(actB);
        var roundEnded = Assert.IsType<RoundEndedEvent>(actB.Events[2]);
        Assert.Equal(1, roundEnded.Round);
        Assert.Contains(actB.Events, e => e is RoundStartedEvent { Round: 2 });

        Assert.Equal(2, match.State.Round);
        Assert.Equal(0, match.State.TickCount);
        Assert.Equal(0, match.State.FindUnit(aId)!.Progress);
        Assert.Equal(0, match.State.FindUnit(bId)!.Progress);
        Assert.False(match.State.FindUnit(aId)!.Acted);
        Assert.False(match.State.FindUnit(bId)!.Acted);
        Assert.Equal(5, match.State.FindUnit(aId)!.TickCap);
        Assert.Equal(8, match.State.FindUnit(bId)!.TickCap);
    }

    [Fact]
    public void SwitchChangesTickCapOnlyFromNextRound()
    {
        // a: c05 baseTick 8 + w04(+2) = 10；w05(-3) 为后备。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 2)
            .Unit("a", Side.Player0, "c05", 2, "w04", reserveWeapon: "w05", progress: 10)
            .Unit("b", Side.Player1, "c05", 3, "w03", progress: 0)
            .Pending("a")
            .Build();

        var aId = new UnitId("a");
        var bId = new UnitId("b");
        Assert.Equal(10, match.State.FindUnit(aId)!.TickCap);

        var switchResult = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.Switch,
            CombatAction.None));
        TestSupport.AssertSuccess(switchResult);
        var switched = Assert.Single(switchResult.Events.OfType<WeaponSwitchedEvent>());
        Assert.Equal(new WeaponDefId("w05"), switched.NewCurrentDef);

        var a = match.State.FindUnit(aId)!;
        Assert.Equal(new WeaponDefId("w05"), a.CurrentWeapon!.DefId);
        Assert.Equal(new WeaponDefId("w04"), a.ReserveWeapon!.DefId);
        Assert.True(a.CurrentWeapon.Revealed);
        Assert.True(a.ReserveWeapon.Revealed);
        Assert.Equal(10, a.TickCap);
        Assert.Equal(10, a.Progress);
        Assert.True(a.Acted);

        for (var i = 0; i < 8; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());

        Assert.Equal(bId, match.State.PendingAction);
        TestSupport.AssertSuccess(match.SubmitPlan(Side.Player1, ActionPlan.Empty));

        Assert.Equal(2, match.State.Round);
        Assert.Equal(5, match.State.FindUnit(aId)!.TickCap);
        Assert.Equal(8, match.State.FindUnit(bId)!.TickCap);
        Assert.True(match.State.FindUnit(aId)!.CurrentWeapon!.Revealed);
    }

    [Fact]
    public void SimultaneousReadyUsesRandomTieBreakAndQueuesRemainingWithoutTick()
    {
        // 两个 c06（baseTick 7）+ w05(-3) => 同为 cap 4。
        static BattleBuilder Build(ulong seed) => new BattleBuilder(TestSupport.BaseContent, seed)
            .Unit("a", Side.Player0, "c06", 2, "w05")
            .Unit("b", Side.Player1, "c06", 3, "w05");

        var match = Build(3).Build();
        var aId = new UnitId("a");
        var bId = new UnitId("b");

        for (var i = 0; i < 3; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());
        Assert.Null(match.State.PendingAction);

        var rngBefore = match.State.Rng.State;
        var fourth = match.AdvanceTick();
        TestSupport.AssertSuccess(fourth);
        Assert.Equal(4, match.State.TickCount);
        var random = Assert.IsType<RandomResolvedEvent>(fourth.Events[1]);
        Assert.Equal(RandomPurpose.ReadyTieBreak, random.Purpose);
        Assert.Equal(2, random.CandidateCount);
        Assert.InRange(random.PickedIndex, 0, 1);

        var ready = Assert.IsType<ReadySelectedEvent>(fourth.Events[2]);
        Assert.True(ready.RandomTieBreak);
        Assert.Equal(new[] { aId, bId }, ready.ReadyUnits);
        var chosen = ready.Unit;
        Assert.Equal(chosen, random.PickedUnit);
        var other = chosen == aId ? bId : aId;
        Assert.Equal(chosen, match.State.PendingAction);
        Assert.NotEqual(rngBefore, match.State.Rng.State);

        // 相同种子必须选出同一人。
        var replay = Build(3).Build();
        for (var i = 0; i < 4; i++)
            TestSupport.AssertSuccess(replay.AdvanceTick());
        Assert.Equal(chosen, replay.State.PendingAction);

        TestSupport.AssertFailure(match.AdvanceTick(), DuelErrorCode.InvalidPhase);

        var rngAfterTick = match.State.Rng.State;
        var chosenSide = match.State.FindUnit(chosen)!.Owner;
        var chosenResult = match.SubmitPlan(chosenSide, ActionPlan.Empty);
        TestSupport.AssertSuccess(chosenResult);

        // 队列中的另一名满格单位立即进入行动，不经过 tick。
        Assert.Equal(4, match.State.TickCount);
        Assert.Equal(other, match.State.PendingAction);
        Assert.Equal(rngAfterTick, match.State.Rng.State);
        var nextReady = Assert.IsType<ReadySelectedEvent>(chosenResult.Events[^1]);
        Assert.Equal(other, nextReady.Unit);
        Assert.False(nextReady.RandomTieBreak);
        Assert.Equal(new[] { other }, nextReady.ReadyUnits);
        Assert.DoesNotContain(chosenResult.Events, e => e is TickAdvancedEvent);
        Assert.Equal(4, match.State.FindUnit(aId)!.Progress);
        Assert.Equal(4, match.State.FindUnit(bId)!.Progress);
        Assert.True(match.State.FindUnit(chosen)!.Acted);

        var otherSide = other == aId ? Side.Player0 : Side.Player1;
        var otherResult = match.SubmitPlan(otherSide, ActionPlan.Empty);
        TestSupport.AssertSuccess(otherResult);
        Assert.Equal(2, match.State.Round);
        Assert.Contains(otherResult.Events, e => e is RoundStartedEvent { Round: 2 });
    }

    [Fact]
    public void SingleReadyUnitDoesNotConsumeRandom()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 9)
            .Unit("a", Side.Player0, "c06", 2, "w05")
            .Unit("b", Side.Player1, "c06", 3, "w03")
            .Build();

        var rngBefore = match.State.Rng.State;
        for (var i = 0; i < 4; i++)
            TestSupport.AssertSuccess(match.AdvanceTick());

        Assert.Equal(new UnitId("a"), match.State.PendingAction);
        Assert.Equal(rngBefore, match.State.Rng.State);
    }
}

using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

public sealed class ActionTests
{
    [Fact]
    public void SwapExchangesCellsWithAdjacentAllyAndDoesNotGrantExtraAction()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 10)
            .Unit("a", Side.Player0, "c05", 2, "w03")
            .Unit("ally", Side.Player0, "c07", 1, "w03", progress: 3)
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();

        var aId = new UnitId("a");
        var allyId = new UnitId("ally");
        var enemyId = new UnitId("enemy");

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.Swap(allyId),
            CombatAction.None));
        TestSupport.AssertSuccess(result);

        var a = match.State.FindUnit(aId)!;
        var ally = match.State.FindUnit(allyId)!;
        var enemy = match.State.FindUnit(enemyId)!;
        Assert.Equal(1, a.Cell);
        Assert.Equal(2, ally.Cell);
        Assert.Equal(3, enemy.Cell);
        Assert.True(a.Acted);
        Assert.False(ally.Acted);
        Assert.Equal(3, ally.Progress);
        var swapped = Assert.Single(result.Events.OfType<PositionSwappedEvent>());
        Assert.Equal(new UnitId("a"), swapped.Unit);
        Assert.Equal(new UnitId("ally"), swapped.Other);
        Assert.Equal(1, swapped.UnitNewCell);
        Assert.Equal(2, swapped.OtherNewCell);
        Assert.Null(match.State.PendingAction);
    }

    [Fact]
    public void InvalidSwapTargetsAreRejected()
    {
        var notAdjacent = new BattleBuilder(TestSupport.BaseContent, seed: 11)
            .Unit("a", Side.Player0, "c05", 2, "w03")
            .Unit("ally", Side.Player0, "c07", 0, "w03")
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();

        TestSupport.AssertPreviewFailure(
            notAdjacent.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Swap(new UnitId("ally")), CombatAction.None)),
            DuelErrorCode.NoValidSwapTarget);
        TestSupport.AssertFailure(
            notAdjacent.SubmitPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Swap(new UnitId("ally")), CombatAction.None)),
            DuelErrorCode.NoValidSwapTarget);

        var deadAlly = new BattleBuilder(TestSupport.BaseContent, seed: 12)
            .Unit("a", Side.Player0, "c05", 2, "w03")
            .Unit("ally", Side.Player0, "c07", 1, "w03", dead: true)
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();
        TestSupport.AssertPreviewFailure(
            deadAlly.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Swap(new UnitId("ally")), CombatAction.None)),
            DuelErrorCode.NoValidSwapTarget);

        var deadEnemy = new BattleBuilder(TestSupport.BaseContent, seed: 13)
            .Unit("a", Side.Player0, "c05", 2, "w03")
            .Unit("ally", Side.Player0, "c07", 1, "w03")
            .Unit("enemy", Side.Player1, "c09", 3, "w09", dead: true)
            .Pending("a")
            .Build();
        TestSupport.AssertPreviewFailure(
            deadEnemy.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Swap(new UnitId("a")), CombatAction.None)),
            DuelErrorCode.NoValidSwapTarget);
    }

    [Fact]
    public void SwitchRevealsNewCurrentWeaponAndRejectsWithoutReserve()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 14)
            .Unit("a", Side.Player0, "c05", 2, "w03", reserveWeapon: "w04")
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();

        var a = match.State.FindUnit(new UnitId("a"))!;
        var originalReserveId = a.ReserveWeapon!.Id;
        Assert.False(a.ReserveWeapon.Revealed);

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.Switch,
            CombatAction.None));
        TestSupport.AssertSuccess(result);

        a = match.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(new WeaponDefId("w04"), a.CurrentWeapon!.DefId);
        Assert.Equal(new WeaponDefId("w03"), a.ReserveWeapon!.DefId);
        Assert.True(a.CurrentWeapon.Revealed);
        Assert.True(a.ReserveWeapon.Revealed);
        Assert.Equal(originalReserveId, a.CurrentWeapon.Id);
        var switched = Assert.Single(result.Events.OfType<WeaponSwitchedEvent>());
        Assert.Equal(new WeaponDefId("w04"), switched.NewCurrentDef);
        Assert.Equal(originalReserveId, switched.RevealedWeapon);

        var noReserve = new BattleBuilder(TestSupport.BaseContent, seed: 15)
            .Unit("a", Side.Player0, "c05", 2, "w03")
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();
        TestSupport.AssertPreviewFailure(
            noReserve.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Switch, CombatAction.None)),
            DuelErrorCode.NoReserveWeapon);
        TestSupport.AssertFailure(
            noReserve.SubmitPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Switch, CombatAction.None)),
            DuelErrorCode.NoReserveWeapon);
    }

    [Fact]
    public void SingleAttackCancelsRemainingHitsWhenTargetDies()
    {
        // w02：2 次命中，每次 1 点，距离 1。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 16)
            .Unit("a", Side.Player0, "c01", 2, "w02")
            .Unit("t", Side.Player1, "c06", 3, "w05", hp: 1, maxHp: 8)
            .Unit("o", Side.Player1, "c06", 4, "w05", hp: 5, maxHp: 8)
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack(new UnitId("t"))));
        TestSupport.AssertSuccess(result);

        var damages = result.Events.OfType<DamageAppliedEvent>().ToList();
        var damage = Assert.Single(damages);
        Assert.Equal(new UnitId("t"), damage.Target);
        Assert.Equal(1, damage.RequestedAmount);
        Assert.Equal(1, damage.HpBefore);
        Assert.Equal(0, damage.HpAfter);
        Assert.True(damage.CausedDeath);
        Assert.Equal(new WeaponDefId("w02"), damage.WeaponDefId);
        Assert.Single(result.Events.OfType<UnitDiedEvent>());

        var target = match.State.FindUnit(new UnitId("t"))!;
        var other = match.State.FindUnit(new UnitId("o"))!;
        Assert.True(target.Dead);
        Assert.Equal(0, target.Hp);
        Assert.Equal(3, target.Cell);
        Assert.Contains(target, match.State.Units);
        Assert.Equal(5, other.Hp);
        Assert.False(other.Dead);
    }

    [Fact]
    public void MultipleHitsApplySequentiallyToLivingTarget()
    {
        // w05 柳叶匕：3 次命中，每次 1 点。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 17)
            .Unit("a", Side.Player0, "c06", 2, "w05")
            .Unit("t", Side.Player1, "c01", 3, "w03", hp: 5, maxHp: 13)
            .Unit("o", Side.Player1, "c02", 4, "w03")
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack(new UnitId("t"))));
        TestSupport.AssertSuccess(result);

        var damages = result.Events.OfType<DamageAppliedEvent>().ToList();
        Assert.Equal(3, damages.Count);
        Assert.All(damages, d => Assert.Equal(new UnitId("t"), d.Target));
        Assert.Equal(new[] { 5, 4, 3 }, damages.Select(d => d.HpBefore).ToArray());
        Assert.Equal(new[] { 4, 3, 2 }, damages.Select(d => d.HpAfter).ToArray());
        Assert.Equal(2, match.State.FindUnit(new UnitId("t"))!.Hp);
    }

    [Fact]
    public void GroupAttackReevaluatesLivingTargetsOnEveryHit()
    {
        // w09 角弓：2 次命中，每次 1 点，距离 3，群体。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 18)
            .Unit("a", Side.Player0, "c08", 2, "w09")
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 1, maxHp: 8)
            .Unit("e2", Side.Player1, "c05", 4, "w03", hp: 5, maxHp: 9)
            .Unit("e3", Side.Player1, "c07", 5, "w03", hp: 5, maxHp: 10)
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Attack()));
        TestSupport.AssertSuccess(result);

        var damages = result.Events.OfType<DamageAppliedEvent>().ToList();
        Assert.Equal(5, damages.Count);
        Assert.Equal(
            new[] { "e1", "e2", "e3", "e2", "e3" },
            damages.Select(d => d.Target.Value).ToArray());

        Assert.True(match.State.FindUnit(new UnitId("e1"))!.Dead);
        Assert.Equal(3, match.State.FindUnit(new UnitId("e2"))!.Hp);
        Assert.Equal(3, match.State.FindUnit(new UnitId("e3"))!.Hp);
    }

    [Fact]
    public void RandomAttackPicksIndependentlyPerHitAndUsesRandomEvents()
    {
        // w11 链子锤：2 次命中，每次 1 点，距离 2，随机分配。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 4)
            .Unit("a", Side.Player0, "c06", 2, "w11")
            .Unit("e1", Side.Player1, "c05", 3, "w03", hp: 5, maxHp: 9)
            .Unit("e2", Side.Player1, "c07", 4, "w03", hp: 5, maxHp: 10)
            .Pending("a")
            .Build();

        var plan = new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack());
        var rngBefore = match.State.Rng.State;
        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(Side.Player0, plan));
        Assert.True(preview.ContainsRandom);
        Assert.Empty(preview.DeterministicEvents);
        Assert.Equal(rngBefore, match.State.Rng.State);

        var result = match.SubmitPlan(Side.Player0, plan);
        TestSupport.AssertSuccess(result);

        var randomEvents = result.Events.OfType<RandomResolvedEvent>().ToList();
        Assert.Equal(2, randomEvents.Count);
        Assert.All(randomEvents, r => Assert.Equal(RandomPurpose.RandomAttackTarget, r.Purpose));
        Assert.All(randomEvents, r => Assert.Equal(2, r.CandidateCount));

        var damages = result.Events.OfType<DamageAppliedEvent>().ToList();
        Assert.Equal(2, damages.Count);
        Assert.Equal(
            randomEvents.Select(r => r.PickedUnit!.Value).ToArray(),
            damages.Select(d => d.Target).ToArray());
        Assert.NotEqual(rngBefore, match.State.Rng.State);

        var e1 = match.State.FindUnit(new UnitId("e1"))!;
        var e2 = match.State.FindUnit(new UnitId("e2"))!;
        Assert.Equal(2, (5 - e1.Hp) + (5 - e2.Hp));
        Assert.All(damages, d => Assert.Equal(1, d.RequestedAmount));
    }

    [Fact]
    public void RandomAttackWithSingleCandidateDoesNotConsumeRandom()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 20)
            .Unit("a", Side.Player0, "c06", 2, "w11")
            .Unit("e1", Side.Player1, "c05", 3, "w03", hp: 5, maxHp: 9)
            .Unit("far", Side.Player1, "c07", 5, "w03")
            .Pending("a")
            .Build();

        var plan = new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack());
        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(Side.Player0, plan));
        Assert.True(preview.ContainsRandom);
        var rngBefore = match.State.Rng.State;
        var result = match.SubmitPlan(Side.Player0, plan);
        TestSupport.AssertSuccess(result);

        Assert.Equal(rngBefore, match.State.Rng.State);
        Assert.DoesNotContain(result.Events, e => e is RandomResolvedEvent);
        Assert.Equal(3, match.State.FindUnit(new UnitId("e1"))!.Hp);
    }

    [Fact]
    public void SkillDealsDamageConsumesWeaponAndPromotesReserve()
    {
        // w01 开山斧类别技能：敌方单体 5 伤，距离 1。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 21)
            .Unit("a", Side.Player0, "c01", 2, "w01", reserveWeapon: "w07")
            .Unit("t", Side.Player1, "c05", 3, "w03", hp: 4, maxHp: 9)
            .Unit("o", Side.Player1, "c07", 4, "w03")
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Skill(new UnitId("t"))));
        TestSupport.AssertSuccess(result);

        var cast = Assert.Single(result.Events.OfType<SkillCastEvent>());
        Assert.Equal(new SkillId("sk_axe"), cast.Skill);
        var damage = Assert.Single(result.Events.OfType<DamageAppliedEvent>());
        Assert.Equal(OperationKind.Skill, damage.SourceOperation);
        Assert.Equal(5, damage.RequestedAmount);
        Assert.Equal(0, damage.HpAfter);
        var consumed = Assert.Single(result.Events.OfType<WeaponConsumedEvent>());
        Assert.Equal(new WeaponDefId("w01"), consumed.ConsumedDef);
        Assert.Equal(new WeaponDefId("w07"), consumed.PromotedDef);

        var a = match.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(new WeaponDefId("w07"), a.CurrentWeapon!.DefId);
        Assert.True(a.CurrentWeapon.Revealed);
        Assert.Null(a.ReserveWeapon);
        Assert.True(match.State.FindUnit(new UnitId("t"))!.Dead);
    }

    [Fact]
    public void SkillWithoutReserveLeavesUnitBarehanded()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 22)
            .Unit("a", Side.Player0, "c01", 2, "w01")
            .Unit("t", Side.Player1, "c05", 3, "w03", hp: 4, maxHp: 9)
            .Unit("o", Side.Player1, "c07", 4, "w03")
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Skill(new UnitId("t"))));
        TestSupport.AssertSuccess(result);

        var a = match.State.FindUnit(new UnitId("a"))!;
        Assert.Null(a.CurrentWeapon);
        Assert.Null(a.ReserveWeapon);
        var consumed = Assert.Single(result.Events.OfType<WeaponConsumedEvent>());
        Assert.Null(consumed.PromotedWeapon);
        Assert.Null(consumed.PromotedDef);
    }

    [Fact]
    public void GroupSkillHitsAllInRangeOnceEach()
    {
        // w03 属于刀剑，类别技能：敌方群体 3 伤，距离 2。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 23)
            .Unit("a", Side.Player0, "c05", 2, "w03", reserveWeapon: "w05")
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 5, maxHp: 8)
            .Unit("e2", Side.Player1, "c05", 4, "w03", hp: 5, maxHp: 9)
            .Unit("e3", Side.Player1, "c07", 5, "w03", hp: 5, maxHp: 10)
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Skill()));
        TestSupport.AssertSuccess(result);

        var damages = result.Events.OfType<DamageAppliedEvent>().ToList();
        Assert.Equal(2, damages.Count);
        Assert.Equal(new[] { "e1", "e2" }, damages.Select(d => d.Target.Value).ToArray());
        Assert.All(damages, d => Assert.Equal(3, d.RequestedAmount));
        Assert.Equal(2, match.State.FindUnit(new UnitId("e1"))!.Hp);
        Assert.Equal(2, match.State.FindUnit(new UnitId("e2"))!.Hp);
        Assert.Equal(5, match.State.FindUnit(new UnitId("e3"))!.Hp);

        var a = match.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(new WeaponDefId("w05"), a.CurrentWeapon!.DefId);
        Assert.Null(a.ReserveWeapon);
    }

    [Fact]
    public void RandomSkillSelectsDistinctTargetsWithoutReplacement()
    {
        // w11 属于暗器，类别技能：随机 2 名各 3 伤，距离 4。
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 24)
            .Unit("a", Side.Player0, "c06", 2, "w11", reserveWeapon: "w12")
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 5, maxHp: 8)
            .Unit("e2", Side.Player1, "c05", 4, "w03", hp: 5, maxHp: 9)
            .Unit("e3", Side.Player1, "c07", 5, "w03", hp: 5, maxHp: 10)
            .Pending("a")
            .Build();

        var plan = new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Skill());
        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(Side.Player0, plan));
        Assert.True(preview.ContainsRandom);
        Assert.Equal(3, preview.SkillCandidates.Count);

        var result = match.SubmitPlan(Side.Player0, plan);
        TestSupport.AssertSuccess(result);

        var randomEvents = result.Events.OfType<RandomResolvedEvent>().ToList();
        Assert.Equal(2, randomEvents.Count);
        Assert.All(randomEvents, r => Assert.Equal(RandomPurpose.RandomSkillTarget, r.Purpose));
        Assert.Equal(3, randomEvents[0].CandidateCount);
        Assert.Equal(2, randomEvents[1].CandidateCount);

        var damages = result.Events.OfType<DamageAppliedEvent>().ToList();
        Assert.Equal(2, damages.Count);
        Assert.Equal(2, damages.Select(d => d.Target).Distinct().Count());
        Assert.All(damages, d => Assert.Equal(3, d.RequestedAmount));
        Assert.All(damages, d => Assert.Equal(2, d.HpAfter));

        var a = match.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(new WeaponDefId("w12"), a.CurrentWeapon!.DefId);
        Assert.Null(a.ReserveWeapon);
    }

    [Fact]
    public void HealSkillTargetsAllySelfAndStillConsumesOnFullHp()
    {
        // w05 属于短兵，类别技能：己方单体回 5，距离 1，可对自己。
        var allyScenario = new BattleBuilder(TestSupport.BaseContent, seed: 25)
            .Unit("a", Side.Player0, "c06", 2, "w05", reserveWeapon: "w12", hp: 3, maxHp: 8)
            .Unit("ally", Side.Player0, "c17", 1, "w05", hp: 2, maxHp: 8)
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();

        var allyResult = allyScenario.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Skill(new UnitId("ally"))));
        TestSupport.AssertSuccess(allyResult);

        var heal = Assert.Single(allyResult.Events.OfType<HealAppliedEvent>());
        Assert.Equal(new UnitId("ally"), heal.Target);
        Assert.Equal(2, heal.HpBefore);
        Assert.Equal(7, heal.HpAfter);
        Assert.Equal(new SkillId("sk_dagger"), heal.SkillId);
        var a = allyScenario.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(new WeaponDefId("w12"), a.CurrentWeapon!.DefId);
        Assert.Null(a.ReserveWeapon);
        Assert.Equal(3, a.Hp);

        var selfScenario = new BattleBuilder(TestSupport.BaseContent, seed: 26)
            .Unit("a", Side.Player0, "c06", 2, "w05", hp: 3, maxHp: 8)
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();
        var selfResult = selfScenario.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Skill(new UnitId("a"))));
        TestSupport.AssertSuccess(selfResult);
        var selfHeal = Assert.Single(selfResult.Events.OfType<HealAppliedEvent>());
        Assert.Equal(3, selfHeal.HpBefore);
        Assert.Equal(8, selfHeal.HpAfter);
        Assert.Null(selfScenario.State.FindUnit(new UnitId("a"))!.CurrentWeapon);

        var fullScenario = new BattleBuilder(TestSupport.BaseContent, seed: 27)
            .Unit("a", Side.Player0, "c06", 2, "w05", hp: 8, maxHp: 8)
            .Unit("ally", Side.Player0, "c17", 1, "w05", hp: 8, maxHp: 8)
            .Unit("enemy", Side.Player1, "c09", 3, "w09")
            .Pending("a")
            .Build();
        var fullResult = fullScenario.SubmitPlan(Side.Player0, new ActionPlan(
            ActionOrder.PrepFirst,
            PrepAction.None,
            CombatAction.Skill(new UnitId("ally"))));
        TestSupport.AssertSuccess(fullResult);
        var fullHeal = Assert.Single(fullResult.Events.OfType<HealAppliedEvent>());
        Assert.Equal(8, fullHeal.HpBefore);
        Assert.Equal(8, fullHeal.HpAfter);
        Assert.Single(fullResult.Events.OfType<WeaponConsumedEvent>());
    }

    [Fact]
    public void BarehandUsesFallbackAttackAndCannotCastSkill()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 28)
            .Unit("a", Side.Player0, "c05", 2, null)
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 5, maxHp: 8)
            .Unit("e2", Side.Player1, "c07", 4, "w03")
            .Pending("a")
            .Build();

        var a = match.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(8, a.TickCap);

        var attackPlan = new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack(new UnitId("e1")));
        TestSupport.AssertPreviewSuccess(match.PreviewPlan(Side.Player0, attackPlan));
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack(new UnitId("e2")))),
            DuelErrorCode.TargetInvalid);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Skill(new UnitId("e1")))),
            DuelErrorCode.SkillUnavailable);

        var result = match.SubmitPlan(Side.Player0, attackPlan);
        TestSupport.AssertSuccess(result);
        var damage = Assert.Single(result.Events.OfType<DamageAppliedEvent>());
        Assert.Equal(1, damage.RequestedAmount);
        Assert.Null(damage.WeaponDefId);
        Assert.Equal(4, match.State.FindUnit(new UnitId("e1"))!.Hp);
    }

    [Fact]
    public void PrepAndCombatOrderChangesRangeAndSkillSource()
    {
        // 先交战后换位：攻击按原位，之后才换位；先换位后交战则目标超出距离 1。
        var rangeCombatFirst = new BattleBuilder(TestSupport.BaseContent, seed: 29)
            .Unit("a", Side.Player0, "c01", 2, "w01")
            .Unit("ally", Side.Player0, "c02", 1, "w02")
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 10, maxHp: 10)
            .Pending("a")
            .Build();

        var prepSwap = PrepAction.Swap(new UnitId("ally"));
        var attack = CombatAction.Attack(new UnitId("e1"));
        var combatFirstPlan = new ActionPlan(ActionOrder.CombatFirst, prepSwap, attack);
        var preview = TestSupport.AssertPreviewSuccess(rangeCombatFirst.PreviewPlan(Side.Player0, combatFirstPlan));
        Assert.Equal(2, preview.ViewCell);
        Assert.Equal(new WeaponDefId("w01"), preview.EffectiveWeapon!.Id);
        var previewEvents = preview.DeterministicEvents;
        Assert.True(previewEvents.ToList().FindIndex(e => e is DamageAppliedEvent) <
                    previewEvents.ToList().FindIndex(e => e is PositionSwappedEvent));

        var result = rangeCombatFirst.SubmitPlan(Side.Player0, combatFirstPlan);
        TestSupport.AssertSuccess(result);
        Assert.Equal(7, rangeCombatFirst.State.FindUnit(new UnitId("e1"))!.Hp);
        Assert.Equal(1, rangeCombatFirst.State.FindUnit(new UnitId("a"))!.Cell);
        Assert.Equal(2, rangeCombatFirst.State.FindUnit(new UnitId("ally"))!.Cell);
        var events = result.Events.ToList();
        Assert.True(events.FindIndex(e => e is DamageAppliedEvent) < events.FindIndex(e => e is PositionSwappedEvent));
        Assert.Equal(
            previewEvents.Select(TestSupport.DescribeEvent),
            result.Events.Where(e => e is DamageAppliedEvent or PositionSwappedEvent).Select(TestSupport.DescribeEvent));

        var rangePrepFirst = new BattleBuilder(TestSupport.BaseContent, seed: 30)
            .Unit("a", Side.Player0, "c01", 2, "w01")
            .Unit("ally", Side.Player0, "c02", 1, "w02")
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 10, maxHp: 10)
            .Pending("a")
            .Build();
        var prepFirstPlan = new ActionPlan(ActionOrder.PrepFirst, prepSwap, attack);
        TestSupport.AssertPreviewFailure(rangePrepFirst.PreviewPlan(Side.Player0, prepFirstPlan), DuelErrorCode.TargetInvalid);
        TestSupport.AssertFailure(rangePrepFirst.SubmitPlan(Side.Player0, prepFirstPlan), DuelErrorCode.TargetInvalid);

        // 先交战技能：按原武器（剑类群伤），技能先消耗当前武器并转主，之后换武器失效跳过。
        var skillCombatFirst = new BattleBuilder(TestSupport.BaseContent, seed: 31)
            .Unit("a", Side.Player0, "c05", 2, "w04", reserveWeapon: "w05", hp: 5, maxHp: 9)
            .Unit("ally", Side.Player0, "c07", 1, "w03", hp: 4, maxHp: 10)
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 6, maxHp: 8)
            .Pending("a")
            .Build();
        var combatFirstSkill = new ActionPlan(ActionOrder.CombatFirst, PrepAction.Switch, CombatAction.Skill());
        var skillPreview = TestSupport.AssertPreviewSuccess(skillCombatFirst.PreviewPlan(Side.Player0, combatFirstSkill));
        Assert.Equal(new WeaponDefId("w04"), skillPreview.EffectiveWeapon!.Id);
        Assert.Equal(new SkillId("sk_sword"), skillPreview.Skill!.Id);

        var skillResult = skillCombatFirst.SubmitPlan(Side.Player0, combatFirstSkill);
        TestSupport.AssertSuccess(skillResult);
        var skillEvents = skillResult.Events.ToList();
        Assert.Contains(skillEvents, e => e is SkillCastEvent { Skill: var id } && id == new SkillId("sk_sword"));
        Assert.Contains(skillEvents, e => e is OperationSkippedEvent { Operation: OperationKind.Switch, Reason: SkipReason.NoReserveWeapon });
        Assert.Equal(3, skillCombatFirst.State.FindUnit(new UnitId("e1"))!.Hp);
        var skillActor = skillCombatFirst.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(new WeaponDefId("w05"), skillActor.CurrentWeapon!.DefId);
        Assert.Null(skillActor.ReserveWeapon);

        // 先换武器后技能：技能按换上来的短兵（治疗）结算并消耗短兵，原主武器转主公开。
        var skillPrepFirst = new BattleBuilder(TestSupport.BaseContent, seed: 32)
            .Unit("a", Side.Player0, "c05", 2, "w04", reserveWeapon: "w05", hp: 5, maxHp: 9)
            .Unit("ally", Side.Player0, "c07", 1, "w03", hp: 4, maxHp: 10)
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 6, maxHp: 8)
            .Pending("a")
            .Build();
        var prepFirstSkill = new ActionPlan(ActionOrder.PrepFirst, PrepAction.Switch, CombatAction.Skill(new UnitId("a")));
        var healPreview = TestSupport.AssertPreviewSuccess(skillPrepFirst.PreviewPlan(Side.Player0, prepFirstSkill));
        Assert.Equal(new WeaponDefId("w05"), healPreview.EffectiveWeapon!.Id);
        Assert.Equal(new SkillId("sk_dagger"), healPreview.Skill!.Id);
        Assert.False(healPreview.ContainsRandom);

        var healResult = skillPrepFirst.SubmitPlan(Side.Player0, prepFirstSkill);
        TestSupport.AssertSuccess(healResult);
        var healEvents = healResult.Events.ToList();
        Assert.True(healEvents.FindIndex(e => e is WeaponSwitchedEvent) < healEvents.FindIndex(e => e is SkillCastEvent));
        Assert.True(healEvents.FindIndex(e => e is SkillCastEvent) < healEvents.FindIndex(e => e is HealAppliedEvent));
        Assert.True(healEvents.FindIndex(e => e is HealAppliedEvent) < healEvents.FindIndex(e => e is WeaponConsumedEvent));
        var healActor = skillPrepFirst.State.FindUnit(new UnitId("a"))!;
        Assert.Equal(9, healActor.Hp);
        Assert.Equal(new WeaponDefId("w04"), healActor.CurrentWeapon!.DefId);
        Assert.True(healActor.CurrentWeapon.Revealed);
        Assert.Null(healActor.ReserveWeapon);
    }

    [Fact]
    public void IllegalPlansReturnStructuredErrorsWithoutChangingState()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 33)
            .Unit("a", Side.Player0, "c05", 2, "w04", reserveWeapon: "w05")
            .Unit("far", Side.Player0, "c07", 0, "w03")
            .Unit("e1", Side.Player1, "c06", 3, "w05")
            .Unit("e2", Side.Player1, "c07", 5, "w03")
            .Pending("a")
            .Build();

        var before = TestSupport.StateFingerprint(match.State);

        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.Swap(new UnitId("far")), CombatAction.None)),
            DuelErrorCode.NoValidSwapTarget);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack())),
            DuelErrorCode.TargetRequired);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack(new UnitId("e2")))),
            DuelErrorCode.TargetInvalid);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Skill(new UnitId("e1")))),
            DuelErrorCode.TargetNotAllowed);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, new PrepAction(PrepKind.Switch, new UnitId("far")), CombatAction.None)),
            DuelErrorCode.InvalidPlan);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, new CombatAction(CombatKind.None, new UnitId("e1")))),
            DuelErrorCode.InvalidPlan);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, new PrepAction(PrepKind.Swap), CombatAction.None)),
            DuelErrorCode.InvalidPlan);
        TestSupport.AssertPreviewFailure(
            match.PreviewPlan(Side.Player1, ActionPlan.Empty),
            DuelErrorCode.WrongSide);

        var previewFail = match.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack()));
        TestSupport.AssertPreviewFailure(previewFail, DuelErrorCode.TargetRequired);
        TestSupport.AssertFailure(
            match.SubmitPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack(new UnitId("e2")))),
            DuelErrorCode.TargetInvalid);

        Assert.Equal(before, TestSupport.StateFingerprint(match.State));

        var noPending = new BattleBuilder(TestSupport.BaseContent, seed: 34)
            .Unit("a", Side.Player0, "c05", 2, "w03")
            .Unit("e1", Side.Player1, "c06", 3, "w05")
            .Pending(null)
            .Build();
        TestSupport.AssertPreviewFailure(noPending.PreviewPlan(Side.Player0, ActionPlan.Empty), DuelErrorCode.NoPendingAction);

        var noSkillTarget = new BattleBuilder(TestSupport.BaseContent, seed: 35)
            .Unit("a", Side.Player0, "c05", 0, "w04")
            .Unit("e1", Side.Player1, "c06", 3, "w05")
            .Unit("e2", Side.Player1, "c07", 5, "w03")
            .Pending("a")
            .Build();
        TestSupport.AssertPreviewFailure(
            noSkillTarget.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Skill())),
            DuelErrorCode.NoSkillTarget);

        var noWeapon = new BattleBuilder(TestSupport.BaseContent, seed: 36)
            .Unit("a", Side.Player0, "c05", 2, null)
            .Unit("e1", Side.Player1, "c06", 3, "w05")
            .Pending("a")
            .Build();
        TestSupport.AssertPreviewFailure(
            noWeapon.PreviewPlan(Side.Player0, new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Skill(new UnitId("e1")))),
            DuelErrorCode.SkillUnavailable);
    }

    [Fact]
    public void RoundEndRemovesDeadCompactsTowardEnemyAndStartsNextRound()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 37)
            .Unit("a", Side.Player0, "c05", 0, "w03", acted: true)
            .Unit("d", Side.Player0, "c07", 1, "w03", dead: true)
            .Unit("b", Side.Player0, "c05", 2, "w03")
            .Unit("e1", Side.Player1, "c06", 3, "w05", acted: true)
            .Unit("e2", Side.Player1, "c06", 4, "w05", dead: true)
            .Unit("e3", Side.Player1, "c05", 5, "w03", acted: true)
            .Pending("b")
            .Build();

        var result = match.SubmitPlan(Side.Player0, ActionPlan.Empty);
        TestSupport.AssertSuccess(result);

        Assert.Equal(2, match.State.Round);
        Assert.Equal(4, match.State.Units.Count);
        Assert.DoesNotContain(match.State.Units, u => u.Dead);
        Assert.Null(match.State.FindUnit(new UnitId("d")));
        Assert.Null(match.State.FindUnit(new UnitId("e2")));

        Assert.Equal(1, match.State.FindUnit(new UnitId("a"))!.Cell);
        Assert.Equal(2, match.State.FindUnit(new UnitId("b"))!.Cell);
        Assert.Equal(3, match.State.FindUnit(new UnitId("e1"))!.Cell);
        Assert.Equal(4, match.State.FindUnit(new UnitId("e3"))!.Cell);

        Assert.Contains(result.Events, e => e is UnitRemovedEvent { Unit: var id } && id == new UnitId("d"));
        Assert.Contains(result.Events, e => e is UnitRemovedEvent { Unit: var id } && id == new UnitId("e2"));
        Assert.Contains(result.Events, e => e is UnitAdvancedEvent { Unit: var id, FromCell: 0, ToCell: 1 } && id == new UnitId("a"));
        Assert.Contains(result.Events, e => e is UnitAdvancedEvent { Unit: var id, FromCell: 5, ToCell: 4 } && id == new UnitId("e3"));
        Assert.Contains(result.Events, e => e is RoundStartedEvent { Round: 2 });

        Assert.All(match.State.Units, u =>
        {
            Assert.False(u.Acted);
            Assert.Equal(0, u.Progress);
        });
    }

    [Fact]
    public void RoundEndDeclaresWinnerWhenOneSideHasNoSurvivors()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 38)
            .Unit("a", Side.Player0, "c05", 0, "w03")
            .Unit("e1", Side.Player1, "c06", 3, "w05", dead: true)
            .Pending("a")
            .Build();

        var result = match.SubmitPlan(Side.Player0, ActionPlan.Empty);
        TestSupport.AssertSuccess(result);

        Assert.Equal(Phase.GameOver, match.State.Phase);
        Assert.Equal(Winner.Player0, match.State.Winner);
        Assert.Contains(result.Events, e => e is GameEndedEvent { Winner: Winner.Player0 });
        Assert.DoesNotContain(result.Events, e => e is RoundStartedEvent);
        Assert.Single(match.State.Units);
        Assert.Equal(2, match.State.FindUnit(new UnitId("a"))!.Cell);
        Assert.Null(match.State.PendingAction);
    }
}

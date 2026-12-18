using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Observation;
using Xunit;

namespace AtbDuel.Tests;

public sealed class PreviewTests
{
    [Fact]
    public void PreviewIsPureAndMatchesDeterministicResolutionEffects()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 50)
            .Unit("a", Side.Player0, "c01", 2, "w01")
            .Unit("ally", Side.Player0, "c02", 1, "w02")
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 10, maxHp: 10)
            .Unit("other", Side.Player1, "c07", 4, "w03")
            .Pending("a")
            .Build();

        var plan = new ActionPlan(
            ActionOrder.CombatFirst,
            PrepAction.Swap(new UnitId("ally")),
            CombatAction.Attack(new UnitId("e1")));

        var before = TestSupport.StateFingerprint(match.State);
        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(Side.Player0, plan));

        Assert.Equal(before, TestSupport.StateFingerprint(match.State));
        Assert.Equal(new UnitId("a"), preview.Unit);
        Assert.Equal(2, preview.ViewCell);
        Assert.Equal(new WeaponDefId("w01"), preview.EffectiveWeapon!.Id);
        Assert.False(preview.IsBarehand);
        Assert.False(preview.ContainsRandom);
        Assert.Equal(new[] { new UnitId("e1") }, preview.AttackCandidates.ToArray());
        Assert.Contains(preview.DeterministicEvents, e => e is PositionSwappedEvent);

        var previewDamage = Assert.Single(preview.DeterministicEvents.OfType<DamageAppliedEvent>());
        Assert.Equal(new UnitId("e1"), previewDamage.Target);
        Assert.Equal(3, previewDamage.RequestedAmount);

        var result = match.SubmitPlan(Side.Player0, plan);
        TestSupport.AssertSuccess(result);
        var operationEvents = result.Events
            .Where(e => e is not ActionCommittedEvent and not ActionEndedEvent)
            .ToList();
        Assert.Equal(
            preview.DeterministicEvents.Select(TestSupport.DescribeEvent),
            operationEvents.Select(TestSupport.DescribeEvent));
        Assert.Equal(operationEvents[0].Revision, preview.DeterministicEvents[0].Revision);
    }

    [Fact]
    public void EmptyPlanPreviewSucceedsWithoutEffects()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 51)
            .Unit("a", Side.Player0, "c05", 2, "w04", reserveWeapon: "w05")
            .Unit("e1", Side.Player1, "c06", 3, "w05")
            .Pending("a")
            .Build();

        var before = TestSupport.StateFingerprint(match.State);
        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(Side.Player0, ActionPlan.Empty));

        Assert.Equal(before, TestSupport.StateFingerprint(match.State));
        Assert.Empty(preview.DeterministicEvents);
        Assert.False(preview.ContainsRandom);
        Assert.NotNull(preview.Skill);
        Assert.NotNull(preview.EffectiveWeapon);
        Assert.Equal(new UnitId("a"), preview.Unit);
    }

    [Fact]
    public void RandomPreviewListsCandidatesWithoutMutatingStateOrConsumingRandom()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 52)
            .Unit("a", Side.Player0, "c06", 2, "w11")
            .Unit("e1", Side.Player1, "c05", 3, "w03", hp: 5, maxHp: 9)
            .Unit("e2", Side.Player1, "c07", 4, "w03", hp: 5, maxHp: 10)
            .Pending("a")
            .Build();

        var before = TestSupport.StateFingerprint(match.State);
        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(
            Side.Player0,
            new ActionPlan(ActionOrder.PrepFirst, PrepAction.None, CombatAction.Attack())));

        Assert.Equal(before, TestSupport.StateFingerprint(match.State));
        Assert.True(preview.ContainsRandom);
        Assert.Empty(preview.DeterministicEvents);
        Assert.Equal(new[] { new UnitId("e1"), new UnitId("e2") }, preview.AttackCandidates.ToArray());
        Assert.Equal(new WeaponDefId("w11"), preview.EffectiveWeapon!.Id);
        Assert.Equal(2, preview.AttackRange);
        Assert.Equal(2, preview.EffectiveWeapon.HitCount);
    }

    [Fact]
    public void PreviewReportsSkillCostAndPromotedWeaponAfterPrepHypothesis()
    {
        var match = new BattleBuilder(TestSupport.BaseContent, seed: 53)
            .Unit("a", Side.Player0, "c05", 2, "w04", reserveWeapon: "w05", hp: 5, maxHp: 9)
            .Unit("e1", Side.Player1, "c06", 3, "w05", hp: 6, maxHp: 8)
            .Pending("a")
            .Build();

        var preview = TestSupport.AssertPreviewSuccess(match.PreviewPlan(
            Side.Player0,
            new ActionPlan(ActionOrder.PrepFirst, PrepAction.Switch, CombatAction.Skill(new UnitId("a")))));

        Assert.Equal(new WeaponDefId("w05"), preview.EffectiveWeapon!.Id);
        Assert.Equal(new SkillId("sk_dagger"), preview.Skill!.Id);
        Assert.Equal(new WeaponInstanceId("a:reserve:w05"), preview.SkillWeaponInstanceId);
        Assert.Equal(new WeaponInstanceId("a:current:w04"), preview.SkillPromotedWeaponInstanceId);
        Assert.False(preview.ContainsRandom);
        Assert.Contains(preview.DeterministicEvents, e => e is WeaponSwitchedEvent);
        Assert.Contains(preview.DeterministicEvents, e => e is HealAppliedEvent);
        Assert.Contains(preview.DeterministicEvents, e => e is WeaponConsumedEvent);
    }
}

using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Engine;
using AtbDuel.Core.Rng;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

public sealed class PropertyTests
{
    [Fact]
    public void RandomPlayoutsMaintainInvariantsTerminateAndKeepPreviewPure()
    {
        var content = TestSupport.BaseContent;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var match = TestSupport.StartBattle(content, seed * 97 + 13);
            var chooser = new DeterministicRng(seed * 1009 + 7);
            var steps = 0;

            while (match.State.Phase != Phase.GameOver && steps < 5000)
            {
                ValidateInvariants(match.State, content);
                steps++;

                if (match.State.PendingAction is null)
                {
                    var tick = match.AdvanceTick();
                    Assert.True(tick.Success, $"seed={seed} step={steps} error={tick.Error}");
                    continue;
                }

                var active = match.State.FindUnit(match.State.PendingAction!.Value)!;
                var beforePreview = TestSupport.StateFingerprint(match.State);
                var plan = ChoosePlan(match, active, chooser);
                Assert.Equal(beforePreview, TestSupport.StateFingerprint(match.State));

                var submit = match.SubmitPlan(active.Owner, plan);
                Assert.True(submit.Success, $"seed={seed} step={steps} plan={plan} error={submit.Error}");
            }

            ValidateInvariants(match.State, content);
            Assert.Equal(Phase.GameOver, match.State.Phase);
            Assert.NotEqual(Winner.None, match.State.Winner);
            Assert.True(steps < 5000, $"seed={seed} 未在步数上限内结束。");
        }
    }

    private static ActionPlan ChoosePlan(DuelMatch match, UnitState active, DeterministicRng chooser)
    {
        var plans = new List<ActionPlan>();
        var prepOptions = new List<PrepAction> { PrepAction.None };
        if (active.ReserveWeapon is not null)
            prepOptions.Add(PrepAction.Switch);
        foreach (var ally in match.State.Units)
        {
            if (ally.Dead || ally.Owner != active.Owner || ally.Id == active.Id)
                continue;
            if (Math.Abs(ally.Cell - active.Cell) == 1)
                prepOptions.Add(PrepAction.Swap(ally.Id));
        }

        foreach (var order in new[] { ActionOrder.PrepFirst, ActionOrder.CombatFirst })
        {
            foreach (var prep in prepOptions)
            {
                var basePlan = new ActionPlan(order, prep, CombatAction.None);
                var basePreview = match.PreviewPlan(active.Owner, basePlan);
                if (!basePreview.Success)
                    continue;

                var preview = basePreview.Preview!;
                var combatOptions = new List<CombatAction> { CombatAction.None };
                var attackMode = preview.EffectiveWeapon?.TargetMode ?? TargetMode.Single;
                if (attackMode == TargetMode.Single)
                {
                    foreach (var target in preview.AttackCandidates)
                        combatOptions.Add(CombatAction.Attack(target));
                }
                else
                {
                    combatOptions.Add(CombatAction.Attack());
                }

                if (preview.Skill is not null && preview.SkillCandidates.Count > 0)
                {
                    if (preview.Skill.TargetMode == TargetMode.Single)
                    {
                        foreach (var target in preview.SkillCandidates)
                            combatOptions.Add(CombatAction.Skill(target));
                    }
                    else
                    {
                        combatOptions.Add(CombatAction.Skill());
                    }
                }

                foreach (var combat in combatOptions)
                {
                    var plan = basePlan with { Combat = combat };
                    if (match.PreviewPlan(active.Owner, plan).Success)
                        plans.Add(plan);
                }
            }
        }

        Assert.NotEmpty(plans);
        return plans[chooser.NextInt(plans.Count)];
    }

    private static void ValidateInvariants(DuelState state, DuelContent content)
    {
        var ruleset = content.Ruleset;
        if (state.Phase == Phase.GameOver)
        {
            Assert.NotEqual(Winner.None, state.Winner);
            Assert.Null(state.PendingAction);
        }

        if (state.Phase != Phase.Battle)
            return;

        Assert.True(state.Round >= 1);
        Assert.True(state.TickCount >= 0);

        var cells = new HashSet<int>();
        var unitIds = new HashSet<UnitId>();
        var weaponIds = new HashSet<WeaponInstanceId>();

        foreach (var unit in state.Units)
        {
            Assert.True(unitIds.Add(unit.Id), $"重复 UnitId: {unit.Id}");
            Assert.True(ruleset.OwnsCell(unit.Owner, unit.Cell), $"单位 {unit.Id} 占用非己方格位 {unit.Cell}");
            Assert.True(cells.Add(unit.Cell), $"格位重复占用: {unit.Cell}");

            Assert.InRange(unit.Hp, 0, unit.MaxHp);
            if (unit.Dead)
                Assert.Equal(0, unit.Hp);
            else
                Assert.True(unit.Hp >= 1);

            if (!unit.Dead)
            {
                Assert.InRange(unit.Progress, 0, unit.TickCap);
                Assert.True(unit.TickCap >= 1);
                if (unit.Acted)
                    Assert.Equal(unit.TickCap, unit.Progress);
            }

            if (unit.CurrentWeapon is not null)
            {
                Assert.True(weaponIds.Add(unit.CurrentWeapon.Id));
                Assert.True(unit.CurrentWeapon.Revealed, $"当前武器 {unit.CurrentWeapon.Id} 必须公开。");
                Assert.True(content.TryWeapon(unit.CurrentWeapon.DefId, out _));
            }

            if (unit.ReserveWeapon is not null)
            {
                Assert.True(weaponIds.Add(unit.ReserveWeapon.Id));
                Assert.True(content.TryWeapon(unit.ReserveWeapon.DefId, out _));
            }

            if (unit.CurrentWeapon is not null && unit.ReserveWeapon is not null)
                Assert.NotEqual(unit.CurrentWeapon.DefId, unit.ReserveWeapon.DefId);
        }

        if (state.PendingAction is { } pending)
        {
            var active = state.FindUnit(pending);
            Assert.NotNull(active);
            Assert.False(active!.Dead);
            Assert.False(active.Acted);
            Assert.True(active.Progress >= active.TickCap);
        }

        Assert.Contains(state.Units, u => !u.Dead);
    }
}

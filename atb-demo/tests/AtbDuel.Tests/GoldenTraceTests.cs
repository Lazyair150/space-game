using System.Text;
using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Engine;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

public sealed class GoldenTraceTests
{
    private const ulong GoldenSeed = 20261215;

    [Fact]
    public void GoldenScriptedDuelTraceIsStable()
    {
        var actual = BuildTrace(GoldenSeed);
        var goldenPath = GoldenPath();
        Assert.True(File.Exists(goldenPath), $"缺少 golden 文件：{goldenPath}");
        var expected = File.ReadAllText(goldenPath).Replace("\r\n", "\n");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SameSeedAndCommandsProduceIdenticalTrace()
    {
        var first = BuildTrace(GoldenSeed);
        var second = BuildTrace(GoldenSeed);
        Assert.Equal(first, second);
    }

    internal static string BuildTrace(ulong seed)
    {
        var content = TestSupport.BaseContent;
        var match = DuelMatch.Create(content, seed);
        var events = new List<DuelEvent>();

        var p0 = match.SubmitSetup(Side.Player0, TestSupport.AutoSetup(content, match, Side.Player0));
        TestSupport.AssertSuccess(p0);
        events.AddRange(p0.Events);

        var p1 = match.SubmitSetup(Side.Player1, TestSupport.AutoSetup(content, match, Side.Player1));
        TestSupport.AssertSuccess(p1);
        events.AddRange(p1.Events);

        var begin = match.BeginBattle();
        TestSupport.AssertSuccess(begin);
        events.AddRange(begin.Events);

        var actions = 0;
        while (match.State.Phase != Phase.GameOver && actions < 300)
        {
            if (match.State.PendingAction is null)
            {
                var tick = match.AdvanceTick();
                TestSupport.AssertSuccess(tick);
                events.AddRange(tick.Events);
                continue;
            }

            var active = match.State.FindUnit(match.State.PendingAction!.Value)!;
            var plan = ChooseScriptedPlan(match, active);
            var result = match.SubmitPlan(active.Owner, plan);
            TestSupport.AssertSuccess(result);
            events.AddRange(result.Events);
            actions++;
        }

        Assert.Equal(Phase.GameOver, match.State.Phase);

        var sb = new StringBuilder();
        sb.Append("initialSeeds=").Append(seed).Append('\n');
        sb.Append("final=").Append(TestSupport.StateFingerprint(match.State)).Append('\n');
        foreach (var evt in events)
            sb.Append(TestSupport.DescribeEvent(evt)).Append('\n');
        return sb.ToString().Replace("\r\n", "\n");
    }

    private static ActionPlan ChooseScriptedPlan(DuelMatch match, UnitState active)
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

        // 脚本策略：优先有交战动作的计划，取最后一条合法项（确定性，非随机）。
        var combatPlan = plans.LastOrDefault(p => p.Combat.Kind != CombatKind.None);
        return combatPlan ?? ActionPlan.Empty;
    }

    public static string GoldenPath()
    {
        var packPath = TestSupport.ContentPackPath();
        var packDir = new DirectoryInfo(Path.GetDirectoryName(Path.GetDirectoryName(packPath)!)!);
        var root = packDir.Parent!.FullName;
        return Path.Combine(root, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt");
    }
}

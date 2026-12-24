using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// The frozen prototype trace remains an archival reference for movement, attacks and the
/// original weapon-consuming skill mechanic. The current design intentionally replaces that skill path
/// with owner-scoped SkillInstances and resource-backed order plans, so the old full-duel trace
/// is no longer a valid behavioral oracle for the current skill system.
/// </summary>
public sealed class PrototypeGoldenRegressionTests
{
    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "content", "base", "pack.json")) &&
                File.Exists(Path.Combine(dir.FullName, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Cannot locate atb-demo repository root from " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Historical_skill_trace_is_archival_not_the_current_skill_contract()
    {
        var root = FindRepositoryRoot();
        var fixture = PrototypeGoldenHarness.LoadStartingBattle(root);
        var trace = File.ReadAllText(Path.Combine(root, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt"));

        Assert.Equal(6, fixture.Units.Length);
        Assert.Contains("SkillCast", trace);
        Assert.Contains(
            ActionRegistry.Default.Definitions,
            definition => definition.ActionId == BaselineActions.CombatUseSkill);
        Assert.DoesNotContain(
            ActionRegistry.Default.Definitions,
            definition => definition.ActionId == "combat.skill");
    }

    [Fact]
    public void Prototype_starting_battle_fixture_is_deterministic()
    {
        var root = FindRepositoryRoot();
        var first = PrototypeGoldenHarness.LoadStartingBattle(root);
        var second = PrototypeGoldenHarness.LoadStartingBattle(root);

        Assert.Equal(first.Seed, second.Seed);
        Assert.Equal(first.Units, second.Units);
        Assert.Equal(
            first.Skills.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            second.Skills.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }
}

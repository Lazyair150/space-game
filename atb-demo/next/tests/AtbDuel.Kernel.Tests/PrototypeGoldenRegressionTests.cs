using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// R1.7 prototype regression: replays the frozen M0–M5 golden duel through the new kernel
/// and compares observable battle semantics. Only out-of-scope differences are excluded
/// (documented in docs/20-原型回归对照与差异清单.md).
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
    public void New_kernel_reproduces_frozen_prototype_golden_battle_semantics()
    {
        var summary = PrototypeGoldenHarness.Run(FindRepositoryRoot());

        Assert.Equal(65, summary.TickCommands);
        Assert.Equal(24, summary.ActionCommands);
        Assert.Equal(24, summary.ReadySelections);
        Assert.Equal(3, summary.IgnoredRandomTieBreaks);
        Assert.Equal(90, summary.FinalRevision);
    }

    [Fact]
    public void Prototype_golden_regression_is_deterministic()
    {
        var root = FindRepositoryRoot();
        var first = PrototypeGoldenHarness.Run(root);
        var second = PrototypeGoldenHarness.Run(root);

        Assert.Equal(first, second);
    }
}

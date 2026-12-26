using AtbDuel.Characters;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single compilation point from the public tempo environment concept to the kernel's internal
/// timing policy set. Kernel flow only reads the compiled policies, never the public model.
/// </summary>
internal static class TempoCompiler
{
    public static TimingPolicySet ToKernel(TempoDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new TimingPolicySet
        {
            Progress = new TempoTickProgressPolicy(definition.ProgressPerTick, definition.AllowReschedule),
            ReadySelection = new TempoReadySelectionPolicy(ToKernelTieBreak(definition.TieBreak)),
        };
    }

    private static TieBreakMode ToKernelTieBreak(TempoTieBreak tieBreak) => tieBreak switch
    {
        TempoTieBreak.Random => TieBreakMode.Random,
        TempoTieBreak.LowestUnitId => TieBreakMode.LowestUnitId,
        TempoTieBreak.HighestUnitId => TieBreakMode.HighestUnitId,
        _ => throw new ArgumentOutOfRangeException(nameof(tieBreak), "Unknown tempo tie-break."),
    };
}

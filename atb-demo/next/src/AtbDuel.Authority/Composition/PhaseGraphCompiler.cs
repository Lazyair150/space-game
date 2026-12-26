using AtbDuel.Characters;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single compilation point from the public phase graph environment concept to the kernel's
/// internal runtime graph. Kernel flow only reads the compiled layout, never the public model.
/// </summary>
internal static class PhaseGraphCompiler
{
    public static PhaseGraphLayout ToKernel(PhaseGraphDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var nodes = definition.Phases
            .Select(node => new PhaseNode(
                node.Id,
                node.Name,
                ToKernelCapabilities(node.Capabilities)))
            .ToArray();
        var transitions = definition.Transitions
            .Select(transition => new PhaseTransition(
                transition.FromPhaseId,
                transition.ToPhaseId,
                ToKernelTrigger(transition.Trigger)))
            .ToArray();
        return new PhaseGraphLayout(definition.Id, definition.InitialPhaseId, nodes, transitions);
    }

    private static KernelPhaseCapability ToKernelCapabilities(PhaseCapability capabilities)
    {
        var result = KernelPhaseCapability.None;
        if (capabilities.HasFlag(PhaseCapability.Configure))
        {
            result |= KernelPhaseCapability.Configure;
        }

        if (capabilities.HasFlag(PhaseCapability.Combat))
        {
            result |= KernelPhaseCapability.Combat;
        }

        if (capabilities.HasFlag(PhaseCapability.Terminal))
        {
            result |= KernelPhaseCapability.Terminal;
        }

        return result;
    }

    private static KernelPhaseTrigger ToKernelTrigger(PhaseTrigger trigger) => trigger switch
    {
        PhaseTrigger.BeginBattle => KernelPhaseTrigger.BeginBattle,
        PhaseTrigger.OutcomeDecided => KernelPhaseTrigger.OutcomeDecided,
        _ => throw new ArgumentOutOfRangeException(nameof(trigger), "Unknown phase trigger."),
    };
}

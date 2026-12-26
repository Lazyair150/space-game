using AtbDuel.Characters;

namespace AtbDuel.Authority;

/// <summary>
/// Single point exposing concept signatures to the Host catalog. Signatures are derived from
/// the same compiled layouts that feed the kernel and the replay configuration digest, so the
/// catalog never keeps a second copy of concept semantics.
/// </summary>
public static class ConceptSignatures
{
    public static string Battlefield(BattlefieldDefinition definition)
        => BattlefieldCompiler.ToKernel(definition).Signature;

    public static string PhaseGraph(PhaseGraphDefinition definition)
        => PhaseGraphCompiler.ToKernel(definition).Signature;

    public static string Tempo(TempoDefinition definition)
        => $"tempo:{definition.Id}:{definition.ProgressPerTick}:{definition.TieBreak}:{definition.AllowReschedule}";

    public static string Visibility(VisibilityDefinition definition)
        => VisibilityCompiler.ToKernel(definition).Signature;

    public static string RuleSet(RuleSetDefinition definition)
        => RuleCompiler.ToKernel(definition).Signature;

    public static string Protocol(PreparationProtocolDefinition definition)
        => definition.Signature;
}

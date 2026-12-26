using System.Globalization;
using System.Text;

namespace AtbDuel.Kernel;

/// <summary>Capability port a kernel phase grants; flow asks the phase graph, never a phase name.</summary>
[Flags]
internal enum KernelPhaseCapability
{
    None = 0,
    Configure = 1,
    Combat = 2,
    Terminal = 4,
}

/// <summary>Named cause requesting a phase transition inside the kernel phase graph.</summary>
internal enum KernelPhaseTrigger
{
    BeginBattle = 0,
    OutcomeDecided = 1,
}

internal sealed record PhaseNode(string Id, string Name, KernelPhaseCapability Capabilities);

internal sealed record PhaseTransition(string FromPhaseId, string ToPhaseId, KernelPhaseTrigger Trigger);

/// <summary>
/// Kernel runtime form of the phase graph environment concept. Owns phase nodes with their
/// capability ports, trigger-keyed transitions and a deterministic signature used by
/// configuration digests and replay validation. Flow asks this layout for capabilities and
/// transition targets instead of comparing a hard-coded phase enum.
/// </summary>
internal sealed class PhaseGraphLayout
{
    private const KernelPhaseCapability KnownCapabilities =
        KernelPhaseCapability.Configure | KernelPhaseCapability.Combat | KernelPhaseCapability.Terminal;

    private readonly Dictionary<string, PhaseNode> _phases;
    private readonly Dictionary<(string FromPhaseId, KernelPhaseTrigger Trigger), PhaseTransition> _transitions;

    public PhaseGraphLayout(
        string id,
        string initialPhaseId,
        IReadOnlyList<PhaseNode> phases,
        IReadOnlyList<PhaseTransition> transitions)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Phase graph id is required.", nameof(id));
        if (string.IsNullOrWhiteSpace(initialPhaseId))
            throw new ArgumentException("Initial phase id is required.", nameof(initialPhaseId));
        ArgumentNullException.ThrowIfNull(phases);
        ArgumentNullException.ThrowIfNull(transitions);
        if (phases.Count == 0)
            throw new ArgumentException("A phase graph requires at least one phase.", nameof(phases));

        _phases = new Dictionary<string, PhaseNode>(StringComparer.Ordinal);
        var copiedNodes = new List<PhaseNode>(phases.Count);
        foreach (var node in phases)
        {
            if (node is null)
                throw new ArgumentException("Phase nodes must not be null.", nameof(phases));
            if (string.IsNullOrWhiteSpace(node.Id))
                throw new ArgumentException("Phase node id is required.", nameof(phases));
            if (string.IsNullOrWhiteSpace(node.Name))
                throw new ArgumentException($"Phase node '{node.Id}' requires a name.", nameof(phases));
            if ((node.Capabilities & ~KnownCapabilities) != 0)
                throw new ArgumentException($"Phase '{node.Id}' declares unknown capabilities.", nameof(phases));
            if (node.Capabilities.HasFlag(KernelPhaseCapability.Terminal)
                && (node.Capabilities.HasFlag(KernelPhaseCapability.Configure) || node.Capabilities.HasFlag(KernelPhaseCapability.Combat)))
            {
                throw new ArgumentException(
                    $"Terminal phase '{node.Id}' cannot accept configure or combat commands.",
                    nameof(phases));
            }

            if (!_phases.TryAdd(node.Id, node))
                throw new ArgumentException($"Duplicate phase id '{node.Id}'.", nameof(phases));
            copiedNodes.Add(node);
        }

        if (!_phases.TryGetValue(initialPhaseId, out var initial))
            throw new ArgumentException($"Initial phase '{initialPhaseId}' is not declared.", nameof(initialPhaseId));
        if (initial.Capabilities.HasFlag(KernelPhaseCapability.Terminal))
            throw new ArgumentException($"Initial phase '{initialPhaseId}' cannot be terminal.", nameof(initialPhaseId));

        _transitions = new Dictionary<(string, KernelPhaseTrigger), PhaseTransition>();
        var copiedTransitions = new List<PhaseTransition>(transitions.Count);
        foreach (var transition in transitions)
        {
            if (transition is null)
                throw new ArgumentException("Phase transitions must not be null.", nameof(transitions));
            if (!Enum.IsDefined(transition.Trigger))
                throw new ArgumentException($"Unknown phase trigger '{transition.Trigger}'.", nameof(transitions));
            if (string.IsNullOrWhiteSpace(transition.FromPhaseId) || !_phases.TryGetValue(transition.FromPhaseId, out var from))
                throw new ArgumentException($"Transition source phase '{transition.FromPhaseId}' is not declared.", nameof(transitions));
            if (string.IsNullOrWhiteSpace(transition.ToPhaseId) || !_phases.TryGetValue(transition.ToPhaseId, out var to))
                throw new ArgumentException($"Transition target phase '{transition.ToPhaseId}' is not declared.", nameof(transitions));
            if (string.Equals(transition.FromPhaseId, transition.ToPhaseId, StringComparison.Ordinal))
                throw new ArgumentException($"Phase '{transition.FromPhaseId}' cannot transition to itself.", nameof(transitions));
            if (!_transitions.TryAdd((transition.FromPhaseId, transition.Trigger), transition))
                throw new ArgumentException(
                    $"Phase '{transition.FromPhaseId}' declares more than one '{transition.Trigger}' transition.",
                    nameof(transitions));

            switch (transition.Trigger)
            {
                case KernelPhaseTrigger.BeginBattle when !from.Capabilities.HasFlag(KernelPhaseCapability.Configure):
                    throw new ArgumentException(
                        $"Begin-battle transition source '{from.Id}' requires the Configure capability.",
                        nameof(transitions));
                case KernelPhaseTrigger.BeginBattle when !to.Capabilities.HasFlag(KernelPhaseCapability.Combat):
                    throw new ArgumentException(
                        $"Begin-battle transition target '{to.Id}' requires the Combat capability.",
                        nameof(transitions));
                case KernelPhaseTrigger.OutcomeDecided when !from.Capabilities.HasFlag(KernelPhaseCapability.Combat):
                    throw new ArgumentException(
                        $"Outcome transition source '{from.Id}' requires the Combat capability.",
                        nameof(transitions));
                case KernelPhaseTrigger.OutcomeDecided when !to.Capabilities.HasFlag(KernelPhaseCapability.Terminal):
                    throw new ArgumentException(
                        $"Outcome transition target '{to.Id}' requires the Terminal capability.",
                        nameof(transitions));
            }

            copiedTransitions.Add(transition);
        }

        foreach (var node in copiedNodes)
        {
            if (node.Capabilities.HasFlag(KernelPhaseCapability.Terminal)
                && _transitions.Keys.Any(key => key.FromPhaseId == node.Id))
            {
                throw new ArgumentException($"Terminal phase '{node.Id}' cannot have outgoing transitions.", nameof(transitions));
            }

            if (node.Capabilities.HasFlag(KernelPhaseCapability.Combat)
                && !_transitions.ContainsKey((node.Id, KernelPhaseTrigger.OutcomeDecided)))
            {
                throw new ArgumentException(
                    $"Combat phase '{node.Id}' requires an OutcomeDecided transition.",
                    nameof(transitions));
            }
        }

        Id = id;
        InitialPhaseId = initialPhaseId;
        Phases = Array.AsReadOnly(copiedNodes.ToArray());
        Transitions = Array.AsReadOnly(copiedTransitions.ToArray());
        Signature = BuildSignature();
    }

    public string Id { get; }

    public string InitialPhaseId { get; }

    public IReadOnlyList<PhaseNode> Phases { get; }

    public IReadOnlyList<PhaseTransition> Transitions { get; }

    /// <summary>Deterministic description of structure and capabilities; display names are excluded.</summary>
    public string Signature { get; }

    public static PhaseGraphLayout Default { get; } = Standard();

    public static PhaseGraphLayout Standard() => new(
        "standard",
        "Setup",
        [
            new PhaseNode("Setup", "Setup", KernelPhaseCapability.Configure),
            new PhaseNode("Battle", "Battle", KernelPhaseCapability.Combat),
            new PhaseNode("GameOver", "GameOver", KernelPhaseCapability.Terminal),
        ],
        [
            new PhaseTransition("Setup", "Battle", KernelPhaseTrigger.BeginBattle),
            new PhaseTransition("Battle", "GameOver", KernelPhaseTrigger.OutcomeDecided),
        ]);

    public PhaseNode? FindPhase(string? phaseId)
        => !string.IsNullOrEmpty(phaseId) && _phases.TryGetValue(phaseId, out var node) ? node : null;

    public bool Allows(string? phaseId, KernelPhaseCapability capability)
        => FindPhase(phaseId) is { } node && (node.Capabilities & capability) == capability;

    public bool IsTerminal(string? phaseId) => Allows(phaseId, KernelPhaseCapability.Terminal);

    public bool TryTransition(string? fromPhaseId, KernelPhaseTrigger trigger, out string toPhaseId)
    {
        if (!string.IsNullOrEmpty(fromPhaseId)
            && _transitions.TryGetValue((fromPhaseId, trigger), out var transition))
        {
            toPhaseId = transition.ToPhaseId;
            return true;
        }

        toPhaseId = string.Empty;
        return false;
    }

    private string BuildSignature()
    {
        var builder = new StringBuilder();
        builder.Append(Id).Append("|initial:").Append(InitialPhaseId).Append("|phases:");
        foreach (var node in Phases.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            builder.Append(node.Id).Append(':')
                .Append(((int)node.Capabilities).ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        builder.Append("|transitions:");
        foreach (var transition in Transitions
                     .OrderBy(item => item.FromPhaseId, StringComparer.Ordinal)
                     .ThenBy(item => (int)item.Trigger))
        {
            builder.Append(transition.FromPhaseId).Append('>')
                .Append(transition.ToPhaseId).Append('@')
                .Append(((int)transition.Trigger).ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        return builder.ToString();
    }
}

namespace AtbDuel.Characters;

/// <summary>
/// Capability port granted by a phase node. Rules ask what the current phase allows instead of
/// comparing phase names, so replacing the graph changes flow without touching kernel or
/// authority code.
/// </summary>
[Flags]
public enum PhaseCapability
{
    None = 0,

    /// <summary>Configuration commands are accepted (register order abilities, begin battle).</summary>
    Configure = 1,

    /// <summary>Combat commands, the action pipeline and round settlement are active.</summary>
    Combat = 2,

    /// <summary>No further commands are accepted; the encounter has ended.</summary>
    Terminal = 4,
}

/// <summary>Named cause that requests a transition in a phase graph.</summary>
public enum PhaseTrigger
{
    /// <summary>The begin-battle command moves the match out of its configuration phase.</summary>
    BeginBattle = 0,

    /// <summary>The round outcome policy reported a decided outcome.</summary>
    OutcomeDecided = 1,
}

/// <summary>One immutable phase node of a phase graph: identity, display name and capability port.</summary>
public sealed record PhaseNodeDefinition(string Id, string Name, PhaseCapability Capabilities);

/// <summary>One directed transition of a phase graph, keyed by its source phase and trigger.</summary>
public sealed record PhaseTransitionDefinition(string FromPhaseId, string ToPhaseId, PhaseTrigger Trigger);

/// <summary>
/// Environment concept: phase graph. Declares the phases an encounter moves through, the
/// capabilities each phase grants, and the allowed transitions keyed by triggers. Kernel flow
/// asks this concept for capabilities and transition targets instead of comparing a hard-coded
/// phase enum, so replacing the graph changes the encounter's stage structure without changing
/// flow code.
/// </summary>
public sealed class PhaseGraphDefinition
{
    private const PhaseCapability KnownCapabilities =
        PhaseCapability.Configure | PhaseCapability.Combat | PhaseCapability.Terminal;

    private readonly Dictionary<string, PhaseNodeDefinition> _phases;
    private readonly Dictionary<(string FromPhaseId, PhaseTrigger Trigger), PhaseTransitionDefinition> _transitions;

    public PhaseGraphDefinition(
        string id,
        string initialPhaseId,
        IReadOnlyList<PhaseNodeDefinition> phases,
        IReadOnlyList<PhaseTransitionDefinition> transitions)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Phase graph id is required.", nameof(id));
        if (string.IsNullOrWhiteSpace(initialPhaseId))
            throw new ArgumentException("Initial phase id is required.", nameof(initialPhaseId));
        ArgumentNullException.ThrowIfNull(phases);
        ArgumentNullException.ThrowIfNull(transitions);
        if (phases.Count == 0)
            throw new ArgumentException("A phase graph requires at least one phase.", nameof(phases));

        _phases = new Dictionary<string, PhaseNodeDefinition>(StringComparer.Ordinal);
        var copiedNodes = new List<PhaseNodeDefinition>(phases.Count);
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
            if (node.Capabilities.HasFlag(PhaseCapability.Terminal)
                && (node.Capabilities.HasFlag(PhaseCapability.Configure) || node.Capabilities.HasFlag(PhaseCapability.Combat)))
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
        if (initial.Capabilities.HasFlag(PhaseCapability.Terminal))
            throw new ArgumentException($"Initial phase '{initialPhaseId}' cannot be terminal.", nameof(initialPhaseId));

        _transitions = new Dictionary<(string, PhaseTrigger), PhaseTransitionDefinition>();
        var copiedTransitions = new List<PhaseTransitionDefinition>(transitions.Count);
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
                case PhaseTrigger.BeginBattle when !from.Capabilities.HasFlag(PhaseCapability.Configure):
                    throw new ArgumentException(
                        $"Begin-battle transition source '{from.Id}' requires the Configure capability.",
                        nameof(transitions));
                case PhaseTrigger.BeginBattle when !to.Capabilities.HasFlag(PhaseCapability.Combat):
                    throw new ArgumentException(
                        $"Begin-battle transition target '{to.Id}' requires the Combat capability.",
                        nameof(transitions));
                case PhaseTrigger.OutcomeDecided when !from.Capabilities.HasFlag(PhaseCapability.Combat):
                    throw new ArgumentException(
                        $"Outcome transition source '{from.Id}' requires the Combat capability.",
                        nameof(transitions));
                case PhaseTrigger.OutcomeDecided when !to.Capabilities.HasFlag(PhaseCapability.Terminal):
                    throw new ArgumentException(
                        $"Outcome transition target '{to.Id}' requires the Terminal capability.",
                        nameof(transitions));
            }

            copiedTransitions.Add(transition);
        }

        foreach (var node in copiedNodes)
        {
            if (node.Capabilities.HasFlag(PhaseCapability.Terminal) && _transitions.Keys.Any(key => key.FromPhaseId == node.Id))
            {
                throw new ArgumentException($"Terminal phase '{node.Id}' cannot have outgoing transitions.", nameof(transitions));
            }

            if (node.Capabilities.HasFlag(PhaseCapability.Combat)
                && !_transitions.ContainsKey((node.Id, PhaseTrigger.OutcomeDecided)))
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
    }

    public string Id { get; }

    public string InitialPhaseId { get; }

    public IReadOnlyList<PhaseNodeDefinition> Phases { get; }

    public IReadOnlyList<PhaseTransitionDefinition> Transitions { get; }

    public PhaseNodeDefinition InitialPhase => _phases[InitialPhaseId];

    public PhaseNodeDefinition? FindPhase(string? phaseId)
        => !string.IsNullOrEmpty(phaseId) && _phases.TryGetValue(phaseId, out var node) ? node : null;

    /// <summary>Whether the phase node declares every capability in <paramref name="capability"/>.</summary>
    public bool Allows(string? phaseId, PhaseCapability capability)
        => FindPhase(phaseId) is { } node && (node.Capabilities & capability) == capability;

    public bool IsTerminal(string? phaseId) => Allows(phaseId, PhaseCapability.Terminal);

    /// <summary>Resolves the single target phase for a trigger from a source phase; false when undeclared.</summary>
    public bool TryTransition(string? fromPhaseId, PhaseTrigger trigger, out string toPhaseId)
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

    /// <summary>The baseline three-phase encounter: Setup (configure) → Battle (combat) → GameOver (terminal).</summary>
    public static PhaseGraphDefinition Standard { get; } = new(
        "standard",
        "Setup",
        [
            new PhaseNodeDefinition("Setup", "Setup", PhaseCapability.Configure),
            new PhaseNodeDefinition("Battle", "Battle", PhaseCapability.Combat),
            new PhaseNodeDefinition("GameOver", "GameOver", PhaseCapability.Terminal),
        ],
        [
            new PhaseTransitionDefinition("Setup", "Battle", PhaseTrigger.BeginBattle),
            new PhaseTransitionDefinition("Battle", "GameOver", PhaseTrigger.OutcomeDecided),
        ]);
}

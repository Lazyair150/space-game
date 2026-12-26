namespace AtbDuel.Characters;

/// <summary>Node ids of the preparation protocol's own lifecycle, distinct from battle phase graph ids.</summary>
public enum PreparationNode
{
    PreparingPlayer0 = 0,
    PreparingPlayer1 = 1,
    Revealed = 2,
    Consumed = 3,
}

/// <summary>Capability ports exposed by one preparation protocol node.</summary>
public enum PreparationCapability
{
    DraftPlayer0 = 0,
    DraftPlayer1 = 1,
    Reveal = 2,
    Consumed = 3,
}

/// <summary>Events that move the preparation protocol along one of its declared transitions.</summary>
public enum PreparationTrigger
{
    LockPlayer0 = 0,
    LockPlayer1 = 1,
    Compile = 2,
}

public sealed record PreparationNodeDefinition(
    PreparationNode Id,
    IReadOnlyList<PreparationCapability> Capabilities);

public sealed record PreparationTransitionDefinition(
    PreparationNode From,
    PreparationTrigger Trigger,
    PreparationNode To);

/// <summary>
/// Environment concept: the pre-battle preparation protocol lifecycle. It is a separate graph
/// from the match's phase graph because private drafting and revelation have their own seat
/// capabilities. Preparation flow asks this concept which seat may draft and which transition
/// follows a lock or compile instead of comparing lifecycle enum names.
/// </summary>
public sealed class PreparationProtocolDefinition
{
    private readonly Dictionary<PreparationNode, HashSet<PreparationCapability>> _capabilities;
    private readonly Dictionary<(PreparationNode From, PreparationTrigger Trigger), PreparationNode> _transitions;

    public PreparationProtocolDefinition(
        string id,
        PreparationNode initial,
        IReadOnlyList<PreparationNodeDefinition> nodes,
        IReadOnlyList<PreparationTransitionDefinition> transitions)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Preparation protocol id is required.", nameof(id));
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(transitions);
        if (nodes.Count == 0)
            throw new ArgumentException("A preparation protocol requires at least one node.", nameof(nodes));

        _capabilities = new Dictionary<PreparationNode, HashSet<PreparationCapability>>();
        foreach (var node in nodes)
        {
            if (node is null)
                throw new ArgumentException("Preparation protocol nodes must not be null.", nameof(nodes));
            if (!Enum.IsDefined(node.Id))
                throw new ArgumentOutOfRangeException(nameof(nodes), "Unknown preparation node.");
            if (node.Capabilities is null)
                throw new ArgumentException($"Preparation node '{node.Id}' must declare its capabilities.", nameof(nodes));
            if (!_capabilities.TryAdd(node.Id, [.. node.Capabilities]))
                throw new ArgumentException($"Duplicate preparation node '{node.Id}'.", nameof(nodes));
            foreach (var capability in node.Capabilities)
            {
                if (!Enum.IsDefined(capability))
                    throw new ArgumentOutOfRangeException(nameof(nodes), "Unknown preparation capability.");
            }
        }

        if (!_capabilities.ContainsKey(initial))
            throw new ArgumentException("Initial preparation node must be declared.", nameof(initial));

        _transitions = new Dictionary<(PreparationNode, PreparationTrigger), PreparationNode>();
        foreach (var transition in transitions)
        {
            if (transition is null)
                throw new ArgumentException("Preparation transitions must not be null.", nameof(transitions));
            if (!Enum.IsDefined(transition.Trigger))
                throw new ArgumentOutOfRangeException(nameof(transitions), "Unknown preparation trigger.");
            if (!_capabilities.ContainsKey(transition.From) || !_capabilities.ContainsKey(transition.To))
                throw new ArgumentException("Preparation transition references an undeclared node.", nameof(transitions));
            if (!_transitions.TryAdd((transition.From, transition.Trigger), transition.To))
                throw new ArgumentException($"Duplicate preparation transition from '{transition.From}' on '{transition.Trigger}'.", nameof(transitions));
        }

        Id = id;
        Initial = initial;
        Nodes = Array.AsReadOnly(nodes.ToArray());
        Transitions = Array.AsReadOnly(transitions.ToArray());
    }

    public string Id { get; }
    public PreparationNode Initial { get; }
    public IReadOnlyList<PreparationNodeDefinition> Nodes { get; }
    public IReadOnlyList<PreparationTransitionDefinition> Transitions { get; }

    public bool Allows(PreparationNode node, PreparationCapability capability)
        => _capabilities.TryGetValue(node, out var capabilities) && capabilities.Contains(capability);

    public bool TryNext(PreparationNode node, PreparationTrigger trigger, out PreparationNode next)
        => _transitions.TryGetValue((node, trigger), out next);

    /// <summary>Executes a declared transition; an undeclared trigger is a composition error.</summary>
    public PreparationNode Next(PreparationNode node, PreparationTrigger trigger)
        => TryNext(node, trigger, out var next)
            ? next
            : throw new InvalidOperationException($"Preparation protocol '{Id}' has no '{trigger}' transition from '{node}'.");

    public string Signature
    {
        get
        {
            var nodes = Nodes
                .OrderBy(node => node.Id)
                .Select(node => $"{node.Id}[{string.Join("+", node.Capabilities.OrderBy(c => c))}]");
            var edges = Transitions
                .OrderBy(edge => edge.From)
                .ThenBy(edge => edge.Trigger)
                .Select(edge => $"{edge.From}:{edge.Trigger}>{edge.To}");
            return $"{Id}|{Initial}|{string.Join(",", nodes)}|{string.Join(",", edges)}";
        }
    }

    public static PreparationProtocolDefinition Standard { get; } = new(
        "hot-seat-two-drafts",
        PreparationNode.PreparingPlayer0,
        [
            new PreparationNodeDefinition(PreparationNode.PreparingPlayer0, [PreparationCapability.DraftPlayer0]),
            new PreparationNodeDefinition(PreparationNode.PreparingPlayer1, [PreparationCapability.DraftPlayer1]),
            new PreparationNodeDefinition(PreparationNode.Revealed, [PreparationCapability.Reveal]),
            new PreparationNodeDefinition(PreparationNode.Consumed, [PreparationCapability.Consumed]),
        ],
        [
            new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.PreparingPlayer1),
            new PreparationTransitionDefinition(PreparationNode.PreparingPlayer1, PreparationTrigger.LockPlayer1, PreparationNode.Revealed),
            new PreparationTransitionDefinition(PreparationNode.Revealed, PreparationTrigger.Compile, PreparationNode.Consumed),
        ]);
}

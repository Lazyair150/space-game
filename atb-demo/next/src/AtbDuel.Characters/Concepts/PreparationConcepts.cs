namespace AtbDuel.Characters;

/// <summary>准备协议自身生命周期的节点 ID，与战斗阶段图的节点 ID 相互独立。</summary>
public enum PreparationNode
{
    PreparingPlayer0 = 0,
    PreparingPlayer1 = 1,
    Revealed = 2,
    Consumed = 3,
}

/// <summary>准备协议节点对外开放的能力端口。</summary>
public enum PreparationCapability
{
    DraftPlayer0 = 0,
    DraftPlayer1 = 1,
    Reveal = 2,
    Consumed = 3,
}

/// <summary>推动准备协议沿已声明转换前进的事件。</summary>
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
/// 环境概念：战前准备协议生命周期。它与对局阶段图是两张独立的图，
/// 因为私有草稿和揭示流程具有独立的席位
/// 能力。准备流程通过该概念查询当前允许哪个席位编辑草稿，以及锁定或
/// 编译后应执行哪条转换，而不是比较生命周期枚举名称。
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
        var copiedNodes = new List<PreparationNodeDefinition>(nodes.Count);
        foreach (var node in nodes)
        {
            if (node is null)
                throw new ArgumentException("Preparation protocol nodes must not be null.", nameof(nodes));
            if (!Enum.IsDefined(node.Id))
                throw new ArgumentOutOfRangeException(nameof(nodes), "Unknown preparation node.");
            if (node.Capabilities is null)
                throw new ArgumentException($"Preparation node '{node.Id}' must declare its capabilities.", nameof(nodes));

            var frozenNode = node with
            {
                Capabilities = Array.AsReadOnly(node.Capabilities.ToArray()),
            };
            if (!_capabilities.TryAdd(frozenNode.Id, [.. frozenNode.Capabilities]))
                throw new ArgumentException($"Duplicate preparation node '{frozenNode.Id}'.", nameof(nodes));
            foreach (var capability in frozenNode.Capabilities)
            {
                if (!Enum.IsDefined(capability))
                    throw new ArgumentOutOfRangeException(nameof(nodes), "Unknown preparation capability.");
            }

            copiedNodes.Add(frozenNode);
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
        Nodes = Array.AsReadOnly(copiedNodes.ToArray());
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

    /// <summary>执行已声明的转换；未声明的触发器属于组合配置错误。</summary>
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

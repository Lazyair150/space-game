namespace AtbDuel.Characters;

/// <summary>
/// 阶段节点授予的能力端口。规则查询当前阶段允许执行什么，
/// 而不是比较阶段名称；因此替换阶段图即可改变流程，无需修改内核或
/// Authority 代码。
/// </summary>
[Flags]
public enum PhaseCapability
{
    None = 0,

    /// <summary>允许配置命令（注册订单能力、开始战斗）。</summary>
    Configure = 1,

    /// <summary>战斗命令、行动管线和回合结算处于启用状态。</summary>
    Combat = 2,

    /// <summary>不再接受新命令；本场对局已经结束。</summary>
    Terminal = 4,
}

/// <summary>请求阶段图执行转换的具名起因。</summary>
public enum PhaseTrigger
{
    /// <summary>BeginBattle 命令使对局离开配置阶段。</summary>
    BeginBattle = 0,

    /// <summary>回合结果策略报告了已确定的对局结果。</summary>
    OutcomeDecided = 1,
}

/// <summary>阶段图中的一个不可变阶段节点：包含身份、显示名称和能力端口。</summary>
public sealed record PhaseNodeDefinition(string Id, string Name, PhaseCapability Capabilities);

/// <summary>阶段图中的一条有向转换，以来源阶段和触发器作为键。</summary>
public sealed record PhaseTransitionDefinition(string FromPhaseId, string ToPhaseId, PhaseTrigger Trigger);

/// <summary>
/// 环境概念：阶段图。声明一场对局经历的阶段、
/// 每个阶段授予的能力，以及由触发器索引的合法转换。内核流程
/// 通过该概念查询能力和转换目标，而不是比较硬编码的
/// 阶段枚举；因此替换阶段图即可改变对局阶段结构，而无需修改
/// 流程代码。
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

    /// <summary>阶段节点是否声明了 <paramref name="capability"/> 中的全部能力。</summary>
    public bool Allows(string? phaseId, PhaseCapability capability)
        => FindPhase(phaseId) is { } node && (node.Capabilities & capability) == capability;

    public bool IsTerminal(string? phaseId) => Allows(phaseId, PhaseCapability.Terminal);

    /// <summary>根据来源阶段和触发器解析唯一目标阶段；未声明时返回 false。</summary>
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

    /// <summary>基线三阶段对局：Setup（配置）→ Battle（战斗）→ GameOver（终态）。</summary>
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

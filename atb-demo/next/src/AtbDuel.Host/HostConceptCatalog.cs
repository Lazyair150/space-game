using AtbDuel.Authority;
using AtbDuel.Characters;

namespace AtbDuel.Host;

/// <summary>One selectable concept in the Host's read-only concept catalog.</summary>
public sealed record HostConceptDescriptor(
    string Slot,
    string Id,
    string Name,
    string Description,
    string Signature,
    IReadOnlyList<string> Capabilities);

/// <summary>
/// Complete concept selection for one encounter. Absence of a slot in a write request means
/// "keep the current concept", never "clear the concept".
/// </summary>
public sealed record HostConceptSelection(
    BattlefieldDefinition Battlefield,
    PhaseGraphDefinition PhaseGraph,
    TempoDefinition Tempo,
    VisibilityDefinition Visibility,
    RuleSetDefinition RuleSet,
    PreparationProtocolDefinition Protocol);

/// <summary>Viewer-safe summary of the concepts currently bound to the Host session.</summary>
public sealed record HostConceptStateDto(
    IReadOnlyDictionary<string, string> Ids,
    IReadOnlyDictionary<string, string> Signatures);

/// <summary>Write payload for POST /api/concepts. The browser never submits concept definitions.</summary>
public sealed class HostConceptSelectionRequest
{
    public long? Revision { get; init; }
    public string? Battlefield { get; init; }
    public string? PhaseGraph { get; init; }
    public string? Tempo { get; init; }
    public string? Visibility { get; init; }
    public string? RuleSet { get; init; }
    public string? Protocol { get; init; }
}

public sealed record HostConceptResponse(
    bool Accepted,
    string? Reject,
    HostStateDto State);

/// <summary>
/// Read-only registry of every concept the Web UI may select. All entries are concrete
/// instances of the public concept classes; the Host never accepts raw layout or rule payloads.
/// </summary>
public static class HostConceptCatalog
{
    public const string BattlefieldSlot = "battlefield";
    public const string PhaseGraphSlot = "phaseGraph";
    public const string TempoSlot = "tempo";
    public const string VisibilitySlot = "visibility";
    public const string RuleSetSlot = "ruleSet";
    public const string ProtocolSlot = "protocol";

    private static readonly BattlefieldDefinition Asymmetric = BuildAsymmetric();

    private static readonly PreparationProtocolDefinition PlayerTwoFirst = new(
        "player-two-first",
        PreparationNode.PreparingPlayer1,
        PreparationProtocolDefinition.Standard.Nodes,
        [
            new PreparationTransitionDefinition(PreparationNode.PreparingPlayer1, PreparationTrigger.LockPlayer1, PreparationNode.PreparingPlayer0),
            new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.Revealed),
            new PreparationTransitionDefinition(PreparationNode.Revealed, PreparationTrigger.Compile, PreparationNode.Consumed),
        ]);

    private static readonly (string Slot, string Id, string Name, string Description, object Concept)[] Entries =
    [
        (BattlefieldSlot, "standard", "标准三席线", "双方各 3 个阵地节点，阵位保持（可选前排压紧）。", BattlefieldDefinition.Standard),
        (BattlefieldSlot, "duel", "一对一", "双方各 1 个阵地节点；准备席容量随之收缩。", BattlefieldDefinition.Duel()),
        (BattlefieldSlot, "duo", "二对二", "双方各 2 个阵地节点。", BattlefieldDefinition.Linear(2)),
        (BattlefieldSlot, "asymmetric", "非对称 2 对 1", "玩家一 2 个节点、玩家二 1 个节点，跨侧邻接。", Asymmetric),
        (BattlefieldSlot, "connected-1v1", "连通一对一", "2 个连通格位，中线开放；跨侧空格可进入，敌占格禁止进入。", BattlefieldDefinition.ConnectedLinear(1, 1)),
        (BattlefieldSlot, "connected-3v3", "连通三对三", "6 个连通格位，中线开放；允许跨侧机动与中心格覆盖。", BattlefieldDefinition.ConnectedLinear(3, 3)),
        (BattlefieldSlot, "connected-4v5", "连通四对五", "玩家一 4 席、玩家二 5 席，共 9 个连通格位。", BattlefieldDefinition.ConnectedLinear(4, 5)),
        (BattlefieldSlot, "connected-5v5", "连通五对五", "双方各 5 席，共 10 个连通格位，支持长直线滑块。", BattlefieldDefinition.ConnectedLinear(5, 5)),
        (BattlefieldSlot, "connected-1v5", "连通一对五", "玩家一 1 席、玩家二 5 席，共 6 个连通格位。", BattlefieldDefinition.ConnectedLinear(1, 5)),

        (PhaseGraphSlot, "standard", "标准阶段图", "Setup → Battle → GameOver，按能力端口驱动迁移。", PhaseGraphDefinition.Standard),
        (PhaseGraphSlot, "duel-flow", "对决阶段图", "待战 → 对决 → 结束；使用自定义阶段 ID 验证界面不依赖固定阶段名称。", new PhaseGraphDefinition(
            "duel-flow",
            "ready",
            [
                new PhaseNodeDefinition("ready", "待战", PhaseCapability.Configure),
                new PhaseNodeDefinition("duel", "对决", PhaseCapability.Combat),
                new PhaseNodeDefinition("ended", "结束", PhaseCapability.Terminal),
            ],
            [
                new PhaseTransitionDefinition("ready", "duel", PhaseTrigger.BeginBattle),
                new PhaseTransitionDefinition("duel", "ended", PhaseTrigger.OutcomeDecided),
            ])),

        (TempoSlot, "standard", "标准节奏", "每 tick 1 点进度，随机平手，锁定目标。", TempoDefinition.Standard),
        (TempoSlot, "swift", "疾速节奏", "每 tick 2 点进度，随机平手，锁定目标。", new TempoDefinition("swift", progressPerTick: 2)),
        (TempoSlot, "deterministic", "确定平手", "每 tick 1 点进度，平手取最小单位号。", new TempoDefinition("deterministic", tieBreak: TempoTieBreak.LowestUnitId)),
        (TempoSlot, "reschedulable", "可重排节奏", "每 tick 1 点进度，允许重排待行动目标。", new TempoDefinition("reschedulable", allowReschedule: true)),

        (VisibilitySlot, "standard", "标准揭示", "当前武器公开，备用隐藏；使用与切换揭示。", VisibilityDefinition.Standard),
        (VisibilitySlot, "open", "全公开", "所有武器自开局公开，无隐藏预备。", new VisibilityDefinition("open", InitialWeaponVisibility.All, true, true)),
        (VisibilitySlot, "concealed", "全隐蔽", "开局不公开武器，使用与切换均不揭示。", new VisibilityDefinition("concealed", InitialWeaponVisibility.None, false, false)),
        (VisibilitySlot, "use-only", "仅使用揭示", "当前武器公开，备用隐藏；仅攻击时揭示。", new VisibilityDefinition("use-only", InitialWeaponVisibility.CurrentOnly, false, true)),

        (RuleSetSlot, "standard", "标准规则集", "全歼胜负 · 护甲吸收 · 阵位保持 · 徒手轻击。", RuleSetDefinition.Standard),
        (RuleSetSlot, "first-fall", "首倒即胜", "任一方首次倒下即判定胜负，其余保持标准。", new RuleSetDefinition(victory: VictoryDefinition.FirstFall)),
        (RuleSetSlot, "direct-hp", "直击生命", "跳过护甲吸收直接扣减 HP，其余保持标准。", new RuleSetDefinition(settlement: SettlementDefinition.DirectHp)),
        (RuleSetSlot, "compact-front-first", "前排压紧", "回合结束将存活单位按己方前排顺序压紧，其余保持标准。", new RuleSetDefinition(movement: MovementDefinition.CompactFrontFirst)),
        (RuleSetSlot, "no-unarmed", "禁止徒手", "空武器槽不产生徒手攻击，其余保持标准。", new RuleSetDefinition(unarmed: UnarmedDefinition.None)),
        (RuleSetSlot, "first-fall-direct-hp", "首倒直击", "首倒即胜 + 直击生命，其余保持标准。", new RuleSetDefinition(VictoryDefinition.FirstFall, SettlementDefinition.DirectHp)),

        (ProtocolSlot, "standard", "标准准备协议", "玩家一编成 → 玩家二编成 → 公开 → 编译消耗。", PreparationProtocolDefinition.Standard),
        (ProtocolSlot, "player-two-first", "玩家二先行协议", "玩家二编成 → 玩家一编成 → 公开 → 编译消耗；验证准备阶段由协议能力决定。", PlayerTwoFirst),
    ];

    public static HostConceptSelection Default { get; } = new(
        BattlefieldDefinition.Standard,
        PhaseGraphDefinition.Standard,
        TempoDefinition.Standard,
        VisibilityDefinition.Standard,
        RuleSetDefinition.Standard,
        PreparationProtocolDefinition.Standard);

    public static IReadOnlyList<HostConceptDescriptor> Descriptors { get; } = Entries
        .Select(entry => new HostConceptDescriptor(
            entry.Slot,
            entry.Id,
            entry.Name,
            entry.Description,
            Signature(entry.Slot, entry.Concept),
            DescribeCapabilities(entry.Slot, entry.Concept)))
        .ToArray();

    private static IReadOnlyList<string> DescribeCapabilities(string slot, object concept)
    {
        switch (slot)
        {
            case BattlefieldSlot:
            {
                var battlefield = (BattlefieldDefinition)concept;
                return
                [
                    $"阵地节点 {battlefield.Positions.Count}",
                    $"玩家一容量 {battlefield.SeatCapacity(BattlefieldSide.Player0)}",
                    $"玩家二容量 {battlefield.SeatCapacity(BattlefieldSide.Player1)}",
                    $"邻接关系 {battlefield.Positions.Sum(position => position.AdjacentPositionIds.Count) / 2}",
                    $"跨侧连通 {(HasCrossSideAdjacency(battlefield) ? "是" : "否")}",
                ];
            }
            case PhaseGraphSlot:
            {
                var graph = (PhaseGraphDefinition)concept;
                return
                [
                    $"初始节点 {graph.InitialPhaseId}",
                    .. graph.Phases.Select(node => $"阶段节点 {node.Name}（{node.Id}）· 能力 {node.Capabilities}"),
                    .. graph.Transitions.Select(edge => $"迁移 {edge.FromPhaseId} —{edge.Trigger}→ {edge.ToPhaseId}"),
                ];
            }
            case TempoSlot:
            {
                var tempo = (TempoDefinition)concept;
                return
                [
                    $"每 Tick 进度 {tempo.ProgressPerTick}",
                    $"平手策略 {tempo.TieBreak}",
                    $"允许重排目标 {(tempo.AllowReschedule ? "是" : "否")}",
                ];
            }
            case VisibilitySlot:
            {
                var visibility = (VisibilityDefinition)concept;
                return
                [
                    $"初始武器可见性 {visibility.InitialWeapons}",
                    $"使用时揭示 {(visibility.RevealOnUse ? "是" : "否")}",
                    $"切换时揭示 {(visibility.RevealOnSwitch ? "是" : "否")}",
                ];
            }
            case RuleSetSlot:
            {
                var rules = (RuleSetDefinition)concept;
                return
                [
                    $"胜负策略 {rules.Victory.Id} · {rules.Victory.Criterion}",
                    $"结算策略 {rules.Settlement.Id} · {rules.Settlement.Mode}",
                    $"运动策略 {rules.Movement.Id} · {rules.Movement.Mode}",
                    $"徒手策略 {rules.Unarmed.Id} · {rules.Unarmed.Mode}",
                ];
            }
            case ProtocolSlot:
            {
                var protocol = (PreparationProtocolDefinition)concept;
                return
                [
                    $"初始节点 {protocol.Initial}",
                    .. protocol.Nodes.Select(node => $"准备节点 {node.Id} · 能力 {string.Join("、", node.Capabilities)}"),
                    .. protocol.Transitions.Select(edge => $"迁移 {edge.From} —{edge.Trigger}→ {edge.To}"),
                ];
            }
            default:
                return [];
        }
    }

    public static HostConceptStateDto StateOf(HostConceptSelection selection)
        => new(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [BattlefieldSlot] = CatalogId(BattlefieldSlot, selection.Battlefield),
                [PhaseGraphSlot] = CatalogId(PhaseGraphSlot, selection.PhaseGraph),
                [TempoSlot] = CatalogId(TempoSlot, selection.Tempo),
                [VisibilitySlot] = CatalogId(VisibilitySlot, selection.Visibility),
                [RuleSetSlot] = CatalogId(RuleSetSlot, selection.RuleSet),
                [ProtocolSlot] = CatalogId(ProtocolSlot, selection.Protocol),
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [BattlefieldSlot] = ConceptSignatures.Battlefield(selection.Battlefield),
                [PhaseGraphSlot] = ConceptSignatures.PhaseGraph(selection.PhaseGraph),
                [TempoSlot] = ConceptSignatures.Tempo(selection.Tempo),
                [VisibilitySlot] = ConceptSignatures.Visibility(selection.Visibility),
                [RuleSetSlot] = ConceptSignatures.RuleSet(selection.RuleSet),
                [ProtocolSlot] = ConceptSignatures.Protocol(selection.Protocol),
            });

    /// <summary>
    /// Resolves a partial selection against the current one. Returns null for the offending
    /// slot/id when a submitted id is unknown.
    /// </summary>
    public static HostConceptSelection? Resolve(
        HostConceptSelectionRequest request,
        HostConceptSelection current,
        out string? unknownSlot,
        out string? unknownId)
    {
        ArgumentNullException.ThrowIfNull(request);
        unknownSlot = null;
        unknownId = null;

        if (!TryResolve(BattlefieldSlot, request.Battlefield, out BattlefieldDefinition? battlefield))
        {
            unknownSlot = BattlefieldSlot;
            unknownId = request.Battlefield;
            return null;
        }
        if (!TryResolve(PhaseGraphSlot, request.PhaseGraph, out PhaseGraphDefinition? phaseGraph))
        {
            unknownSlot = PhaseGraphSlot;
            unknownId = request.PhaseGraph;
            return null;
        }
        if (!TryResolve(TempoSlot, request.Tempo, out TempoDefinition? tempo))
        {
            unknownSlot = TempoSlot;
            unknownId = request.Tempo;
            return null;
        }
        if (!TryResolve(VisibilitySlot, request.Visibility, out VisibilityDefinition? visibility))
        {
            unknownSlot = VisibilitySlot;
            unknownId = request.Visibility;
            return null;
        }
        if (!TryResolve(RuleSetSlot, request.RuleSet, out RuleSetDefinition? ruleSet))
        {
            unknownSlot = RuleSetSlot;
            unknownId = request.RuleSet;
            return null;
        }
        if (!TryResolve(ProtocolSlot, request.Protocol, out PreparationProtocolDefinition? protocol))
        {
            unknownSlot = ProtocolSlot;
            unknownId = request.Protocol;
            return null;
        }

        return new HostConceptSelection(
            battlefield ?? current.Battlefield,
            phaseGraph ?? current.PhaseGraph,
            tempo ?? current.Tempo,
            visibility ?? current.Visibility,
            ruleSet ?? current.RuleSet,
            protocol ?? current.Protocol);
    }

    private static bool TryResolve<T>(string slot, string? id, out T? concept) where T : class
    {
        concept = null;
        if (string.IsNullOrWhiteSpace(id))
            return true;
        foreach (var entry in Entries)
        {
            if (entry.Slot == slot && string.Equals(entry.Id, id, StringComparison.Ordinal))
            {
                concept = (T)entry.Concept;
                return true;
            }
        }
        return false;
    }

    private static string CatalogId(string slot, object concept)
    {
        var signature = Signature(slot, concept);
        foreach (var entry in Entries)
        {
            if (entry.Slot == slot && string.Equals(Signature(entry.Slot, entry.Concept), signature, StringComparison.Ordinal))
            {
                return entry.Id;
            }
        }
        return signature;
    }

    private static string Signature(string slot, object concept) => slot switch
    {
        BattlefieldSlot => ConceptSignatures.Battlefield((BattlefieldDefinition)concept),
        PhaseGraphSlot => ConceptSignatures.PhaseGraph((PhaseGraphDefinition)concept),
        TempoSlot => ConceptSignatures.Tempo((TempoDefinition)concept),
        VisibilitySlot => ConceptSignatures.Visibility((VisibilityDefinition)concept),
        RuleSetSlot => ConceptSignatures.RuleSet((RuleSetDefinition)concept),
        ProtocolSlot => ConceptSignatures.Protocol((PreparationProtocolDefinition)concept),
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Unknown concept slot."),
    };

    private static bool HasCrossSideAdjacency(BattlefieldDefinition battlefield)
        => battlefield.Positions.Any(position => position.AdjacentPositionIds.Any(id =>
            battlefield.FindPosition(id)?.Side != position.Side));

    private static BattlefieldDefinition BuildAsymmetric()
    {
        var p0Rear = new BattlefieldPositionDefinition("P0-1", BattlefieldSide.Player0, 1, 1, ["P0-2"]);
        var p0Front = new BattlefieldPositionDefinition("P0-2", BattlefieldSide.Player0, 2, 2, ["P0-1", "P1-1"]);
        var p1Front = new BattlefieldPositionDefinition("P1-1", BattlefieldSide.Player1, 1, 3, ["P0-2"]);
        return new BattlefieldDefinition(
            "asymmetric-2v1",
            [p0Rear, p0Front, p1Front],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["P0-2", "P0-1"],
                [BattlefieldSide.Player1] = ["P1-1"],
            });
    }
}

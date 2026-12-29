using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace AtbDuel.Characters;

/// <summary>战场环境概念中的阵营轴（取值与席位轴对应）。</summary>
public enum BattlefieldSide
{
    Player0 = 0,
    Player1 = 1,
}

/// <summary>战场布局中的一个不可变位置节点。</summary>
public sealed record BattlefieldPositionDefinition(
    string Id,
    BattlefieldSide Side,
    int Slot,
    int Cell,
    IReadOnlyList<string> AdjacentPositionIds);

/// <summary>
/// 环境概念：战场布局。负责席位排列（各方从前到后的
/// 己方阵位）、位置拓扑、邻接与距离运算，以及
/// 已部署己方战场格到位置节点的映射。规则查询该概念，
/// 而不是假设战场必然是对称直线或使用单一的每方格数；替换该概念
/// 即可改变对局空间形状，而无需修改内核流程。
/// </summary>
public sealed class BattlefieldDefinition
{
    private readonly Dictionary<string, BattlefieldPositionDefinition> _byId;
    private readonly Dictionary<int, BattlefieldPositionDefinition> _byCell;
    private readonly Dictionary<BattlefieldSide, IReadOnlyList<BattlefieldPositionDefinition>> _home;
    private readonly Dictionary<BattlefieldSide, Dictionary<int, BattlefieldPositionDefinition>> _homeByCell;
    private readonly Dictionary<(string From, string To), int> _distances;

    [JsonConstructor]
    private BattlefieldDefinition(
        string id,
        IReadOnlyList<BattlefieldPositionDefinition> positions,
        IReadOnlyDictionary<BattlefieldSide, IReadOnlyList<string>> homeOrder)
        : this(id, positions, homeOrder, null)
    {
    }

    public BattlefieldDefinition(
        string id,
        IReadOnlyList<BattlefieldPositionDefinition> positions,
        IReadOnlyDictionary<BattlefieldSide, IReadOnlyList<string>> homeOrder,
        Func<BattlefieldPositionDefinition, BattlefieldPositionDefinition, int>? distance = null)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Battlefield id is required.", nameof(id));
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(homeOrder);
        if (positions.Count == 0)
            throw new ArgumentException("A battlefield requires at least one position.", nameof(positions));

        _byId = new Dictionary<string, BattlefieldPositionDefinition>(StringComparer.Ordinal);
        _byCell = new Dictionary<int, BattlefieldPositionDefinition>();
        var copied = new List<BattlefieldPositionDefinition>(positions.Count);
        foreach (var position in positions)
        {
            if (position is null)
                throw new ArgumentException("Battlefield positions must not be null.", nameof(positions));
            if (string.IsNullOrWhiteSpace(position.Id))
                throw new ArgumentException("Battlefield position id is required.", nameof(positions));
            if (!Enum.IsDefined(position.Side))
                throw new ArgumentException($"Unknown battlefield side '{position.Side}'.", nameof(positions));
            if (position.AdjacentPositionIds is null)
                throw new ArgumentException($"Position '{position.Id}' must declare its adjacency list.", nameof(positions));
            var frozenPosition = position with
            {
                AdjacentPositionIds = Array.AsReadOnly(position.AdjacentPositionIds.ToArray()),
            };
            if (!_byId.TryAdd(frozenPosition.Id, frozenPosition))
                throw new ArgumentException($"Duplicate battlefield position id '{frozenPosition.Id}'.", nameof(positions));
            if (!_byCell.TryAdd(frozenPosition.Cell, frozenPosition))
                throw new ArgumentException($"Duplicate battlefield cell '{frozenPosition.Cell}'.", nameof(positions));
            copied.Add(frozenPosition);
        }

        // 邻接关系必须对称：A 包含 B 当且仅当 B 包含 A；节点不能与自身相邻。
        foreach (var position in copied)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var adjacentId in position.AdjacentPositionIds)
            {
                if (string.IsNullOrWhiteSpace(adjacentId) || !seen.Add(adjacentId))
                    throw new ArgumentException($"Position '{position.Id}' has an empty or duplicate adjacent id.", nameof(positions));
                if (string.Equals(adjacentId, position.Id, StringComparison.Ordinal))
                    throw new ArgumentException($"Position '{position.Id}' cannot be adjacent to itself.", nameof(positions));
                if (!_byId.TryGetValue(adjacentId, out var neighbor))
                    throw new ArgumentException($"Position '{position.Id}' references unknown adjacent position '{adjacentId}'.", nameof(positions));
                if (!neighbor.AdjacentPositionIds.Contains(position.Id, StringComparer.Ordinal))
                    throw new ArgumentException($"Adjacency between '{position.Id}' and '{adjacentId}' must be symmetric.", nameof(positions));
            }
        }

        _home = new Dictionary<BattlefieldSide, IReadOnlyList<BattlefieldPositionDefinition>>();
        _homeByCell = new Dictionary<BattlefieldSide, Dictionary<int, BattlefieldPositionDefinition>>();
        foreach (var side in new[] { BattlefieldSide.Player0, BattlefieldSide.Player1 })
        {
            if (!homeOrder.TryGetValue(side, out var order) || order is null)
                throw new ArgumentException($"Battlefield '{id}' must declare home positions for {side}.", nameof(homeOrder));
            var homes = new List<BattlefieldPositionDefinition>(order.Count);
            var byCell = new Dictionary<int, BattlefieldPositionDefinition>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var positionId in order)
            {
                if (string.IsNullOrWhiteSpace(positionId)
                    || !_byId.TryGetValue(positionId, out var position)
                    || !seen.Add(positionId))
                {
                    throw new ArgumentException($"Home order for {side} contains an unknown or duplicate position '{positionId}'.", nameof(homeOrder));
                }

                if (position.Side != side)
                    throw new ArgumentException($"Home position '{positionId}' belongs to {position.Side}, not {side}.", nameof(homeOrder));
                homes.Add(position);
                byCell[position.Cell] = position;
            }

            _home[side] = Array.AsReadOnly(homes.ToArray());
            _homeByCell[side] = byCell;
        }

        Id = id;
        Positions = Array.AsReadOnly(copied.ToArray());
        HomeOrder = new ReadOnlyDictionary<BattlefieldSide, IReadOnlyList<string>>(
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = Array.AsReadOnly(_home[BattlefieldSide.Player0].Select(position => position.Id).ToArray()),
                [BattlefieldSide.Player1] = Array.AsReadOnly(_home[BattlefieldSide.Player1].Select(position => position.Id).ToArray()),
            });
        var distanceEvaluator = distance ?? ((from, to) => Math.Abs(from.Cell - to.Cell));
        _distances = new Dictionary<(string From, string To), int>();
        foreach (var from in copied)
        {
            foreach (var to in copied)
            {
                _distances.Add((from.Id, to.Id), distanceEvaluator(from, to));
            }
        }
    }

    public string Id { get; }

    /// <summary>按声明顺序排列的全部位置节点。</summary>
    public IReadOnlyList<BattlefieldPositionDefinition> Positions { get; }

    /// <summary>各方从前到后的己方阵位 ID，供只读模型和客户端使用。</summary>
    public IReadOnlyDictionary<BattlefieldSide, IReadOnlyList<string>> HomeOrder { get; }

    /// <summary>单方可部署席位数量（即其声明的己方阵位数量）。</summary>
    public int SeatCapacity(BattlefieldSide side) => _home[side].Count;

    /// <summary>一方从前到后的己方阵位顺序（即压紧排列顺序）。</summary>
    public IReadOnlyList<BattlefieldPositionDefinition> HomePositions(BattlefieldSide side) => _home[side];

    public BattlefieldPositionDefinition? FindPosition(string positionId)
        => _byId.TryGetValue(positionId, out var position) ? position : null;

    public BattlefieldPositionDefinition? FindByCell(int cell)
        => _byCell.TryGetValue(cell, out var position) ? position : null;

    /// <summary>返回指定阵营在某个战场格上的可部署己方节点；该格不是该方席位时返回 null。</summary>
    public BattlefieldPositionDefinition? HomePositionForCell(BattlefieldSide side, int cell)
        => _homeByCell[side].TryGetValue(cell, out var position) ? position : null;

    public bool IsHomeCell(BattlefieldSide side, int cell) => _homeByCell[side].ContainsKey(cell);

    /// <summary>邻接运算：判断两个位置节点在当前拓扑中是否相邻。</summary>
    public bool AreAdjacent(string fromPositionId, string toPositionId)
    {
        var from = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        return from.AdjacentPositionIds.Contains(toPositionId, StringComparer.Ordinal);
    }

    public bool HasAdjacentPositions(string positionId)
    {
        var position = FindPosition(positionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{positionId}'.", nameof(positionId));
        return position.AdjacentPositionIds.Count > 0;
    }

    /// <summary>计算两个已存在位置节点之间的距离。</summary>
    public int DistanceBetween(string fromPositionId, string toPositionId)
    {
        var from = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        var to = FindPosition(toPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{toPositionId}'.", nameof(toPositionId));
        return _distances[(from.Id, to.Id)];
    }

    /// <summary>默认对称直线战场：每方 N 个席位，同侧相邻节点彼此邻接。</summary>
    public static BattlefieldDefinition Standard { get; } = Linear(3);

    /// <summary>1v1 直线战场：每方一个席位，共两个位置，不存在同侧邻接。</summary>
    public static BattlefieldDefinition Duel() => Linear(1, "duel-1v1");

    public static BattlefieldDefinition Linear(int positionsPerSide, string? id = null)
    {
        if (positionsPerSide <= 0)
            throw new ArgumentOutOfRangeException(nameof(positionsPerSide), "A battlefield line requires at least one position per side.");

        var positions = new List<BattlefieldPositionDefinition>(positionsPerSide * 2);
        foreach (var side in new[] { BattlefieldSide.Player0, BattlefieldSide.Player1 })
        {
            for (var slot = 1; slot <= positionsPerSide; slot++)
            {
                var adjacent = new List<string>(2);
                if (slot > 1) adjacent.Add(StablePositionId(side, slot - 1));
                if (slot < positionsPerSide) adjacent.Add(StablePositionId(side, slot + 1));
                positions.Add(new BattlefieldPositionDefinition(
                    StablePositionId(side, slot),
                    side,
                    slot,
                    (int)side * positionsPerSide + slot,
                    adjacent));
            }
        }

        // 从前到后的压紧顺序：玩家 0 的前排是其半场中编号最大的格，
        // 玩家 1 的前排是其半场中编号最小的格。
        var player0Home = Enumerable.Range(1, positionsPerSide)
            .Reverse()
            .Select(slot => StablePositionId(BattlefieldSide.Player0, slot))
            .ToArray();
        var player1Home = Enumerable.Range(1, positionsPerSide)
            .Select(slot => StablePositionId(BattlefieldSide.Player1, slot))
            .ToArray();
        return new BattlefieldDefinition(
            id ?? $"linear-{positionsPerSide}v{positionsPerSide}",
            positions,
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = player0Home,
                [BattlefieldSide.Player1] = player1Home,
            });
    }

    /// <summary>
    /// 任意长度、任意非对称席位数的连通直线战场：全部格位按 Cell 线序串联（含中线），
    /// 因此战斗中可跨侧进入空格，敌占格由内核按占位单位阵营拒绝。
    /// 初始布阵仍按双方靠近中线的前排顺序排布，保持公平约定。
    /// </summary>
    public static BattlefieldDefinition ConnectedLinear(int player0Slots, int player1Slots, string? id = null)
    {
        if (player0Slots <= 0 || player1Slots <= 0)
            throw new ArgumentOutOfRangeException(nameof(player0Slots), "Both sides require at least one position.");

        var total = player0Slots + player1Slots;
        var positions = new List<BattlefieldPositionDefinition>(total);
        for (var slot = 1; slot <= player0Slots; slot++)
        {
            var adjacent = new List<string>(2);
            if (slot > 1) adjacent.Add(StablePositionId(BattlefieldSide.Player0, slot - 1));
            if (slot < player0Slots) adjacent.Add(StablePositionId(BattlefieldSide.Player0, slot + 1));
            else adjacent.Add(StablePositionId(BattlefieldSide.Player1, 1));
            positions.Add(new BattlefieldPositionDefinition(
                StablePositionId(BattlefieldSide.Player0, slot), BattlefieldSide.Player0, slot, slot, adjacent));
        }
        for (var slot = 1; slot <= player1Slots; slot++)
        {
            var adjacent = new List<string>(2);
            if (slot > 1) adjacent.Add(StablePositionId(BattlefieldSide.Player1, slot - 1));
            else adjacent.Add(StablePositionId(BattlefieldSide.Player0, player0Slots));
            if (slot < player1Slots) adjacent.Add(StablePositionId(BattlefieldSide.Player1, slot + 1));
            positions.Add(new BattlefieldPositionDefinition(
                StablePositionId(BattlefieldSide.Player1, slot), BattlefieldSide.Player1, slot, player0Slots + slot, adjacent));
        }

        return new BattlefieldDefinition(
            id ?? $"connected-linear-{player0Slots}v{player1Slots}",
            positions,
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = Enumerable.Range(1, player0Slots)
                    .Reverse()
                    .Select(slot => StablePositionId(BattlefieldSide.Player0, slot))
                    .ToArray(),
                [BattlefieldSide.Player1] = Enumerable.Range(1, player1Slots)
                    .Select(slot => StablePositionId(BattlefieldSide.Player1, slot))
                    .ToArray(),
            });
    }

    private static string StablePositionId(BattlefieldSide side, int slot) => $"P{(int)side}-{slot}";
}

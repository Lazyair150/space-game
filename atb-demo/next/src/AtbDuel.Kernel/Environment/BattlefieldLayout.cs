using System.Globalization;
using System.Text;

namespace AtbDuel.Kernel;

/// <summary>One immutable position node of the kernel battlefield layout.</summary>
internal sealed record BattlefieldPosition(
    string Id,
    KernelSide Side,
    int Slot,
    int Cell,
    IReadOnlyList<string> AdjacentPositionIds);

/// <summary>
/// Kernel runtime form of the battlefield environment concept. It owns position topology,
/// adjacency and distance operators, seat capacity (home positions in front-first order) and
/// a deterministic signature used by configuration digests and replay validation. Kernel flow
/// asks this layout; it never assumes a symmetric cells-per-side line.
/// <para>
/// 支持范围（TGT-07）：一维线性拓扑、可不对称的两侧长度、显式相邻关系、中线连通或不连通、
/// 自定义距离矩阵。不是通用图拓扑：分叉、环形、树形与二维网格须引入显式方向/路径/射线策略后再支持。
/// </para>
/// </summary>
internal sealed class BattlefieldLayout
{
    private readonly Dictionary<string, BattlefieldPosition> _byId;
    private readonly Dictionary<int, BattlefieldPosition> _byCell;
    private readonly Dictionary<KernelSide, IReadOnlyList<BattlefieldPosition>> _home;
    private readonly Dictionary<KernelSide, Dictionary<int, BattlefieldPosition>> _homeByCell;
    private readonly Dictionary<(string From, string To), int> _distances;

    public BattlefieldLayout(
        string id,
        IReadOnlyList<BattlefieldPosition> positions,
        IReadOnlyDictionary<KernelSide, IReadOnlyList<string>> homeOrder,
        Func<BattlefieldPosition, BattlefieldPosition, int>? distance = null)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Battlefield id is required.", nameof(id));
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(homeOrder);
        if (positions.Count == 0)
            throw new ArgumentException("A battlefield requires at least one position.", nameof(positions));

        _byId = new Dictionary<string, BattlefieldPosition>(StringComparer.Ordinal);
        _byCell = new Dictionary<int, BattlefieldPosition>();
        var copied = new List<BattlefieldPosition>(positions.Count);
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

        foreach (var position in copied)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var forwardNeighbors = 0;
            var backwardNeighbors = 0;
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
                var cellDelta = Math.Sign(neighbor.Cell - position.Cell);
                if (cellDelta > 0) forwardNeighbors++;
                else if (cellDelta < 0) backwardNeighbors++;
            }

            // 当前版本明确只支持一维线性战场：每个格位在同一方向上至多一个邻接后继。
            // 分叉、环形与多方向拓扑必须引入显式方向/路径/射线策略，不能靠 Cell 差值近似。
            if (forwardNeighbors > 1 || backwardNeighbors > 1)
                throw new ArgumentException(
                    $"Battlefield '{id}' position '{position.Id}' branches in one direction; only one-dimensional linear topology is supported.",
                    nameof(positions));
        }

        _home = new Dictionary<KernelSide, IReadOnlyList<BattlefieldPosition>>();
        _homeByCell = new Dictionary<KernelSide, Dictionary<int, BattlefieldPosition>>();
        foreach (var side in new[] { KernelSide.Player0, KernelSide.Player1 })
        {
            if (!homeOrder.TryGetValue(side, out var order) || order is null)
                throw new ArgumentException($"Battlefield '{id}' must declare home positions for {side}.", nameof(homeOrder));
            var homes = new List<BattlefieldPosition>(order.Count);
            var byCell = new Dictionary<int, BattlefieldPosition>();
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
        var distanceEvaluator = distance ?? ((from, to) => Math.Abs(from.Cell - to.Cell));
        // 自定义距离算子接收调用方原始的位置实例，避免内部冻结邻接拷贝破坏引用/值相等假设。
        var originalById = positions.ToDictionary(position => position.Id, StringComparer.Ordinal);
        _distances = new Dictionary<(string From, string To), int>();
        foreach (var from in copied)
        {
            foreach (var to in copied)
            {
                var value = distanceEvaluator(originalById[from.Id], originalById[to.Id]);
                if (value < 0)
                    throw new ArgumentException($"Distance from '{from.Id}' to '{to.Id}' cannot be negative.", nameof(distance));
                if (string.Equals(from.Id, to.Id, StringComparison.Ordinal) && value != 0)
                    throw new ArgumentException($"Distance from '{from.Id}' to itself must be zero.", nameof(distance));
                if (value != distanceEvaluator(originalById[to.Id], originalById[from.Id]))
                    throw new ArgumentException($"Distance between '{from.Id}' and '{to.Id}' must be symmetric.", nameof(distance));
                _distances.Add((from.Id, to.Id), value);
            }
        }

        // 数学距离公理（非负、自零、对称、三角不等式）保证射程判定与自定义距离矩阵一致；
        // 相邻格距离必须为正，否则射线步进无法解释零距离跨越。
        foreach (var from in copied)
        {
            foreach (var adjacentId in from.AdjacentPositionIds)
            {
                if (_distances[(from.Id, adjacentId)] <= 0)
                    throw new ArgumentException(
                        $"Adjacent positions '{from.Id}' and '{adjacentId}' must have a positive distance.", nameof(distance));
            }
        }

        foreach (var from in copied)
        {
            foreach (var to in copied)
            {
                foreach (var via in copied)
                {
                    if ((long)_distances[(from.Id, to.Id)]
                        > (long)_distances[(from.Id, via.Id)] + _distances[(via.Id, to.Id)])
                    {
                        throw new ArgumentException(
                            $"Distance operator violates the triangle inequality for '{from.Id}', '{via.Id}', '{to.Id}'.",
                            nameof(distance));
                    }
                }
            }
        }

        Signature = BuildSignature();
    }

    public string Id { get; }

    public IReadOnlyList<BattlefieldPosition> Positions { get; }

    /// <summary>Deterministic description of this topology; equal signatures mean identical layout and distance operator.</summary>
    public string Signature { get; }

    public static BattlefieldLayout Default { get; } = Linear(3);

    public IReadOnlyList<BattlefieldPosition> HomePositions(KernelSide side) => _home[side];

    public int SeatCapacity(KernelSide side) => _home[side].Count;

    public BattlefieldPosition? FindPosition(string positionId)
        => _byId.TryGetValue(positionId, out var position) ? position : null;

    public BattlefieldPosition? FindByCell(int cell)
        => _byCell.TryGetValue(cell, out var position) ? position : null;

    public bool IsHomeCell(KernelSide side, int cell) => _homeByCell[side].ContainsKey(cell);

    public bool AreAdjacent(BattlefieldPosition from, BattlefieldPosition to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return AreAdjacent(from.Id, to.Id);
    }

    public bool AreAdjacent(string fromPositionId, string toPositionId)
    {
        var from = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        return from.AdjacentPositionIds.Contains(toPositionId, StringComparer.Ordinal);
    }

    public bool HasAdjacentPositions(BattlefieldPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        var canonical = FindPosition(position.Id)
            ?? throw new ArgumentException($"Unknown battlefield position '{position.Id}'.", nameof(position));
        return canonical.AdjacentPositionIds.Count > 0;
    }

    public int Distance(BattlefieldPosition from, BattlefieldPosition to) => _distances[(from.Id, to.Id)];

    public int Distance(string fromPositionId, string toPositionId)
    {
        var from = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        var to = FindPosition(toPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{toPositionId}'.", nameof(toPositionId));
        return _distances[(from.Id, to.Id)];
    }

    /// <summary>
    /// 沿已声明邻接的一维线序步进：只走当前格位邻接表中同方向的节点，绝不因 Cell 编号
    /// 连续就跨过未连接的拓扑边。方向由 Cell 坐标差决定，射程仍由 <see cref="Distance"/> 裁决。
    /// </summary>
    public BattlefieldPosition? Step(string fromPositionId, int direction, int steps)
    {
        if (direction == 0 || steps <= 0) return null;
        var current = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        for (var taken = 0; taken < steps; taken++)
        {
            BattlefieldPosition? next = null;
            foreach (var adjacentId in current.AdjacentPositionIds)
            {
                var neighbor = _byId[adjacentId];
                if (Math.Sign(neighbor.Cell - current.Cell) != direction) continue;
                if (next is null || Math.Abs(neighbor.Cell - current.Cell) < Math.Abs(next.Cell - current.Cell))
                    next = neighbor;
            }
            if (next is null) return null;
            current = next;
        }
        return current;
    }

    /// <summary>从起点沿拓扑方向依次返回后继节点（不含起点），直到链尽头。</summary>
    public IReadOnlyList<BattlefieldPosition> Ray(string fromPositionId, int direction)
    {
        if (direction == 0) return [];
        var result = new List<BattlefieldPosition>();
        var current = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        while (Step(current.Id, direction, 1) is { } next)
        {
            result.Add(next);
            current = next;
        }
        return result;
    }

    /// <summary>
    /// 沿已声明邻接的一维线序返回从起点之后到目标格（含）的格位链；距离算子裁决射程。
    /// 目标若不在邻接链上则返回空，避免跨越未连通的 Cell 编号。
    /// </summary>
    public IReadOnlyList<BattlefieldPosition> TraceLine(
        string fromPositionId,
        string towardPositionId,
        int maxDistance)
    {
        if (maxDistance < 0)
            throw new ArgumentOutOfRangeException(nameof(maxDistance));

        var from = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        var toward = FindPosition(towardPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{towardPositionId}'.", nameof(towardPositionId));
        var direction = Math.Sign(toward.Cell - from.Cell);
        if (direction == 0 || _distances[(from.Id, toward.Id)] > maxDistance)
            return [];

        var result = new List<BattlefieldPosition>();
        foreach (var position in Ray(from.Id, direction))
        {
            if (direction > 0 ? position.Cell > toward.Cell : position.Cell < toward.Cell)
                break;
            if (_distances[(from.Id, position.Id)] <= maxDistance)
                result.Add(position);
            if (string.Equals(position.Id, toward.Id, StringComparison.Ordinal))
                return result;
        }
        return [];
    }

    public static BattlefieldLayout Linear(int positionsPerSide, string? id = null)
    {
        if (positionsPerSide <= 0)
            throw new ArgumentOutOfRangeException(nameof(positionsPerSide), "A battlefield line requires at least one position per side.");

        var positions = new List<BattlefieldPosition>(positionsPerSide * 2);
        foreach (var side in new[] { KernelSide.Player0, KernelSide.Player1 })
        {
            for (var slot = 1; slot <= positionsPerSide; slot++)
            {
                var adjacent = new List<string>(2);
                if (slot > 1) adjacent.Add(StablePositionId(side, slot - 1));
                if (slot < positionsPerSide) adjacent.Add(StablePositionId(side, slot + 1));
                // 默认一维战场必须与中线相连，跨侧移动与中线射线才与声明的邻接拓扑一致。
                if (side == KernelSide.Player0 && slot == positionsPerSide)
                    adjacent.Add(StablePositionId(KernelSide.Player1, 1));
                if (side == KernelSide.Player1 && slot == 1)
                    adjacent.Add(StablePositionId(KernelSide.Player0, positionsPerSide));
                positions.Add(new BattlefieldPosition(
                    StablePositionId(side, slot),
                    side,
                    slot,
                    (int)side * positionsPerSide + slot,
                    adjacent));
            }
        }

        var player0Home = Enumerable.Range(1, positionsPerSide)
            .Reverse()
            .Select(slot => StablePositionId(KernelSide.Player0, slot))
            .ToArray();
        var player1Home = Enumerable.Range(1, positionsPerSide)
            .Select(slot => StablePositionId(KernelSide.Player1, slot))
            .ToArray();
        return new BattlefieldLayout(
            id ?? $"linear-{positionsPerSide}v{positionsPerSide}",
            positions,
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = player0Home,
                [KernelSide.Player1] = player1Home,
            });
    }

    private static string StablePositionId(KernelSide side, int slot) => $"P{(int)side}-{slot}";

    private string BuildSignature()
    {
        var builder = new StringBuilder();
        builder.Append(Id);
        builder.Append("|positions:");
        foreach (var position in Positions.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            builder.Append(position.Id).Append(':')
                .Append(((int)position.Side).ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(position.Slot.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(position.Cell.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(string.Join(",", position.AdjacentPositionIds.OrderBy(id => id, StringComparer.Ordinal)))
                .Append(';');
        }

        foreach (var side in new[] { KernelSide.Player0, KernelSide.Player1 })
        {
            builder.Append("|home").Append((int)side).Append(':')
                .Append(string.Join(",", _home[side].Select(p => p.Id)))
                .Append(';');
        }

        builder.Append("|distance:");
        var ordered = Positions.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray();
        foreach (var from in ordered)
        {
            foreach (var to in ordered)
            {
                builder.Append(from.Id).Append('>').Append(to.Id).Append('=')
                    .Append(_distances[(from.Id, to.Id)].ToString(CultureInfo.InvariantCulture)).Append(';');
            }
        }

        return builder.ToString();
    }
}

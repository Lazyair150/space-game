using System.Text.Json.Serialization;

namespace AtbDuel.Characters;

/// <summary>Side axis of the battlefield environment concept (values mirror the seat axis).</summary>
public enum BattlefieldSide
{
    Player0 = 0,
    Player1 = 1,
}

/// <summary>One immutable position node of a battlefield layout.</summary>
public sealed record BattlefieldPositionDefinition(
    string Id,
    BattlefieldSide Side,
    int Slot,
    int Cell,
    IReadOnlyList<string> AdjacentPositionIds);

/// <summary>
/// Environment concept: battlefield layout. Owns seat arrangement (home positions in
/// front-first order per side), position topology, adjacency and distance operators, and the
/// mapping from a deployed home cell to its position node. Rules ask this concept instead of
/// assuming a symmetric line or a cells-per-side scalar; replacing this concept changes the
/// match shape without touching kernel flow.
/// </summary>
public sealed class BattlefieldDefinition
{
    private readonly Dictionary<string, BattlefieldPositionDefinition> _byId;
    private readonly Dictionary<int, BattlefieldPositionDefinition> _byCell;
    private readonly Dictionary<BattlefieldSide, IReadOnlyList<BattlefieldPositionDefinition>> _home;
    private readonly Dictionary<BattlefieldSide, Dictionary<int, BattlefieldPositionDefinition>> _homeByCell;
    private readonly Func<BattlefieldPositionDefinition, BattlefieldPositionDefinition, int> _distance;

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
            if (!_byId.TryAdd(position.Id, position))
                throw new ArgumentException($"Duplicate battlefield position id '{position.Id}'.", nameof(positions));
            if (!_byCell.TryAdd(position.Cell, position))
                throw new ArgumentException($"Duplicate battlefield cell '{position.Cell}'.", nameof(positions));
            copied.Add(position with { AdjacentPositionIds = Array.AsReadOnly(position.AdjacentPositionIds.ToArray()) });
        }

        // Adjacency is a symmetric relation: A lists B iff B lists A; self adjacency is nonsense.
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
        HomeOrder = new Dictionary<BattlefieldSide, IReadOnlyList<string>>
        {
            [BattlefieldSide.Player0] = Array.AsReadOnly(_home[BattlefieldSide.Player0].Select(position => position.Id).ToArray()),
            [BattlefieldSide.Player1] = Array.AsReadOnly(_home[BattlefieldSide.Player1].Select(position => position.Id).ToArray()),
        };
        _distance = distance ?? ((from, to) => Math.Abs(from.Cell - to.Cell));
    }

    public string Id { get; }

    /// <summary>All position nodes in declaration order.</summary>
    public IReadOnlyList<BattlefieldPositionDefinition> Positions { get; }

    /// <summary>Front-first home position ids per side, exposed for read models and clients.</summary>
    public IReadOnlyDictionary<BattlefieldSide, IReadOnlyList<string>> HomeOrder { get; }

    /// <summary>Number of deployable seats on one side (its declared home positions).</summary>
    public int SeatCapacity(BattlefieldSide side) => _home[side].Count;

    /// <summary>Home positions of one side in front-first order (the compaction order).</summary>
    public IReadOnlyList<BattlefieldPositionDefinition> HomePositions(BattlefieldSide side) => _home[side];

    public BattlefieldPositionDefinition? FindPosition(string positionId)
        => _byId.TryGetValue(positionId, out var position) ? position : null;

    public BattlefieldPositionDefinition? FindByCell(int cell)
        => _byCell.TryGetValue(cell, out var position) ? position : null;

    /// <summary>Returns the deployable home node at a cell for a side, or null when that cell is not a seat there.</summary>
    public BattlefieldPositionDefinition? HomePositionForCell(BattlefieldSide side, int cell)
        => _homeByCell[side].TryGetValue(cell, out var position) ? position : null;

    public bool IsHomeCell(BattlefieldSide side, int cell) => _homeByCell[side].ContainsKey(cell);

    /// <summary>Adjacency operator: whether two position nodes are neighbours in this topology.</summary>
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

    /// <summary>Distance operator between two existing position nodes.</summary>
    public int DistanceBetween(string fromPositionId, string toPositionId)
    {
        var from = FindPosition(fromPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{fromPositionId}'.", nameof(fromPositionId));
        var to = FindPosition(toPositionId)
            ?? throw new ArgumentException($"Unknown battlefield position '{toPositionId}'.", nameof(toPositionId));
        return _distance(from, to);
    }

    /// <summary>The default symmetric line arena: N seats per side, adjacency among neighbours on the same side.</summary>
    public static BattlefieldDefinition Standard { get; } = Linear(3);

    /// <summary>The 1v1 line arena: one seat per side, two positions, no same-side adjacency.</summary>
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

        // Front-first compaction order: player 0's front is the highest cell of its half,
        // player 1's front is the lowest cell of its half.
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

    private static string StablePositionId(BattlefieldSide side, int slot) => $"P{(int)side}-{slot}";
}

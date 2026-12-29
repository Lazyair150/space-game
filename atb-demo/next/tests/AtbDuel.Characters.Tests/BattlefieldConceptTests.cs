using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Environment concept: battlefield. Seat arrangement, topology, adjacency and distance are
/// owned by the concept; a duel (1v1) or an asymmetric arena is created by describing the
/// layout, never by patching call sites.
/// </summary>
public sealed class BattlefieldConceptTests
{
    [Fact]
    public void Standard_battlefield_declares_six_positions_three_seats_per_side_and_front_first_home_order()
    {
        var field = BattlefieldDefinition.Standard;

        Assert.Equal("linear-3v3", field.Id);
        Assert.Equal(6, field.Positions.Count);
        Assert.Equal(3, field.SeatCapacity(BattlefieldSide.Player0));
        Assert.Equal(3, field.SeatCapacity(BattlefieldSide.Player1));
        Assert.Equal(
            ["P0-3", "P0-2", "P0-1"],
            field.HomePositions(BattlefieldSide.Player0).Select(position => position.Id).ToArray());
        Assert.Equal(
            ["P1-1", "P1-2", "P1-3"],
            field.HomePositions(BattlefieldSide.Player1).Select(position => position.Id).ToArray());
        Assert.True(field.AreAdjacent("P0-1", "P0-2"));
        Assert.True(field.AreAdjacent("P0-2", "P0-3"));
        Assert.False(field.AreAdjacent("P0-1", "P0-3"));
        Assert.False(field.AreAdjacent("P0-3", "P1-1"));
        Assert.Equal(1, field.DistanceBetween("P0-3", "P1-1"));
        Assert.Equal(2, field.DistanceBetween("P0-1", "P0-3"));
        Assert.Equal(1, field.HomePositionForCell(BattlefieldSide.Player1, 4)!.Slot);
        Assert.True(field.IsHomeCell(BattlefieldSide.Player0, 2));
        Assert.False(field.IsHomeCell(BattlefieldSide.Player0, 4));
        Assert.Null(field.FindByCell(99));
    }

    [Fact]
    public void Duel_battlefield_has_one_seat_per_side_two_positions_and_no_same_side_adjacency()
    {
        var duel = BattlefieldDefinition.Duel();

        Assert.Equal("duel-1v1", duel.Id);
        Assert.Equal(2, duel.Positions.Count);
        Assert.Equal(1, duel.SeatCapacity(BattlefieldSide.Player0));
        Assert.Equal(1, duel.SeatCapacity(BattlefieldSide.Player1));
        Assert.Equal("P0-1", Assert.Single(duel.HomePositions(BattlefieldSide.Player0)).Id);
        Assert.Equal("P1-1", Assert.Single(duel.HomePositions(BattlefieldSide.Player1)).Id);
        Assert.False(duel.HasAdjacentPositions("P0-1"));
        Assert.False(duel.AreAdjacent("P0-1", "P1-1"));
        Assert.Equal(1, duel.DistanceBetween("P0-1", "P1-1"));
    }

    [Fact]
    public void Custom_asymmetric_battlefield_owns_its_home_order_cells_and_distance_operator()
    {
        var field = new BattlefieldDefinition(
            "asymmetric-2v3",
            [
                new BattlefieldPositionDefinition("A1", BattlefieldSide.Player0, 1, 11, ["A2"]),
                new BattlefieldPositionDefinition("A2", BattlefieldSide.Player0, 2, 12, ["A1"]),
                new BattlefieldPositionDefinition("B1", BattlefieldSide.Player1, 1, 21, ["B2"]),
                new BattlefieldPositionDefinition("B2", BattlefieldSide.Player1, 2, 22, ["B1", "B3"]),
                new BattlefieldPositionDefinition("B3", BattlefieldSide.Player1, 3, 23, ["B2"]),
            ],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["A2", "A1"],
                [BattlefieldSide.Player1] = ["B1", "B2", "B3"],
            },
            (from, to) => from.Side == to.Side ? Math.Abs(from.Slot - to.Slot) : 5);

        Assert.Equal(2, field.SeatCapacity(BattlefieldSide.Player0));
        Assert.Equal(3, field.SeatCapacity(BattlefieldSide.Player1));
        Assert.Equal(["A2", "A1"], field.HomePositions(BattlefieldSide.Player0).Select(position => position.Id).ToArray());
        Assert.Equal(5, field.DistanceBetween("A1", "B3"));
        Assert.Equal(2, field.DistanceBetween("B1", "B3"));
        Assert.Equal("B2", field.HomePositionForCell(BattlefieldSide.Player1, 22)!.Id);
        Assert.Null(field.HomePositionForCell(BattlefieldSide.Player0, 22));
    }

    [Fact]
    public void Invalid_battlefield_topologies_are_rejected()
    {
        static BattlefieldPositionDefinition Node(string id, BattlefieldSide side, int slot, int cell, params string[] adjacent)
            => new(id, side, slot, cell, adjacent);

        var homes = new Dictionary<BattlefieldSide, IReadOnlyList<string>>
        {
            [BattlefieldSide.Player0] = ["A1"],
            [BattlefieldSide.Player1] = ["B1"],
        };

        // Duplicate position id / duplicate cell.
        Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(
            "dup-id",
            [Node("A1", BattlefieldSide.Player0, 1, 1), Node("A1", BattlefieldSide.Player1, 1, 2)],
            homes));
        Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(
            "dup-cell",
            [Node("A1", BattlefieldSide.Player0, 1, 1), Node("B1", BattlefieldSide.Player1, 1, 1)],
            homes));

        // Adjacency must be symmetric and reference existing positions.
        Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(
            "asymmetric-adjacency",
            [Node("A1", BattlefieldSide.Player0, 1, 1, "A2"), Node("A2", BattlefieldSide.Player0, 2, 2)],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["A1", "A2"],
                [BattlefieldSide.Player1] = [],
            }));
        Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(
            "unknown-adjacent",
            [Node("A1", BattlefieldSide.Player0, 1, 1, "ZZ"), Node("B1", BattlefieldSide.Player1, 1, 2)],
            homes));

        // Home order must reference existing positions of that side.
        Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(
            "wrong-side-home",
            [Node("A1", BattlefieldSide.Player0, 1, 1), Node("B1", BattlefieldSide.Player1, 1, 2)],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["B1"],
                [BattlefieldSide.Player1] = ["B1"],
            }));
        Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(
            "missing-side-home",
            [Node("A1", BattlefieldSide.Player0, 1, 1), Node("B1", BattlefieldSide.Player1, 1, 2)],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["A1"],
            }));
    }

    [Fact]
    public void Battlefield_definition_freezes_position_nodes_adjacency_and_home_order()
    {
        var a1Adjacency = new List<string> { "A2" };
        var a2Adjacency = new List<string> { "A1" };
        var a1 = new BattlefieldPositionDefinition("A1", BattlefieldSide.Player0, 1, 1, a1Adjacency);
        var a2 = new BattlefieldPositionDefinition("A2", BattlefieldSide.Player0, 2, 2, a2Adjacency);
        var positions = new List<BattlefieldPositionDefinition>
        {
            a1,
            a2,
            new("B1", BattlefieldSide.Player1, 1, 3, Array.Empty<string>()),
        };
        var player0Home = new List<string> { "A1", "A2" };
        var homeOrder = new Dictionary<BattlefieldSide, IReadOnlyList<string>>
        {
            [BattlefieldSide.Player0] = player0Home,
            [BattlefieldSide.Player1] = ["B1"],
        };

        var field = new BattlefieldDefinition("frozen-field", positions, homeOrder);

        a1Adjacency.Clear();
        a1Adjacency.Add("B1");
        positions[0] = positions[2];
        player0Home.Reverse();
        homeOrder[BattlefieldSide.Player0] = ["B1"];

        Assert.True(field.AreAdjacent("A1", "A2"));
        Assert.False(field.AreAdjacent("A1", "B1"));
        Assert.Equal("A1", field.FindPosition("A1")!.Id);
        Assert.Equal(["A1", "A2"], field.HomePositions(BattlefieldSide.Player0).Select(item => item.Id).ToArray());
        Assert.Equal(["A1", "A2"], field.HomeOrder[BattlefieldSide.Player0]);

        Assert.IsNotType<BattlefieldPositionDefinition[]>(field.Positions);
        Assert.IsNotType<Dictionary<BattlefieldSide, IReadOnlyList<string>>>(field.HomeOrder);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<BattlefieldSide, IReadOnlyList<string>>)field.HomeOrder)[BattlefieldSide.Player0] = []);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<string>)field.HomeOrder[BattlefieldSide.Player0])[0] = "B1");
    }

    [Fact]
    public void Battlefield_definition_materializes_distance_operator_results_at_creation()
    {
        var currentDistance = 4;
        var field = new BattlefieldDefinition(
            "distance-snapshot",
            [
                new BattlefieldPositionDefinition("A", BattlefieldSide.Player0, 1, 1, []),
                new BattlefieldPositionDefinition("B", BattlefieldSide.Player1, 1, 2, []),
            ],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["A"],
                [BattlefieldSide.Player1] = ["B"],
            },
            (_, _) => currentDistance);

        Assert.Equal(4, field.DistanceBetween("A", "B"));
        currentDistance = 9;
        Assert.Equal(4, field.DistanceBetween("A", "B"));
    }

    [Fact]
    public void Battlefield_definition_preserves_directional_distance_values()
    {
        var field = new BattlefieldDefinition(
            "directional-distance",
            [
                new BattlefieldPositionDefinition("A", BattlefieldSide.Player0, 1, 1, []),
                new BattlefieldPositionDefinition("B", BattlefieldSide.Player1, 1, 2, []),
            ],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["A"],
                [BattlefieldSide.Player1] = ["B"],
            },
            (from, to) => from.Id == "A" && to.Id == "B" ? 3 : 7);

        Assert.Equal(3, field.DistanceBetween("A", "B"));
        Assert.Equal(7, field.DistanceBetween("B", "A"));
    }

    [Fact]
    public void Connected_linear_supports_arbitrary_symmetric_and_asymmetric_lines()
    {
        var field = BattlefieldDefinition.ConnectedLinear(4, 5);

        Assert.Equal("connected-linear-4v5", field.Id);
        Assert.Equal(9, field.Positions.Count);
        Assert.Equal(4, field.SeatCapacity(BattlefieldSide.Player0));
        Assert.Equal(5, field.SeatCapacity(BattlefieldSide.Player1));
        Assert.Equal("P0-4", field.HomeOrder[BattlefieldSide.Player0][0]);
        Assert.Equal("P1-1", field.HomeOrder[BattlefieldSide.Player1][0]);
        Assert.True(field.AreAdjacent("P0-4", "P1-1"));
        Assert.Equal(1, field.DistanceBetween("P0-4", "P1-1"));
        Assert.Equal(8, field.DistanceBetween("P0-1", "P1-5"));
        Assert.Equal("P1-5", field.Positions[^1].Id);
    }
}

using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single compilation point from the public battlefield environment concept to the kernel's
/// internal runtime layout. Every topology fact (positions, adjacency, home order, distance
/// operator) is derived here from the concept; kernel flow never reads any other source.
/// </summary>
internal static class BattlefieldCompiler
{
    public static BattlefieldLayout ToKernel(BattlefieldDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var positions = definition.Positions
            .Select(position => new BattlefieldPosition(
                position.Id,
                ToKernelSide(position.Side),
                position.Slot,
                position.Cell,
                position.AdjacentPositionIds.ToArray()))
            .ToArray();
        var homeOrder = new Dictionary<KernelSide, IReadOnlyList<string>>
        {
            [KernelSide.Player0] = definition.HomePositions(BattlefieldSide.Player0).Select(position => position.Id).ToArray(),
            [KernelSide.Player1] = definition.HomePositions(BattlefieldSide.Player1).Select(position => position.Id).ToArray(),
        };
        return new BattlefieldLayout(
            definition.Id,
            positions,
            homeOrder,
            (from, to) => definition.DistanceBetween(from.Id, to.Id));
    }

    public static BattlefieldSide ToFieldSide(PlayerSide seat) => seat == PlayerSide.Player0
        ? BattlefieldSide.Player0
        : BattlefieldSide.Player1;

    private static KernelSide ToKernelSide(BattlefieldSide side) => side switch
    {
        BattlefieldSide.Player0 => KernelSide.Player0,
        BattlefieldSide.Player1 => KernelSide.Player1,
        _ => throw new ArgumentOutOfRangeException(nameof(side), "Unknown battlefield side."),
    };
}

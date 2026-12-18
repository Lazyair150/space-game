using AtbDuel.Contracts;
using AtbDuel.Core.Content;
using AtbDuel.Core.State;

namespace AtbDuel.Runtime;

/// <summary>Core 唯一状态 → 某一视角的只读快照投影；不可见字段在投影阶段直接省略。</summary>
internal static class SnapshotProjector
{
    public static DuelSnapshot Project(
        DuelState state,
        DuelContent content,
        string contentHash,
        DuelSide viewer)
    {
        var players = new List<DuelPlayerSnapshot>(2);
        foreach (var side in new[] { DuelSide.Player0, DuelSide.Player1 })
        {
            var player = state.Players[(int)ContentMapper.MapSide(side)];
            var ownView = side == viewer;
            var setup = ownView && player.Setup is not null
                ? ContentMapper.ToContract(player.Setup)
                : null;
            players.Add(new DuelPlayerSnapshot(
                side,
                player.Hand.Select(id => id.Value).ToArray(),
                player.Setup is not null,
                setup));
        }

        var units = state.Units
            .OrderBy(unit => unit.Id.Value, StringComparer.Ordinal)
            .Select(unit => ProjectUnit(unit, viewer))
            .ToArray();

        return new DuelSnapshot(
            viewer,
            content.ContentVersion,
            contentHash,
            ContentMapper.ToContract(content.Ruleset),
            ContentMapper.MapPhase(state.Phase),
            state.Round,
            state.TickCount,
            state.Revision,
            ContentMapper.MapWinner(state.Winner),
            players,
            units,
            state.PendingAction?.Value);
    }

    private static DuelUnitSnapshot ProjectUnit(UnitState unit, DuelSide viewer)
    {
        var ownView = ContentMapper.MapSide(unit.Owner) == viewer;

        var currentWeapon = unit.CurrentWeapon is null
            ? null
            : new DuelWeaponSnapshot(
                unit.CurrentWeapon.Id.Value,
                unit.CurrentWeapon.DefId.Value,
                unit.CurrentWeapon.Revealed);

        DuelWeaponSnapshot? reserveWeapon = null;
        if (unit.ReserveWeapon is not null && (ownView || unit.ReserveWeapon.Revealed))
        {
            reserveWeapon = new DuelWeaponSnapshot(
                unit.ReserveWeapon.Id.Value,
                unit.ReserveWeapon.DefId.Value,
                unit.ReserveWeapon.Revealed);
        }

        var hasHiddenReserve = unit.ReserveWeapon is { Revealed: false };

        return new DuelUnitSnapshot(
            unit.Id.Value,
            ContentMapper.MapSide(unit.Owner),
            unit.CharacterId.Value,
            unit.Cell,
            unit.Hp,
            unit.MaxHp,
            unit.Dead,
            unit.Progress,
            unit.TickCap,
            unit.Acted,
            currentWeapon,
            reserveWeapon,
            hasHiddenReserve);
    }
}

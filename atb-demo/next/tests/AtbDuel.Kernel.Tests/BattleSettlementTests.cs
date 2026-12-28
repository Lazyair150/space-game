using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class BattleSettlementTests
{
    private static UnitId Id(int value) => new(value);

    [Fact]
    public void Round_end_removes_dead_then_compacts_each_side_preserving_front_order()
    {
        var match = KernelMatch.Create(
            11,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
                UnitSeed.Battle(2, KernelSide.Player0, 2, 1, dead: true),
                UnitSeed.Battle(3, KernelSide.Player0, 3, 1),
                UnitSeed.Battle(4, KernelSide.Player1, 4, 1),
                UnitSeed.Battle(5, KernelSide.Player1, 5, 1, dead: true),
                UnitSeed.Battle(6, KernelSide.Player1, 6, 1),
            ]);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());

        for (var i = 0; i < 4; i++)
        {
            Assert.True(match.CompletePendingAction());
        }

        var battle = match.State.Battle;
        Assert.Equal("Battle", battle.PhaseId);
        Assert.Equal(2, battle.Round);
        Assert.Equal(KernelOutcome.Ongoing, battle.Outcome);
        Assert.Equal([Id(1), Id(3), Id(4), Id(6)], battle.Units.Select(u => u.Id).ToArray());
        Assert.Equal(2, battle.Find(Id(1))!.Cell);
        Assert.Equal(3, battle.Find(Id(3))!.Cell);
        Assert.Equal(4, battle.Find(Id(4))!.Cell);
        Assert.Equal(5, battle.Find(Id(6))!.Cell);

        var events = match.Events.Select(e => e.Event).ToList();
        var removed = events.OfType<UnitRemoved>().Select(e => e.Unit).ToArray();
        Assert.Equal([Id(2), Id(5)], removed);
        var advanced = events.OfType<UnitAdvanced>().Select(e => (e.Unit, e.FromCell, e.ToCell)).ToArray();
        Assert.Equal([(Id(1), 1, 2), (Id(6), 6, 5)], advanced);
        var ended = Assert.Single(events.OfType<RoundEnded>());
        Assert.Equal((1, 1), (ended.Round, ended.StopTick));
        var restarted = events.OfType<RoundStarted>().Last();
        Assert.Equal(2, restarted.Round);
        Assert.Equal([1, 1, 1, 1], restarted.Targets.Select(t => t.TickTarget).ToArray());
        Assert.IsType<RoundStarted>(events[^1]);
    }

    [Fact]
    public void Dead_units_occupy_cells_until_round_end_and_are_not_compacted()
    {
        var match = KernelMatch.Create(
            12,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
                UnitSeed.Battle(3, KernelSide.Player0, 2, 1, dead: true),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 1),
            ]);
        Assert.True(match.BeginBattle());
        Assert.True(match.State.Battle.IsCellOccupied(2));
        Assert.NotNull(match.State.Battle.Find(Id(3)));
        Assert.True(match.AdvanceTick());

        Assert.True(match.CompletePendingAction());
        Assert.True(match.CompletePendingAction());

        var battle = match.State.Battle;
        Assert.Equal("Battle", battle.PhaseId);
        Assert.Equal(2, battle.Round);
        Assert.Null(battle.Find(Id(3)));
        Assert.False(battle.IsCellOccupied(1));
        Assert.False(battle.IsCellOccupied(2));
        Assert.Equal(3, battle.Find(Id(1))!.Cell);
        Assert.Equal(4, battle.Find(Id(2))!.Cell);
        Assert.DoesNotContain(match.Events, e => e.Event is UnitAdvanced a && a.Unit == Id(3));
    }

    [Fact]
    public void Victory_when_one_side_has_no_survivor_stops_before_next_round()
    {
        var match = KernelMatch.Create(
            13,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 1, dead: true),
            ]);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());

        var battle = match.State.Battle;
        Assert.Equal("GameOver", battle.PhaseId);
        Assert.Equal(KernelOutcome.Player0Win, battle.Outcome);
        Assert.Equal(1, battle.Round);
        Assert.Equal(1, battle.StopTick);
        Assert.Equal([Id(1)], battle.Units.Select(u => u.Id).ToArray());
        Assert.Equal(3, battle.Find(Id(1))!.Cell);

        var events = match.Events.Select(e => e.Event).ToList();
        var endedIndex = events.FindIndex(e => e is RoundEnded);
        var removedIndex = events.FindIndex(e => e is UnitRemoved { Unit.Value: 2 });
        var advancedIndex = events.FindIndex(e => e is UnitAdvanced { Unit.Value: 1, FromCell: 1, ToCell: 3 });
        var gameEndedIndex = events.FindLastIndex(e => e is GameEnded);
        Assert.True(endedIndex >= 0 && endedIndex < removedIndex);
        Assert.True(removedIndex < advancedIndex);
        Assert.True(advancedIndex < gameEndedIndex);
        Assert.IsType<GameEnded>(events[gameEndedIndex]);
        Assert.Equal(KernelOutcome.Player0Win, ((GameEnded)events[gameEndedIndex]).Outcome);
        Assert.DoesNotContain(events, e => e is RoundStarted { Round: 2 });
    }

    [Fact]
    public void Both_sides_eliminated_settles_at_tick_zero_as_draw()
    {
        var match = KernelMatch.Create(
            14,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, dead: true),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 1, dead: true),
            ]);

        Assert.True(match.BeginBattle());

        var battle = match.State.Battle;
        Assert.Equal("GameOver", battle.PhaseId);
        Assert.Equal(KernelOutcome.Draw, battle.Outcome);
        Assert.Equal(1, battle.Round);
        Assert.Equal(0, battle.StopTick);
        Assert.Equal(1, match.Revision);
        Assert.Empty(battle.Units);
        var events = match.Events.Select(e => e.Event).ToList();
        Assert.Contains(events, e => e is RoundEnded { Round: 1, StopTick: 0 });
        Assert.Contains(events, e => e is GameEnded { Outcome: KernelOutcome.Draw });
        Assert.DoesNotContain(events, e => e is TickAdvanced);
        Assert.DoesNotContain(events, e => e is RoundStarted { Round: 2 });
    }

    [Fact]
    public void Lone_player1_survivor_compacts_to_front_cell_and_wins()
    {
        var match = KernelMatch.Create(
            15,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, dead: true),
                UnitSeed.Battle(2, KernelSide.Player1, 6, 1),
            ]);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());

        var battle = match.State.Battle;
        Assert.Equal("GameOver", battle.PhaseId);
        Assert.Equal(KernelOutcome.Player1Win, battle.Outcome);
        Assert.Equal(4, battle.Find(Id(2))!.Cell);
        Assert.Contains(match.Events, e => e.Event is UnitAdvanced { Unit.Value: 2, FromCell: 6, ToCell: 4 });
    }

    [Fact]
    public void Invalid_seed_layouts_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
                UnitSeed.Battle(2, KernelSide.Player0, 1, 1),
            ]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 4, 1)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 5, hp: 6)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 5, hp: 5, dead: true)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 5, hp: 0)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
                UnitSeed.Battle(1, KernelSide.Player1, 4, 1),
            ]));
    }
}

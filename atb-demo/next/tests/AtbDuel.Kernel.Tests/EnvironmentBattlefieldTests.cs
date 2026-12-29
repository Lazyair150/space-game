using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// Environment concept: the kernel runs on an injected battlefield layout. Position
/// materialization, seed validation, distance, adjacency and round compaction all ask the
/// concept; no flow branches on a cells-per-side number.
/// </summary>
public sealed class EnvironmentBattlefieldTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 1, 2, 1);

    private static BattlefieldLayout DuelLayout(
        Func<BattlefieldPosition, BattlefieldPosition, int>? distance = null)
        => new(
            "test-duel",
            [
                new BattlefieldPosition("L", KernelSide.Player0, 1, 10, []),
                new BattlefieldPosition("R", KernelSide.Player1, 1, 20, []),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["L"],
                [KernelSide.Player1] = ["R"],
            },
            distance);

    [Fact]
    public void Match_materializes_positions_from_the_battlefield_concept_and_validates_home_cells()
    {
        var layout = DuelLayout();
        var match = KernelMatch.Create(
            5,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 10, 1),
                UnitSeed.Battle(2, KernelSide.Player1, 20, 50),
            ],
            battlefield: layout);

        Assert.Equal("test-duel", match.State.Battle.Battlefield.Id);
        Assert.Equal(["L", "R"], match.State.Battle.Positions.Select(position => position.Id).ToArray());
        Assert.Equal([10, 20], match.State.Battle.Positions.Select(position => position.Cell).ToArray());
        Assert.Equal("L", match.State.Battle.Find(Id(1))!.PositionId);
        Assert.Equal(Id(2), match.State.Battle.FindPosition("R")!.OccupantUnitId);

        // Seeding into another side's home cell, or a cell that is not a home position at all, fails.
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            5,
            [UnitSeed.Battle(1, KernelSide.Player0, 20, 1)],
            battlefield: layout));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            5,
            [UnitSeed.Battle(1, KernelSide.Player0, 11, 1)],
            battlefield: layout));
    }

    [Fact]
    public void Distance_operator_of_the_battlefield_concept_decides_weapon_reach()
    {
        Assert.Equal(10, DuelLayout().Distance("L", "R"));

        // Same cells, default distance 10: a range-1 blade cannot reach the enemy.
        var far = StartPending(DuelLayout());
        var farPreview = far.PreviewPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]));
        Assert.Equal(ActionRejectCode.TargetOutOfRange, farPreview.Reject!.Code);

        // Same cells, concept supplies distance 1: the same blade reaches the enemy.
        var near = StartPending(DuelLayout((_, _) => 1));
        var nearPreview = near.PreviewPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]));
        Assert.True(nearPreview.Accepted, nearPreview.Reject?.Code.ToString());
    }

    [Fact]
    public void Prep_swap_adjacency_is_answered_by_the_battlefield_concept()
    {
        var isolated = new BattlefieldLayout(
            "isolated-pair",
            [
                new BattlefieldPosition("I1", KernelSide.Player0, 1, 1, []),
                new BattlefieldPosition("I2", KernelSide.Player0, 2, 2, []),
                new BattlefieldPosition("E1", KernelSide.Player1, 1, 3, []),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["I1", "I2"],
                [KernelSide.Player1] = ["E1"],
            });
        var linked = new BattlefieldLayout(
            "linked-pair",
            [
                new BattlefieldPosition("I1", KernelSide.Player0, 1, 1, ["I2"]),
                new BattlefieldPosition("I2", KernelSide.Player0, 2, 2, ["I1"]),
                new BattlefieldPosition("E1", KernelSide.Player1, 1, 3, []),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["I1", "I2"],
                [KernelSide.Player1] = ["E1"],
            });

        var swap = new KernelPlan([new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "I2")]);
        var isolatedMatch = StartPending(isolated);
        Assert.Equal(ActionRejectCode.TargetNotAdjacent, isolatedMatch.PreviewPlan(swap).Reject!.Code);

        var linkedMatch = StartPending(linked);
        Assert.True(linkedMatch.PreviewPlan(swap).Accepted);
    }

    [Fact]
    public void Round_compaction_uses_the_battlefield_home_order_and_cells()
    {
        // Home order deliberately reversed relative to the default line: low cells are front here.
        var layout = new BattlefieldLayout(
            "reversed-home",
            [
                new BattlefieldPosition("P0-1", KernelSide.Player0, 1, 1, ["P0-2"]),
                new BattlefieldPosition("P0-2", KernelSide.Player0, 2, 2, ["P0-1"]),
                new BattlefieldPosition("P1-1", KernelSide.Player1, 1, 3, ["P1-2"]),
                new BattlefieldPosition("P1-2", KernelSide.Player1, 2, 4, ["P1-1"]),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["P0-1", "P0-2"],
                [KernelSide.Player1] = ["P1-2", "P1-1"],
            });
        var match = KernelMatch.Create(
            11,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 2, 1),
                UnitSeed.Battle(2, KernelSide.Player0, 1, 100, dead: true),
                UnitSeed.Battle(3, KernelSide.Player1, 3, 2),
                UnitSeed.Battle(4, KernelSide.Player1, 4, 100, dead: true),
            ],
            battlefield: layout);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.True(match.CompletePendingAction());
        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(3), match.State.Battle.PendingUnitId);
        Assert.True(match.CompletePendingAction());

        var battle = match.State.Battle;
        Assert.Equal(2, battle.Round);
        // Player 0's survivor starts on the rear cell 2 and is pulled to its declared front cell 1.
        Assert.Equal(1, battle.Find(Id(1))!.Cell);
        Assert.Equal("P0-1", battle.Find(Id(1))!.PositionId);
        // Player 1's survivor starts on cell 3 and is pulled to its declared front cell 4.
        Assert.Equal(4, battle.Find(Id(3))!.Cell);
        Assert.Equal("P1-2", battle.Find(Id(3))!.PositionId);
        var advanced = match.Events.Select(entry => entry.Event).OfType<UnitAdvanced>()
            .Select(entry => (entry.Unit, entry.FromCell, entry.ToCell))
            .ToArray();
        Assert.Contains((Id(1), 2, 1), advanced);
        Assert.Contains((Id(3), 3, 4), advanced);
    }

    [Fact]
    public void Replay_roundtrips_a_custom_battlefield_and_rejects_a_mismatched_one()
    {
        var layout = DuelLayout();
        var match = KernelMatch.Create(
            17,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 10, 1, currentWeapon: Blade),
                UnitSeed.Battle(2, KernelSide.Player1, 20, 50),
            ],
            battlefield: layout);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());
        var log = match.ExportReplay();
        Assert.Equal("test-duel", log.Battlefield.Id);

        var same = KernelMatch.Replay(
            log,
            new KernelRuleset(KernelRuleset.BaselineId, TimingPolicySet.Default, ActionRegistry.Default, Battlefield: layout));
        Assert.True(same.Ok, same.Failure?.Code.ToString());
        Assert.Equal(log.FinalDigest, same.Match!.ExportReplay().FinalDigest);

        var mismatched = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.False(mismatched.Ok);
        Assert.Equal(ReplayFailureCode.ConfigurationMismatch, mismatched.Failure!.Code);
    }

    private static KernelMatch StartPending(BattlefieldLayout layout)
    {
        var match = KernelMatch.Create(
            7,
            [
                UnitSeed.Battle(1, KernelSide.Player0, layout.HomePositions(KernelSide.Player0)[0].Cell, 1, currentWeapon: Blade),
                UnitSeed.Battle(2, KernelSide.Player1, layout.HomePositions(KernelSide.Player1)[0].Cell, 50),
            ],
            battlefield: layout);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(new UnitId(1), match.State.Battle.PendingUnitId);
        return match;
    }

    [Fact]
    public void Target_occlusion_uses_cell_order_on_custom_battlefields_even_when_positions_are_not_stored_in_order()
    {
        var layout = new BattlefieldLayout(
            "shuffled-linear",
            [
                new BattlefieldPosition("P1-2", KernelSide.Player1, 2, 5, ["P1-1", "P1-3"]),
                new BattlefieldPosition("P0-1", KernelSide.Player0, 1, 1, ["P0-2"]),
                new BattlefieldPosition("P1-1", KernelSide.Player1, 1, 4, ["P1-2", "P0-3"]),
                new BattlefieldPosition("P0-3", KernelSide.Player0, 3, 3, ["P0-2", "P1-1"]),
                new BattlefieldPosition("P0-2", KernelSide.Player0, 2, 2, ["P0-1", "P0-3"]),
                new BattlefieldPosition("P1-3", KernelSide.Player1, 3, 6, ["P1-2"]),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["P0-3", "P0-2", "P0-1"],
                [KernelSide.Player1] = ["P1-1", "P1-2", "P1-3"],
            });

        Assert.Equal(["P1-1", "P1-2"], layout.TraceLine("P0-3", "P1-2", 2).Select(position => position.Id).ToArray());
        Assert.Equal(["P0-3", "P0-2"], layout.TraceLine("P1-1", "P0-2", 2).Select(position => position.Id).ToArray());

        var weapon = new WeaponProfile(
            "frontline-custom", "spear", 0, TargetMode.Single, 1, 5, 3,
            CanSelectTargetsBehindUnits: false);
        var match = KernelMatch.Create(
            7,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: weapon),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
                UnitSeed.Battle(3, KernelSide.Player1, 5, 50),
            ],
            battlefield: layout);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
            Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);

        var rear = match.PreviewPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(3))]));
        Assert.False(rear.Accepted);
        Assert.Equal(ActionRejectCode.TargetNotAllowed, rear.Reject!.Code);

        var front = match.PreviewPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]));
        Assert.True(front.Accepted);
    }
    [Fact]
    public void Layout_indexes_and_position_queries_share_the_frozen_position_nodes()
    {
        var leftAdjacency = new List<string> { "R" };
        var rightAdjacency = new List<string> { "L" };
        var left = new BattlefieldPosition("L", KernelSide.Player0, 1, 10, leftAdjacency);
        var right = new BattlefieldPosition("R", KernelSide.Player1, 1, 20, rightAdjacency);
        var layout = new BattlefieldLayout(
            "frozen-position-indexes",
            [left, right],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["L"],
                [KernelSide.Player1] = ["R"],
            });

        leftAdjacency.Clear();
        rightAdjacency.Clear();

        var indexedLeft = layout.FindPosition("L")!;
        var indexedRight = layout.FindByCell(20)!;
        Assert.Same(layout.Positions[0], indexedLeft);
        Assert.Same(layout.Positions[1], indexedRight);
        Assert.Same(indexedLeft, layout.HomePositions(KernelSide.Player0)[0]);
        Assert.Same(indexedRight, layout.HomePositions(KernelSide.Player1)[0]);
        Assert.True(layout.AreAdjacent("L", "R"));
        Assert.True(layout.AreAdjacent(left, right));
        Assert.True(layout.HasAdjacentPositions(left));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)indexedLeft.AdjacentPositionIds)[0] = "missing");
    }

    [Fact]
    public void Distance_operator_is_frozen_and_signature_covers_every_direction()
    {
        var currentDistance = 10;
        var layout = DuelLayout((_, _) => currentDistance);
        var signature = layout.Signature;

        currentDistance = 1;

        Assert.Equal(10, layout.Distance("L", "R"));
        Assert.Equal(signature, layout.Signature);

        var forward = new BattlefieldLayout(
            "directional-signature",
            [
                new BattlefieldPosition("L", KernelSide.Player0, 1, 10, []),
                new BattlefieldPosition("R", KernelSide.Player1, 1, 20, []),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["L"],
                [KernelSide.Player1] = ["R"],
            },
            (from, to) => from.Id == "L" && to.Id == "R" ? 3 :
                          from.Id == "R" && to.Id == "L" ? 7 : 0);
        var reverseChanged = new BattlefieldLayout(
            "directional-signature",
            [
                new BattlefieldPosition("L", KernelSide.Player0, 1, 10, []),
                new BattlefieldPosition("R", KernelSide.Player1, 1, 20, []),
            ],
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["L"],
                [KernelSide.Player1] = ["R"],
            },
            (from, to) => from.Id == "L" && to.Id == "R" ? 3 :
                          from.Id == "R" && to.Id == "L" ? 8 : 0);

        Assert.Equal(3, forward.Distance("L", "R"));
        Assert.Equal(7, forward.Distance("R", "L"));
        Assert.NotEqual(forward.Signature, reverseChanged.Signature);
    }
}

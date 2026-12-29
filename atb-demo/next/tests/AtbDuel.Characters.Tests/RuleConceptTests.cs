using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Rule strategy concepts: victory, settlement and movement are independent injectable
/// declarations. Kernel flow compiles them; no concrete rule literal is embedded in commands.
/// </summary>
public sealed class RuleConceptTests
{
    [Fact]
    public void Standard_ruleset_declares_baseline_strategies()
    {
        var standard = RuleSetDefinition.Standard;

        Assert.Equal("elimination", standard.Victory.Id);
        Assert.Equal(VictoryCriterion.Elimination, standard.Victory.Criterion);
        Assert.Equal("armor-absorption", standard.Settlement.Id);
        Assert.Equal(SettlementMode.ArmorAbsorption, standard.Settlement.Mode);
        Assert.Equal("hold-positions", standard.Movement.Id);
        Assert.Equal(MovementMode.HoldPositions, standard.Movement.Mode);
        Assert.Same(MovementDefinition.HoldPositions, standard.Movement);
    }

    [Fact]
    public void Any_strategy_can_be_replaced_independently()
    {
        var firstFall = new RuleSetDefinition(victory: VictoryDefinition.FirstFall);
        Assert.Equal(VictoryCriterion.FirstFall, firstFall.Victory.Criterion);
        Assert.Equal(SettlementMode.ArmorAbsorption, firstFall.Settlement.Mode);
        Assert.Equal(MovementMode.HoldPositions, firstFall.Movement.Mode);

        var direct = new RuleSetDefinition(settlement: SettlementDefinition.DirectHp);
        Assert.Equal(SettlementMode.DirectHp, direct.Settlement.Mode);
        Assert.Equal(VictoryCriterion.Elimination, direct.Victory.Criterion);

        var compact = new RuleSetDefinition(movement: MovementDefinition.CompactFrontFirst);
        Assert.Equal("compact-front-first", compact.Movement.Id);
        Assert.Equal(MovementMode.CompactFrontFirst, compact.Movement.Mode);
        Assert.Equal(VictoryCriterion.Elimination, compact.Victory.Criterion);
    }

    [Fact]
    public void Absent_strategies_fall_back_to_standard()
    {
        var empty = new RuleSetDefinition(null, null, null);

        Assert.Same(VictoryDefinition.Standard, empty.Victory);
        Assert.Same(SettlementDefinition.Standard, empty.Settlement);
        Assert.Same(MovementDefinition.Standard, empty.Movement);
    }

    [Fact]
    public void Strategies_reject_missing_ids_and_unknown_modes()
    {
        Assert.Throws<ArgumentException>(() => new VictoryDefinition(" ", VictoryCriterion.Elimination));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VictoryDefinition("bad", (VictoryCriterion)9));
        Assert.Throws<ArgumentException>(() => new SettlementDefinition(" ", SettlementMode.ArmorAbsorption));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SettlementDefinition("bad", (SettlementMode)9));
        Assert.Throws<ArgumentException>(() => new MovementDefinition(" ", MovementMode.CompactFrontFirst));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MovementDefinition("bad", (MovementMode)9));
    }
}

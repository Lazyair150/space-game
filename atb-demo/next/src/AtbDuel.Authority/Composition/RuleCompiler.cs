using AtbDuel.Characters;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single compilation point from the public rule strategy concepts to the kernel's internal
/// strategy objects. Kernel flow only calls the compiled policies, never the public model.
/// </summary>
internal static class RuleCompiler
{
    public static RuleSetLayout ToKernel(RuleSetDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new RuleSetLayout(
            definition.Victory.Id,
            definition.Settlement.Id,
            definition.Movement.Id,
            definition.Unarmed.Id,
            ToVictory(definition.Victory),
            ToSettlement(definition.Settlement),
            ToMovement(definition.Movement),
            ToUnarmed(definition.Unarmed));
    }

    private static IRoundOutcomePolicy ToVictory(VictoryDefinition definition) => definition.Criterion switch
    {
        VictoryCriterion.Elimination => new EliminationOutcomePolicy(),
        VictoryCriterion.FirstFall => new FirstFallOutcomePolicy(),
        _ => throw new ArgumentOutOfRangeException(nameof(definition), "Unknown victory criterion."),
    };

    private static IDamageSettlementPolicy ToSettlement(SettlementDefinition definition) => definition.Mode switch
    {
        SettlementMode.ArmorAbsorption => new ArmorAbsorptionSettlementPolicy(),
        SettlementMode.DirectHp => new DirectHpSettlementPolicy(),
        _ => throw new ArgumentOutOfRangeException(nameof(definition), "Unknown settlement mode."),
    };

    private static ICompactionPolicy ToMovement(MovementDefinition definition) => definition.Mode switch
    {
        MovementMode.CompactFrontFirst => new FrontFirstCompactionPolicy(),
        MovementMode.HoldPositions => new HoldPositionsCompactionPolicy(),
        _ => throw new ArgumentOutOfRangeException(nameof(definition), "Unknown movement mode."),
    };

    private static WeaponProfile? ToUnarmed(UnarmedDefinition definition) => definition.Mode switch
    {
        UnarmedMode.NoAttack => null,
        UnarmedMode.BasicStrike => new WeaponProfile(
            definition.Id,
            string.Empty,
            0,
            TargetMode.Single,
            definition.HitCount,
            definition.DamagePerHit,
            definition.Range),
        _ => throw new ArgumentOutOfRangeException(nameof(definition), "Unknown unarmed mode."),
    };
}

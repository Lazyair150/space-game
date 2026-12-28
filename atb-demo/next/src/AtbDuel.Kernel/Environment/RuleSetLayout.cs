namespace AtbDuel.Kernel;

/// <summary>
/// Pure damage settlement strategy. The kernel invokes the injected policy at weapon and skill
/// resolution points; no concrete settlement formula is embedded in the action flow.
/// </summary>
internal interface IDamageSettlementPolicy
{
    DamageSettlementResult ResolveWeaponAttack(
        WeaponProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints);

    DamageSettlementResult ResolveAttackDamage(
        AttackDamageProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints);

    DamageSettlementResult ResolveSkillEffects(
        IReadOnlyList<SkillEffectSpec>? effects,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)CombatChannelRules.Scale);
}

internal sealed class ArmorAbsorptionSettlementPolicy : IDamageSettlementPolicy
{
    public DamageSettlementResult ResolveWeaponAttack(
        WeaponProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints)
        => DamageSettlement.ResolveWeaponAttack(profile, attack, defense, segmentMultiplierBasisPoints);

    public DamageSettlementResult ResolveAttackDamage(
        AttackDamageProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints)
        => DamageSettlement.ResolveAttackDamage(profile, attack, defense, segmentMultiplierBasisPoints);

    public DamageSettlementResult ResolveSkillEffects(
        IReadOnlyList<SkillEffectSpec>? effects,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)CombatChannelRules.Scale)
        => DamageSettlement.ResolveSkillEffects(effects, defense, segmentMultiplierBasisPoints);
}

/// <summary>Settlement strategy that bypasses armor pools and channel resistance entirely.</summary>
internal sealed class DirectHpSettlementPolicy : IDamageSettlementPolicy
{
    public DamageSettlementResult ResolveWeaponAttack(
        WeaponProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints)
        => DamageSettlement.ResolveWeaponAttack(
            profile,
            attack,
            Unarmored(defense),
            segmentMultiplierBasisPoints);

    public DamageSettlementResult ResolveAttackDamage(
        AttackDamageProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints)
        => DamageSettlement.ResolveAttackDamage(profile, attack, Unarmored(defense), segmentMultiplierBasisPoints);

    public DamageSettlementResult ResolveSkillEffects(
        IReadOnlyList<SkillEffectSpec>? effects,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)CombatChannelRules.Scale)
        => DamageSettlement.ResolveSkillEffects(effects, Unarmored(defense), segmentMultiplierBasisPoints);

    private static TargetDefenseState Unarmored(TargetDefenseState defense)
        => new(0, 0, Enumerable.Repeat((int)CombatChannelRules.Scale, CombatChannelRules.ChannelCount).ToArray());
}

/// <summary>
/// Round-end movement strategy. The Compaction stage delegates here; holding position is a
/// legal policy with no movement, not an error branch.
/// </summary>
internal interface ICompactionPolicy
{
    void Compact(TimingContext ctx, BattlefieldLayout battlefield);
}

internal sealed class FrontFirstCompactionPolicy : ICompactionPolicy
{
    public void Compact(TimingContext ctx, BattlefieldLayout battlefield)
    {
        ArgumentNullException.ThrowIfNull(battlefield);
        var battle = ctx.Battle;
        bool IsDead(UnitState unit) => ctx.Facts.Query(StateSubjects.Unit(unit.Id)).Dead;

        foreach (var side in new[] { KernelSide.Player0, KernelSide.Player1 })
        {
            var home = battlefield.HomePositions(side);
            var frontIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var index = 0; index < home.Count; index++)
            {
                frontIndex[home[index].Id] = index;
            }

            var ordered = battle.Units
                .Where(u => !IsDead(u) && u.Side == side)
                .OrderBy(u => OrderKey(battle.PositionFor(u.Id), frontIndex))
                .ThenBy(u => u.Id)
                .ToList();
            if (ordered.Count > home.Count)
            {
                throw new InvalidOperationException(
                    $"Battlefield '{battlefield.Id}' provides {home.Count} home positions for {side} but {ordered.Count} survivors remain.");
            }

            var targets = home.Take(ordered.Count).Select(position => position.Cell).ToArray();
            var previousCells = ordered.ToDictionary(unit => unit.Id, unit => battle.PositionFor(unit.Id)!.Cell);
            battle.CompactSide(side, ordered, targets);
            foreach (var unit in ordered)
            {
                var fromCell = previousCells[unit.Id];
                var toCell = battle.PositionFor(unit.Id)!.Cell;
                if (fromCell != toCell)
                    ctx.Emit(new UnitAdvanced(unit.Id, fromCell, toCell));
            }
        }
    }

    private static int OrderKey(BattlePositionState? position, Dictionary<string, int> frontIndex)
        => position is not null && frontIndex.TryGetValue(position.Id, out var index) ? index : int.MaxValue;
}

internal sealed class HoldPositionsCompactionPolicy : ICompactionPolicy
{
    public void Compact(TimingContext ctx, BattlefieldLayout battlefield)
    {
        // Survivors retain their cells; dead units were already removed by the DefeatCleanup stage.
    }
}

/// <summary>Per-round victory rule (02 §11.3/§11.4): both sides alive continue; one side wins; none draws.</summary>
internal sealed class EliminationOutcomePolicy : IRoundOutcomePolicy
{
    public KernelOutcome Resolve(TimingContext ctx)
    {
        var p0Alive = ctx.Battle.Units.Any(u =>
            u.Side == KernelSide.Player0 && !ctx.Facts.Query(StateSubjects.Unit(u.Id)).Dead);
        var p1Alive = ctx.Battle.Units.Any(u =>
            u.Side == KernelSide.Player1 && !ctx.Facts.Query(StateSubjects.Unit(u.Id)).Dead);
        if (p0Alive && p1Alive)
        {
            return KernelOutcome.Ongoing;
        }

        if (!p0Alive && !p1Alive)
        {
            return KernelOutcome.Draw;
        }

        return p0Alive ? KernelOutcome.Player0Win : KernelOutcome.Player1Win;
    }
}

/// <summary>First-fall victory rule: the first side with a casualty loses; symmetric casualties continue.</summary>
internal sealed class FirstFallOutcomePolicy : IRoundOutcomePolicy
{
    public KernelOutcome Resolve(TimingContext ctx) => Resolve(new RoundSettlementContext(ctx, 0, false, false));

    public KernelOutcome Resolve(RoundSettlementContext ctx)
    {
        if (ctx.P0Fallen == ctx.P1Fallen)
        {
            return KernelOutcome.Ongoing;
        }

        return ctx.P0Fallen ? KernelOutcome.Player1Win : KernelOutcome.Player0Win;
    }
}

/// <summary>
/// Kernel-runtime image of the injected rule strategy concepts. Its signature is part of the
/// replay configuration digest so that rebuilt matches run under the same rule strategies.
/// </summary>
internal sealed record RuleSetLayout(
    string VictoryId,
    string SettlementId,
    string MovementId,
    string UnarmedId,
    IRoundOutcomePolicy Victory,
    IDamageSettlementPolicy Settlement,
    ICompactionPolicy Compaction,
    WeaponProfile? Unarmed)
{
    internal static readonly IRoundOutcomePolicy DefaultOutcome = new EliminationOutcomePolicy();
    internal static readonly IDamageSettlementPolicy DefaultSettlement = new ArmorAbsorptionSettlementPolicy();
    internal static readonly ICompactionPolicy DefaultCompaction = new FrontFirstCompactionPolicy();
    internal static readonly WeaponProfile DefaultUnarmed = new(
        Id: "unarmed-basic",
        CategoryId: string.Empty,
        TickModifier: 0,
        AttackMode: TargetMode.Single,
        HitCount: 1,
        DamagePerHit: 1,
        Range: 1);

    public static RuleSetLayout Default { get; } = new(
        "elimination",
        "armor-absorption",
        "compact-front-first",
        "unarmed-basic",
        DefaultOutcome,
        DefaultSettlement,
        DefaultCompaction,
        DefaultUnarmed);

    public string Signature => $"victory={VictoryId};settlement={SettlementId};movement={MovementId};unarmed={UnarmedId}";

    /// <summary>
    /// Applies the compiled rule strategies onto the timing policy set used by all kernel stages.
    /// An explicitly supplied kernel policy override wins over the concept defaults; the authority
    /// composition root supplies only concept strategies and therefore always takes these values.
    /// </summary>
    public TimingPolicySet Apply(TimingPolicySet policies) => policies with
    {
        Outcome = ReferenceEquals(policies.Outcome, DefaultOutcome) ? Victory : policies.Outcome,
        Settlement = ReferenceEquals(policies.Settlement, DefaultSettlement) ? Settlement : policies.Settlement,
        Compaction = ReferenceEquals(policies.Compaction, DefaultCompaction) ? Compaction : policies.Compaction,
        Unarmed = ReferenceEquals(policies.Unarmed, DefaultUnarmed) ? Unarmed : policies.Unarmed,
    };
}

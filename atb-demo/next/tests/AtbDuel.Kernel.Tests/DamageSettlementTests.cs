using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class DamageSettlementTests
{
    private static readonly int[] BaselineResistance =
        Enumerable.Repeat((int)CombatChannelRules.Scale, CombatChannelRules.ChannelCount).ToArray();

    private static TargetDefenseState Defense(int physical, int magic, params (CombatChannel Channel, int BasisPoints)[] resistances)
    {
        var values = (int[])BaselineResistance.Clone();
        foreach (var (channel, basisPoints) in resistances)
        {
            values[(int)channel] = basisPoints;
        }

        return new TargetDefenseState(physical, magic, values);
    }

    private static WeaponProfile Weapon(
        IReadOnlyList<WeaponPanelComponent> panel,
        CombatWeaponKind kind = CombatWeaponKind.Physical,
        int physicalCoefficient = 0,
        int magicCoefficient = 0,
        IReadOnlyList<int>? multipliers = null)
        => new(
            "test-weapon",
            "blade",
            TickModifier: 0,
            TargetMode.Single,
            HitCount: 1,
            DamagePerHit: panel.Sum(component => component.Amount),
            Range: 1,
            SkillIds: [],
            DamagePanel: panel,
            AttackKind: kind,
            PhysicalCoefficientBasisPoints: physicalCoefficient,
            MagicCoefficientBasisPoints: magicCoefficient,
            SegmentMultipliersBasisPoints: multipliers);

    [Fact]
    public void Physical_weapon_uses_base_plus_coefficient_and_distributes_by_panel_ratio()
    {
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Strike, 10), new WeaponPanelComponent(CombatChannel.Slash, 10)],
            physicalCoefficient: 5000);
        var result = DamageSettlement.ResolveWeaponAttack(
            weapon,
            new CombatantAttack(PhysicalAttack: 10, MagicAttack: 99),
            Defense(0, 0));

        // T = (10 + 10) + 0.5 * 10 = 25; with no armor all 25 overflows to HP.
        Assert.Equal(25, result.HpLossRounded);
        Assert.Equal(0, result.PhysicalArmorSpentRounded);
        Assert.All(result.Outcomes, outcome => Assert.Equal(CombatChannelRules.LayerOf(outcome.Channel!.Value), outcome.Layer!.Value));
    }

    [Fact]
    public void Magic_weapon_uses_magic_attack_and_ignores_physical_attack()
    {
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Wood, 10)],
            kind: CombatWeaponKind.Magic,
            magicCoefficient: 5000);
        var result = DamageSettlement.ResolveWeaponAttack(
            weapon,
            new CombatantAttack(PhysicalAttack: 999, MagicAttack: 10),
            Defense(0, 0));

        Assert.Equal(15, result.HpLossRounded);
    }

    [Fact]
    public void Channel_consumption_divides_by_kc_and_armor_absorbs_before_true_hp()
    {
        var first = DamageSettlement.ResolveSkillEffects(
            [new SkillEffectSpec(CombatChannel.Strike, 90)],
            Defense(100, 0, (CombatChannel.Strike, 14000)));

        // consume = 90 / 1.4 = 64.285... -> 64 armor spent; no overflow yet.
        Assert.Equal(64, first.PhysicalArmorSpentRounded);
        Assert.Equal(0, first.HpLossRounded);
        Assert.False(first.BrokeArmor);

        var second = DamageSettlement.ResolveSkillEffects(
            [new SkillEffectSpec(CombatChannel.Strike, 90)],
            Defense(36, 0, (CombatChannel.Strike, 14000)));

        // consume 64.285; armor 36 absorbs the rest, 28.285 overflows -> 28 HP; channel broke armor.
        Assert.Equal(36, second.PhysicalArmorSpentRounded);
        Assert.Equal(28, second.HpLossRounded);
        Assert.True(second.BrokeArmor);
        Assert.True(second.Outcomes[0].BrokeArmor);
    }

    [Fact]
    public void Elemental_channel_consumes_magic_armor_and_never_touches_physical_armor()
    {
        var result = DamageSettlement.ResolveSkillEffects(
            [new SkillEffectSpec(CombatChannel.Fire, 100)],
            Defense(100, 60, (CombatChannel.Fire, 15000)));

        // consume = 100 / 1.5 = 66.67; magic armor absorbs 60, 6.67 overflows -> 7 HP.
        Assert.Equal(0, result.PhysicalArmorSpentRounded);
        Assert.Equal(60, result.MagicArmorSpentRounded);
        Assert.Equal(7, result.HpLossRounded);
        Assert.True(result.BrokeArmor);
        Assert.Equal(ArmorLayerKind.Magic, result.Outcomes[0].Layer);
    }

    [Fact]
    public void Multi_channel_weapon_can_consume_both_armor_pools_in_one_attack()
    {
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Slash, 2), new WeaponPanelComponent(CombatChannel.Fire, 1)],
            physicalCoefficient: 0);
        var result = DamageSettlement.ResolveWeaponAttack(weapon, new CombatantAttack(0, 0), Defense(10, 10));

        Assert.Equal(2, result.PhysicalArmorSpentRounded);
        Assert.Equal(1, result.MagicArmorSpentRounded);
        Assert.Equal(0, result.HpLossRounded);
        Assert.False(result.BrokeArmor);
        Assert.Equal(2, result.Outcomes.Count);
    }

    [Fact]
    public void Healing_and_channel_less_damage_bypass_armor_and_kc()
    {
        var heal = DamageSettlement.ResolveSkillEffects(
            [new SkillEffectSpec(null, -5)],
            Defense(100, 100, (CombatChannel.Fire, 20000)));
        Assert.Equal(5, heal.Healing);
        Assert.Equal(0, heal.HpLossRounded);
        Assert.Equal(0, heal.PhysicalArmorSpentRounded);
        Assert.Equal(0, heal.MagicArmorSpentRounded);

        var trueDamage = DamageSettlement.ResolveSkillEffects(
            [new SkillEffectSpec(null, 4)],
            Defense(100, 100, (CombatChannel.Strike, 20000)));
        Assert.Equal(4, trueDamage.HpLossRounded);
        Assert.Equal(0, trueDamage.PhysicalArmorSpentRounded);
        Assert.True(trueDamage.BrokeArmor);
        Assert.True(trueDamage.Outcomes[0].BypassedArmor);
    }

    [Fact]
    public void Segment_multiplier_scales_raw_damage_without_changing_panel_structure()
    {
        var weapon = Weapon([new WeaponPanelComponent(CombatChannel.Slash, 10)]);
        var full = DamageSettlement.ResolveWeaponAttack(weapon, new CombatantAttack(0, 0), Defense(0, 0));
        var half = DamageSettlement.ResolveWeaponAttack(weapon, new CombatantAttack(0, 0), Defense(0, 0), segmentMultiplierBasisPoints: 5000);

        Assert.Equal(10, full.HpLossRounded);
        Assert.Equal(5, half.HpLossRounded);
    }

    [Fact]
    public void Combo_multipliers_are_budgeted_by_weapon_validation()
    {
        // 0.35 + 0.35 + 0.50 = 1.20 satisfies the <= 1.30 total budget and the 55% single-segment cap.
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Strike, 10)],
            multipliers: [3500, 3500, 5000]);
        var total = Enumerable.Range(0, 3)
            .Select(index => DamageSettlement.ResolveWeaponAttack(
                weapon,
                new CombatantAttack(0, 0),
                Defense(0, 0),
                weapon.SegmentMultiplier(index)).HpLossRounded)
            .Sum();

        Assert.Equal(13, total);
    }

    [Fact]
    public void Magic_weapon_distributes_damage_over_multiple_elemental_channels()
    {
        var weapon = Weapon(
        [
            new WeaponPanelComponent(CombatChannel.Fire, 2),
            new WeaponPanelComponent(CombatChannel.Water, 1),
            new WeaponPanelComponent(CombatChannel.Wood, 1),
        ],
        kind: CombatWeaponKind.Magic,
        magicCoefficient: 1000);
        var result = DamageSettlement.ResolveWeaponAttack(
            weapon,
            new CombatantAttack(PhysicalAttack: 500, MagicAttack: 10),
            Defense(0, 0));

        Assert.Equal(5, result.HpLossRounded);
        Assert.Equal(
            [CombatChannel.Fire, CombatChannel.Water, CombatChannel.Wood],
            result.Outcomes.Select(outcome => outcome.Channel!.Value).ToArray());
    }


    [Fact]
    public void Weapon_and_attribute_scaled_skill_profiles_produce_identical_channel_settlement()
    {
        var cases = new[]
        {
            (
                Weapon: Weapon(
                [
                    new WeaponPanelComponent(CombatChannel.Strike, 7),
                    new WeaponPanelComponent(CombatChannel.Slash, 5),
                    new WeaponPanelComponent(CombatChannel.Fire, 8),
                ],
                kind: CombatWeaponKind.Physical,
                physicalCoefficient: 3750),
                Attack: new CombatantAttack(PhysicalAttack: 17, MagicAttack: 999),
                Defense: Defense(
                    8,
                    5,
                    (CombatChannel.Strike, 12500),
                    (CombatChannel.Fire, 15000)),
                SegmentMultiplier: 6500),
            (
                Weapon: Weapon(
                [
                    new WeaponPanelComponent(CombatChannel.Fire, 9),
                    new WeaponPanelComponent(CombatChannel.Water, 6),
                    new WeaponPanelComponent(CombatChannel.Earth, 3),
                ],
                kind: CombatWeaponKind.Magic,
                magicCoefficient: 6250),
                Attack: new CombatantAttack(PhysicalAttack: 999, MagicAttack: 13),
                Defense: Defense(
                    4,
                    7,
                    (CombatChannel.Fire, 8000),
                    (CombatChannel.Water, 13500),
                    (CombatChannel.Earth, 11000)),
                SegmentMultiplier: 8500),
        };

        foreach (var testCase in cases)
        {
            var weaponResult = DamageSettlement.ResolveWeaponAttack(
                testCase.Weapon,
                testCase.Attack,
                testCase.Defense,
                testCase.SegmentMultiplier);
            var skillResult = DamageSettlement.ResolveAttackDamage(
                testCase.Weapon.EffectiveAttackDamageProfile,
                testCase.Attack,
                testCase.Defense,
                testCase.SegmentMultiplier);

            Assert.Equal(weaponResult.PhysicalArmorSpentFixed, skillResult.PhysicalArmorSpentFixed);
            Assert.Equal(weaponResult.MagicArmorSpentFixed, skillResult.MagicArmorSpentFixed);
            Assert.Equal(weaponResult.HpLossFixed, skillResult.HpLossFixed);
            Assert.Equal(weaponResult.Healing, skillResult.Healing);
            Assert.Equal(weaponResult.Outcomes.ToArray(), skillResult.Outcomes.ToArray());
        }
    }

}

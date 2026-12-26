using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class CombatContentTests
{
    [Fact]
    public void Magic_weapon_requires_one_elemental_channel_and_positive_magic_coefficient()
    {
        var wrongChannel = new WeaponDefinition(
            "w-bad-magic", "坏法杖", "staff", HitCount: 1, Range: 3,
            WeaponTargetMode.Single, TickModifier: 0,
            DamagePanel: [new WeaponDamageComponent(DamageChannel.Strike, 3)],
            AttackKind: WeaponAttackKind.Magic,
            PhysicalCoefficientBasisPoints: 0,
            MagicCoefficientBasisPoints: 500);
        var codes = ContentValidation.Validate(wrongChannel).Select(error => error.Code).ToArray();
        Assert.Contains("weapon.panel.magic", codes);

        var validMagic = wrongChannel with
        {
            DamagePanel = [new WeaponDamageComponent(DamageChannel.Fire, 3)],
            PhysicalCoefficientBasisPoints = 500,
        };
        Assert.Empty(ContentValidation.Validate(validMagic));
    }

    [Fact]
    public void Physical_weapon_requires_a_physical_channel_and_at_most_one_elemental_channel()
    {
        var missingPhysical = new WeaponDefinition(
            "w-bad-phys", "坏刀", "blade", 1, 1, WeaponTargetMode.Single, 0,
            [new WeaponDamageComponent(DamageChannel.Fire, 2)],
            WeaponAttackKind.Physical, 500, 0);
        Assert.Contains("weapon.panel.physical", ContentValidation.Validate(missingPhysical).Select(e => e.Code));

        var twoElements = missingPhysical with
        {
            DamagePanel =
            [
                new WeaponDamageComponent(DamageChannel.Strike, 2),
                new WeaponDamageComponent(DamageChannel.Fire, 1),
                new WeaponDamageComponent(DamageChannel.Water, 1),
            ],
        };
        Assert.Contains("weapon.panel.elementalCount", ContentValidation.Validate(twoElements).Select(e => e.Code));
    }

    [Fact]
    public void Combo_segment_multipliers_validate_count_budget_and_single_segment_weight()
    {
        var weapon = new WeaponDefinition(
            "w-combo", "连招刀", "blade", 2, 1, WeaponTargetMode.Single, 0,
            [new WeaponDamageComponent(DamageChannel.Slash, 2)],
            SegmentMultipliersBasisPoints: [6000, 8000]);
        var codes = ContentValidation.Validate(weapon).Select(e => e.Code).ToArray();
        Assert.Contains("weapon.segmentMultipliers.budget", codes);
        Assert.Contains("weapon.segmentMultipliers.weight", codes);

        var mismatch = weapon with { SegmentMultipliersBasisPoints = [5500] };
        Assert.Contains("weapon.segmentMultipliers.count", ContentValidation.Validate(mismatch).Select(e => e.Code));

        var valid = weapon with { HitCount = 3, SegmentMultipliersBasisPoints = [3500, 3500, 5000] };
        Assert.Empty(ContentValidation.Validate(valid));
    }

    [Fact]
    public void Armor_requires_one_layer_and_caps_channel_coverage_at_three()
    {
        var mixedResistance = new ArmorDefinition(
            "armor-mixed", "混装甲", 5, 0,
            [
                new ChannelResistance(DamageChannel.Strike, 2000),
                new ChannelResistance(DamageChannel.Fire, 2000),
            ]);
        Assert.Contains("armor.resistance.mixed", ContentValidation.Validate(mixedResistance).Select(e => e.Code));

        var mixedPool = new ArmorDefinition(
            "armor-pool", "混池甲", 5, 0,
            [new ChannelResistance(DamageChannel.Fire, 2000)]);
        Assert.Contains("armor.pool.mixed", ContentValidation.Validate(mixedPool).Select(e => e.Code));

        var fourChannels = new ArmorDefinition(
            "armor-four", "四通道甲", 5, 0,
            [
                new ChannelResistance(DamageChannel.Strike, 2000),
                new ChannelResistance(DamageChannel.Wood, 2000),
                new ChannelResistance(DamageChannel.Fire, 2000),
                new ChannelResistance(DamageChannel.Earth, 2000),
            ]);
        Assert.Contains("armor.resistances.count", ContentValidation.Validate(fourChannels).Select(e => e.Code));

        var empty = new ArmorDefinition("armor-empty", "空甲", 0, 0);
        Assert.Contains("armor.pools.empty", ContentValidation.Validate(empty).Select(e => e.Code));

        var valid = new ArmorDefinition(
            "armor-ok", "铁甲", 4, 0,
            [
                new ChannelResistance(DamageChannel.Strike, 2500),
                new ChannelResistance(DamageChannel.Slash, 1500),
            ]);
        Assert.Empty(ContentValidation.Validate(valid));

        var magicValid = new ArmorDefinition(
            "armor-magic-ok", "火护符", 0, 3,
            [new ChannelResistance(DamageChannel.Fire, 3000)]);
        Assert.Empty(ContentValidation.Validate(magicValid));
    }

    [Fact]
    public void Skill_effect_components_enforce_sign_and_channel_rules()
    {
        var badHeal = new SkillDefinition(
            "sk-bad-heal", "坏治疗", "axe_hammer", SkillKind.Character, null,
            [
                new SkillPowerTierDefinition(1, 2, 5, 1, 1, SkillEffect.Heal, SkillTargetSide.Ally, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Strike, -5)]),
                new SkillPowerTierDefinition(2, 4, 7, 1, 1, SkillEffect.Heal, SkillTargetSide.Ally, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(null, -7)]),
                new SkillPowerTierDefinition(3, 6, 9, 1, 1, SkillEffect.Heal, SkillTargetSide.Ally, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(null, 9)]),
            ]);
        var codes = ContentValidation.Validate(badHeal).Select(e => e.Code).ToArray();
        Assert.Contains("skill.powerTier.effect.sign", codes);

        var magicDamage = badHeal with
        {
            Id = "sk-magic-damage",
            PowerTiers =
            [
                new SkillPowerTierDefinition(1, 2, 5, 1, 2, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Strike, 3), new SkillEffectComponent(DamageChannel.Fire, 2)]),
                new SkillPowerTierDefinition(2, 4, 7, 1, 2, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Strike, 4), new SkillEffectComponent(DamageChannel.Fire, 3)]),
                new SkillPowerTierDefinition(3, 6, 9, 1, 2, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Strike, 5), new SkillEffectComponent(DamageChannel.Fire, 4)]),
            ],
        };
        Assert.Empty(ContentValidation.Validate(magicDamage));
    }
}

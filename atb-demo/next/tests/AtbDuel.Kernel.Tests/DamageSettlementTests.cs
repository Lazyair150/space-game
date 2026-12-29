using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class DamageSettlementTests
{
    private static readonly int[] BaselineResistance =
        Enumerable.Repeat((int)CombatChannelRules.Scale, CombatChannelRules.ChannelCount).ToArray();

    [Fact]
    public void Fixed_round_div_handles_long_boundaries_without_intermediate_overflow()
    {
        Assert.Equal(long.MinValue, FixedRound.Div(long.MinValue, 1));
        Assert.Equal(-4611686018427387904L, FixedRound.Div(long.MinValue, 2));
        Assert.Equal(1L, FixedRound.Div(long.MaxValue, long.MaxValue));
        Assert.Equal(-1L, FixedRound.Div(long.MinValue, long.MaxValue));
        Assert.Equal(2L, FixedRound.Div(3, 2));
        Assert.Equal(-2L, FixedRound.Div(-3, 2));
    }

    [Fact]
    public void Attack_damage_profile_defensively_copies_and_validates_its_panel()
    {
        var source = new List<WeaponPanelComponent>
        {
            new(CombatChannel.Strike, 10),
            new(CombatChannel.Fire, 5),
        };
        var profile = new AttackDamageProfile(source, CombatWeaponKind.Physical, 2500);

        source.Clear();

        Assert.Equal(2, profile.Panel.Count);
        Assert.Equal(CombatChannel.Strike, profile.Panel[0].Channel);
        Assert.Equal(10, profile.Panel[0].Amount);
        var view = Assert.IsAssignableFrom<IList<WeaponPanelComponent>>(profile.Panel);
        Assert.Throws<NotSupportedException>(() => view.Clear());

        Assert.Throws<ArgumentNullException>(() =>
            new AttackDamageProfile(null!, CombatWeaponKind.Physical, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AttackDamageProfile([new WeaponPanelComponent((CombatChannel)99, 1)], CombatWeaponKind.Physical, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AttackDamageProfile([new WeaponPanelComponent(CombatChannel.Strike, -1)], CombatWeaponKind.Physical, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AttackDamageProfile([null!], CombatWeaponKind.Physical, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AttackDamageProfile([], (CombatWeaponKind)99, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AttackDamageProfile([], CombatWeaponKind.Physical, -1));
    }

    [Fact]
    public void Damage_composers_reject_negative_inputs_without_hiding_them_as_empty_damage()
    {
        var physical = new AttackDamageProfile(
            [new WeaponPanelComponent(CombatChannel.Strike, 10)],
            CombatWeaponKind.Physical,
            attributeCoefficientBasisPoints: 1000);
        var magic = new AttackDamageProfile(
            [new WeaponPanelComponent(CombatChannel.Fire, 10)],
            CombatWeaponKind.Magic,
            attributeCoefficientBasisPoints: 1000);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DamagePacketComposer.ComposeAttack(physical, new CombatantAttack(-1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DamagePacketComposer.ComposeAttack(magic, new CombatantAttack(0, -1)));
        // The unused attribute does not participate in this attack and must not block it.
        var valid = DamagePacketComposer.ComposeAttack(
            physical, new CombatantAttack(0, -1));
        Assert.Equal(10L * CombatChannelRules.Scale, valid.Components[0].RawDamageFixed);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DamagePacketComposer.ComposeAttack(physical, new CombatantAttack(0, 0), -1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DamagePacketComposer.ComposeEffects([new SkillEffectSpec(null, 1)], -1));
        Assert.Throws<ArgumentException>(() =>
            DamagePacketComposer.ComposeEffects([null!]));

        // Zero remains a valid way for an action segment to produce no damage.
        Assert.Empty(DamagePacketComposer.ComposeAttack(
            physical, new CombatantAttack(0, 0), 0).Components);
        Assert.Empty(DamagePacketComposer.ComposeEffects(
            [new SkillEffectSpec(CombatChannel.Strike, 1)], 0).Components);
    }

    [Fact]
    public void Damage_composition_and_settlement_fail_explicitly_on_fixed_point_overflow()
    {
        var hugePacket = new DamagePacket(
            [new DamagePacketComponent(CombatChannel.Strike, long.MaxValue)], healing: 0);
        Assert.Throws<OverflowException>(() => DamageSettlement.Resolve(hugePacket, Defense(0, 0)));
        var directOverflowPacket = new DamagePacket(
            [new DamagePacketComponent(null, long.MaxValue), new DamagePacketComponent(null, 1)], healing: 0);
        Assert.Throws<OverflowException>(() => DamageSettlement.ResolveDirectHp(directOverflowPacket));
        Assert.Throws<OverflowException>(() => DamagePacketComposer.ComposeEffects(
            [new SkillEffectSpec(null, int.MinValue)]));
        var overflowPanel = new AttackDamageProfile(
            [new WeaponPanelComponent(CombatChannel.Strike, int.MaxValue),
             new WeaponPanelComponent(CombatChannel.Slash, int.MaxValue)],
            CombatWeaponKind.Physical, 0);
        Assert.Throws<OverflowException>(() => DamagePacketComposer.ComposeAttack(
            overflowPanel, new CombatantAttack(0, 0)));
    }

    [Fact]
    public void Legacy_damage_detail_is_not_an_aggregate_and_structured_outcomes_keep_exact_fixed_point_values()
    {
        var packet = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, CombatChannelRules.Scale / 2),
            new DamagePacketComponent(CombatChannel.Wood, CombatChannelRules.Scale / 2),
        ],
        healing: 0);
        var result = DamageSettlement.Resolve(packet, Defense(0, 0));

        Assert.Equal(CombatChannelRules.Scale, result.HpLossFixed);
        Assert.Equal("Strike:0:1:1;Wood:0:1:1", result.Describe());
        Assert.All(result.Outcomes, outcome =>
        {
            Assert.Equal(CombatChannelRules.Scale / 2, outcome.OverflowFixed);
            Assert.Equal(0, outcome.ArmorSpentFixed);
        });

        var damage = new DamageDealt(
            new UnitId(1),
            new UnitId(2),
            amount: result.HpLossRounded,
            beforeHp: 10,
            afterHp: 9,
            detail: result.Describe(),
            outcomes: result.Outcomes.Select(outcome => new DamageOutcomeSnapshot(
                outcome.Channel,
                outcome.Layer,
                outcome.RawDamageFixed,
                outcome.ConsumeFixed,
                outcome.ArmorSpentFixed,
                outcome.OverflowFixed,
                outcome.BrokeArmor,
                outcome.BypassedArmor)));

        Assert.Equal(1, damage.Amount);
        Assert.Equal("Strike:0:1:1;Wood:0:1:1", damage.Detail);
        Assert.Equal(2, damage.Outcomes!.Count);
        Assert.Equal(CombatChannelRules.Scale / 2, damage.Outcomes[0].OverflowFixed);
        Assert.Equal(CombatChannelRules.Scale / 2, damage.Outcomes[1].OverflowFixed);
    }

    [Fact]
    public void Hp_loss_rounds_the_aggregate_fixed_point_overflow_once_not_each_channel()
    {
        var belowHalfPerChannel = DamageSettlement.Resolve(
            new DamagePacket(
            [
                new DamagePacketComponent(CombatChannel.Strike, 4_900),
                new DamagePacketComponent(CombatChannel.Wood, 4_900),
            ],
            healing: 0),
            Defense(0, 0));

        // Neither channel individually reaches half a point, but together they round to 1 HP.
        Assert.Equal(9_800L, belowHalfPerChannel.HpLossFixed);
        Assert.Equal(1, belowHalfPerChannel.HpLossRounded);
        Assert.Equal("Strike:0:0:1;Wood:0:0:1", belowHalfPerChannel.Describe());

        var aboveHalfPerChannel = DamageSettlement.Resolve(
            new DamagePacket(
            [
                new DamagePacketComponent(CombatChannel.Strike, 5_100),
                new DamagePacketComponent(CombatChannel.Wood, 5_100),
            ],
            healing: 0),
            Defense(0, 0));

        // Each legacy per-channel detail rounds to 1, but the actual aggregate is only 1.02 HP.
        Assert.Equal(10_200L, aboveHalfPerChannel.HpLossFixed);
        Assert.Equal(1, aboveHalfPerChannel.HpLossRounded);
        Assert.Equal("Strike:0:1:1;Wood:0:1:1", aboveHalfPerChannel.Describe());
    }

    [Fact]
    public void Damage_dealt_event_defensively_copies_structured_outcomes()
    {
        var source = new List<DamageOutcomeSnapshot>
        {
            new(
                CombatChannel.Strike,
                ArmorLayerKind.Physical,
                5L * CombatChannelRules.Scale,
                5L * CombatChannelRules.Scale,
                2L * CombatChannelRules.Scale,
                3L * CombatChannelRules.Scale,
                BrokeArmor: true,
                BypassedArmor: false),
        };
        var damage = new DamageDealt(
            new UnitId(1),
            new UnitId(2),
            amount: 3,
            beforeHp: 10,
            afterHp: 7,
            outcomes: source);

        source.Clear();

        Assert.Single(damage.Outcomes!);
        var view = Assert.IsAssignableFrom<IList<DamageOutcomeSnapshot>>(damage.Outcomes);
        Assert.Throws<NotSupportedException>(() => view.Clear());
        Assert.Same(damage.Outcomes, damage.Describe().Public.DamageOutcomes);
    }

    [Fact]
    public void Damage_packet_and_defense_snapshot_reject_invalid_numeric_inputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DamagePacket(
            [new DamagePacketComponent(CombatChannel.Strike, -1)], healing: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DamagePacket([], healing: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TargetDefenseState(-1, 0, BaselineResistance));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TargetDefenseState(0, 1_000_001, BaselineResistance));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TargetDefenseState(0, 0, [10000]));
        var invalidResistance = (int[])BaselineResistance.Clone();
        invalidResistance[(int)CombatChannel.Fire] = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() => new TargetDefenseState(0, 0, invalidResistance));
    }

    [Fact]
    public void Settlement_result_rejects_inconsistent_channel_totals_and_outcomes()
    {
        var outcome = new ChannelSettlementOutcome(
            CombatChannel.Strike,
            ArmorLayerKind.Physical,
            RawDamageFixed: 5L * CombatChannelRules.Scale,
            ConsumeFixed: 5L * CombatChannelRules.Scale,
            ArmorSpentFixed: 2L * CombatChannelRules.Scale,
            OverflowFixed: 3L * CombatChannelRules.Scale,
            BrokeArmor: true,
            BypassedArmor: false);

        Assert.Throws<ArgumentException>(() => new DamageSettlementResult(
            [outcome],
            physicalArmorSpentFixed: 0,
            magicArmorSpentFixed: 0,
            hpLossFixed: 3L * CombatChannelRules.Scale,
            healing: 0));
        Assert.Throws<ArgumentException>(() => new DamageSettlementResult(
            [outcome with { Layer = ArmorLayerKind.Magic }],
            physicalArmorSpentFixed: 2L * CombatChannelRules.Scale,
            magicArmorSpentFixed: 0,
            hpLossFixed: 3L * CombatChannelRules.Scale,
            healing: 0));
        Assert.Throws<ArgumentException>(() => new DamageSettlementResult(
            [outcome with { ArmorSpentFixed = 6L * CombatChannelRules.Scale }],
            physicalArmorSpentFixed: 6L * CombatChannelRules.Scale,
            magicArmorSpentFixed: 0,
            hpLossFixed: 3L * CombatChannelRules.Scale,
            healing: 0));

        var valid = new DamageSettlementResult(
            [outcome],
            physicalArmorSpentFixed: 2L * CombatChannelRules.Scale,
            magicArmorSpentFixed: 0,
            hpLossFixed: 3L * CombatChannelRules.Scale,
            healing: 0);
        Assert.Equal(2, valid.PhysicalArmorSpentRounded);
        Assert.Equal(3, valid.HpLossRounded);
    }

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

    private static DamageSettlementResult ResolveWeapon(
        WeaponProfile weapon,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)CombatChannelRules.Scale)
    {
        var packet = DamagePacketComposer.ComposeAttack(
            weapon.EffectiveAttackDamageProfile,
            attack,
            segmentMultiplierBasisPoints);
        return DamageSettlement.Resolve(packet, defense);
    }

    private static DamageSettlementResult ResolveEffects(
        IReadOnlyList<SkillEffectSpec> effects,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)CombatChannelRules.Scale)
        => DamageSettlement.Resolve(
            DamagePacketComposer.ComposeEffects(effects, segmentMultiplierBasisPoints),
            defense);

    [Fact]
    public void Kernel_match_rejects_combatant_defense_and_attack_values_that_damage_resolution_cannot_accept()
    {
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 3, 1, physicalArmor: 1_000_001)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 3, 1, magicArmor: 1_000_001)]));

        var excessiveResistance = Enumerable.Repeat((int)CombatChannelRules.Scale, CombatChannelRules.ChannelCount).ToArray();
        excessiveResistance[(int)CombatChannel.Fire] = 1_000_001;
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(
                1, KernelSide.Player0, 3, 1,
                channelResistanceBasisPoints: excessiveResistance)]));

        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 3, 1, physicalAttack: -1)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 3, 1, magicAttack: -1)]));
    }

    [Fact]
    public void Damage_packets_and_defense_snapshots_copy_and_protect_their_input_collections()
    {
        var sourceComponents = new List<DamagePacketComponent>
        {
            new(CombatChannel.Strike, 5L * CombatChannelRules.Scale),
        };
        var packet = new DamagePacket(sourceComponents, healing: 3);
        sourceComponents.Clear();

        Assert.Single(packet.Components);
        Assert.Equal(5L * CombatChannelRules.Scale, packet.Components[0].RawDamageFixed);
        var packetView = Assert.IsAssignableFrom<IList<DamagePacketComponent>>(packet.Components);
        Assert.Throws<NotSupportedException>(() => packetView.Add(new DamagePacketComponent(null, 1)));

        var sourceResistance = (int[])BaselineResistance.Clone();
        var defense = new TargetDefenseState(10, 20, sourceResistance);
        sourceResistance[(int)CombatChannel.Strike] = 20000;

        Assert.Equal((int)CombatChannelRules.Scale, defense.ResistanceBasisPoints[(int)CombatChannel.Strike]);
        var defenseView = Assert.IsAssignableFrom<IList<int>>(defense.ResistanceBasisPoints);
        Assert.Throws<NotSupportedException>(() => defenseView[(int)CombatChannel.Strike] = 20000);

        var result = DamageSettlement.Resolve(packet, defense);
        Assert.Single(result.Outcomes);
        var outcomeView = Assert.IsAssignableFrom<IList<ChannelSettlementOutcome>>(result.Outcomes);
        Assert.Throws<NotSupportedException>(() => outcomeView.Clear());
    }

    [Fact]
    public void Physical_weapon_uses_base_plus_coefficient_and_distributes_by_panel_ratio()
    {
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Strike, 10), new WeaponPanelComponent(CombatChannel.Slash, 10)],
            physicalCoefficient: 5000);
        var result = ResolveWeapon(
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
        var result = ResolveWeapon(
            weapon,
            new CombatantAttack(PhysicalAttack: 999, MagicAttack: 10),
            Defense(0, 0));

        Assert.Equal(15, result.HpLossRounded);
    }

    [Fact]
    public void Channel_consumption_divides_by_kc_and_armor_absorbs_before_true_hp()
    {
        var first = ResolveEffects(
            [new SkillEffectSpec(CombatChannel.Strike, 90)],
            Defense(100, 0, (CombatChannel.Strike, 14000)));

        // consume = 90 / 1.4 = 64.285... -> 64 armor spent; no overflow yet.
        Assert.Equal(64, first.PhysicalArmorSpentRounded);
        Assert.Equal(0, first.HpLossRounded);
        Assert.False(first.BrokeArmor);

        var second = ResolveEffects(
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
        var result = ResolveEffects(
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
            [new WeaponPanelComponent(CombatChannel.Slash, 2), new WeaponPanelComponent(CombatChannel.Fire, 1)]);
        var result = ResolveWeapon(weapon, new CombatantAttack(0, 0), Defense(10, 10));

        Assert.Equal(2, result.PhysicalArmorSpentRounded);
        Assert.Equal(1, result.MagicArmorSpentRounded);
        Assert.Equal(0, result.HpLossRounded);
        Assert.False(result.BrokeArmor);
        Assert.Equal(2, result.Outcomes.Count);
    }

    [Fact]
    public void Different_channels_share_their_layer_pool_in_packet_order_without_changing_pool_totals()
    {
        var physicalPacket = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, 11250),
            new DamagePacketComponent(CombatChannel.Slash, 11250),
        ],
        healing: 0);
        var physicalDefense = Defense(
            physical: 1,
            magic: 0,
            (CombatChannel.Strike, 15000),
            (CombatChannel.Slash, 15000));

        var physicalForward = DamageSettlement.Resolve(physicalPacket, physicalDefense);
        var physicalReverse = DamageSettlement.Resolve(
            new DamagePacket(physicalPacket.Components.Reverse(), healing: 0),
            physicalDefense);

        // Each channel consumes 7500 fixed units. The first spends 7500 armor;
        // the second spends the remaining 2500 and overflows by 5000.
        Assert.Equal(10000L, physicalForward.PhysicalArmorSpentFixed);
        Assert.Equal(5000L, physicalForward.HpLossFixed);
        Assert.Equal([7500L, 2500L], physicalForward.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray());
        Assert.Equal([0L, 5000L], physicalForward.Outcomes.Select(outcome => outcome.OverflowFixed).ToArray());
        Assert.Equal(physicalForward.PhysicalArmorSpentFixed, physicalReverse.PhysicalArmorSpentFixed);
        Assert.Equal(physicalForward.HpLossFixed, physicalReverse.HpLossFixed);
        Assert.Equal(
            physicalForward.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray(),
            physicalReverse.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray());

        var magicPacket = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Fire, 11250),
            new DamagePacketComponent(CombatChannel.Water, 11250),
        ],
        healing: 0);
        var magicDefense = Defense(
            physical: 0,
            magic: 1,
            (CombatChannel.Fire, 15000),
            (CombatChannel.Water, 15000));

        var magicForward = DamageSettlement.Resolve(magicPacket, magicDefense);
        var magicReverse = DamageSettlement.Resolve(
            new DamagePacket(magicPacket.Components.Reverse(), healing: 0),
            magicDefense);

        Assert.Equal(10000L, magicForward.MagicArmorSpentFixed);
        Assert.Equal(5000L, magicForward.HpLossFixed);
        Assert.Equal([7500L, 2500L], magicForward.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray());
        Assert.Equal([0L, 5000L], magicForward.Outcomes.Select(outcome => outcome.OverflowFixed).ToArray());
        Assert.Equal(magicForward.MagicArmorSpentFixed, magicReverse.MagicArmorSpentFixed);
        Assert.Equal(magicForward.HpLossFixed, magicReverse.HpLossFixed);
        Assert.Equal(
            magicForward.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray(),
            magicReverse.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray());
    }

    [Fact]
    public void Armor_pool_exact_exhaustion_and_later_overflow_are_independent_per_layer()
    {
        var packet = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, 10_000),
            new DamagePacketComponent(CombatChannel.Slash, 7_000),
            new DamagePacketComponent(CombatChannel.Fire, 10_000),
            new DamagePacketComponent(CombatChannel.Water, 3_000),
        ],
        healing: 0);

        var result = DamageSettlement.Resolve(packet, Defense(1, 1));

        // Exact exhaustion spends the final armor unit but is not marked broken:
        // the current contract marks a channel as broke only when it overflows.
        // Later components see an empty shared pool and overflow in full.
        Assert.Equal(10_000L, result.PhysicalArmorSpentFixed);
        Assert.Equal(10_000L, result.MagicArmorSpentFixed);
        Assert.Equal(10_000L, result.HpLossFixed);
        Assert.Equal(
            [10_000L, 7_000L, 10_000L, 3_000L],
            result.Outcomes.Select(outcome => outcome.ConsumeFixed).ToArray());
        Assert.Equal(
            [10_000L, 0L, 10_000L, 0L],
            result.Outcomes.Select(outcome => outcome.ArmorSpentFixed).ToArray());
        Assert.Equal(
            [0L, 7_000L, 0L, 3_000L],
            result.Outcomes.Select(outcome => outcome.OverflowFixed).ToArray());
        Assert.Equal(
            [false, true, false, true],
            result.Outcomes.Select(outcome => outcome.BrokeArmor).ToArray());
        Assert.Equal(result.Outcomes.Sum(outcome => outcome.OverflowFixed), result.HpLossFixed);
    }

    [Fact]
    public void Healing_and_channel_less_damage_bypass_armor_and_kc()
    {
        var heal = ResolveEffects(
            [new SkillEffectSpec(null, -5)],
            Defense(100, 100, (CombatChannel.Fire, 20000)));
        Assert.Equal(5, heal.Healing);
        Assert.Equal(0, heal.HpLossRounded);
        Assert.Equal(0, heal.PhysicalArmorSpentRounded);
        Assert.Equal(0, heal.MagicArmorSpentRounded);

        var trueDamage = ResolveEffects(
            [new SkillEffectSpec(null, 4)],
            Defense(100, 100, (CombatChannel.Strike, 20000)));
        Assert.Equal(4, trueDamage.HpLossRounded);
        Assert.Equal(0, trueDamage.PhysicalArmorSpentRounded);
        Assert.True(trueDamage.BrokeArmor);
        Assert.True(trueDamage.Outcomes[0].BypassedArmor);
    }

    [Fact]
    public void Multiple_healing_effects_are_aggregated_before_integer_rounding()
    {
        var packet = DamagePacketComposer.ComposeEffects(
        [
            new SkillEffectSpec(null, -1),
            new SkillEffectSpec(null, -1),
        ],
        segmentMultiplierBasisPoints: 5000);

        // Each effect contributes 0.5 healing; one packet-level submission rounds 1.0 to 1.
        Assert.Equal(1, packet.Healing);
        Assert.Empty(packet.Components);
    }

    [Fact]
    public void Multi_channel_attack_composition_conserves_the_segment_total_at_fixed_point_precision()
    {
        var profile = new AttackDamageProfile(
        [
            new WeaponPanelComponent(CombatChannel.Strike, 1),
            new WeaponPanelComponent(CombatChannel.Slash, 1),
            new WeaponPanelComponent(CombatChannel.Fire, 1),
        ],
        CombatWeaponKind.Physical,
        attributeCoefficientBasisPoints: 2);

        var packet = DamagePacketComposer.ComposeAttack(
            profile,
            new CombatantAttack(PhysicalAttack: 1, MagicAttack: 0),
            segmentMultiplierBasisPoints: 5000);

        // (3 * 10000 + 2) * 50% = 15001 fixed units.
        // Equal weights split that as 5001, 5000, 5000 in stable panel order.
        Assert.Equal(15001L, packet.Components.Sum(component => component.RawDamageFixed));
        Assert.Equal(
            [5001L, 5000L, 5000L],
            packet.Components.Select(component => component.RawDamageFixed).ToArray());
    }

    [Fact]
    public void Repeated_components_of_one_channel_share_one_resistance_rounding()
    {
        var packet = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, 1),
            new DamagePacketComponent(CombatChannel.Strike, 1),
        ],
        healing: 0);

        var result = DamageSettlement.Resolve(
            packet,
            Defense(0, 0, (CombatChannel.Strike, 15000)));

        // Each component would independently round 1 / 1.5 fixed units up to 1.
        // The channel total is 2 / 1.5 = 1.333... and must round only once to 1.
        Assert.Equal(1L, result.HpLossFixed);
        Assert.Equal([1L, 0L], result.Outcomes.Select(outcome => outcome.ConsumeFixed).ToArray());
        Assert.Equal(1L, result.Outcomes.Sum(outcome => outcome.ConsumeFixed));
    }

    [Fact]
    public void Segment_multiplier_is_applied_during_packet_composition()
    {
        var weapon = Weapon([new WeaponPanelComponent(CombatChannel.Slash, 10)]);
        var fullPacket = DamagePacketComposer.ComposeAttack(
            weapon.EffectiveAttackDamageProfile, new CombatantAttack(0, 0));
        var halfPacket = DamagePacketComposer.ComposeAttack(
            weapon.EffectiveAttackDamageProfile, new CombatantAttack(0, 0), segmentMultiplierBasisPoints: 5000);

        Assert.Equal(10, DamageSettlement.Resolve(fullPacket, Defense(0, 0)).HpLossRounded);
        Assert.Equal(5, DamageSettlement.Resolve(halfPacket, Defense(0, 0)).HpLossRounded);
        Assert.Equal(10L * CombatChannelRules.Scale, fullPacket.Components[0].RawDamageFixed);
        Assert.Equal(5L * CombatChannelRules.Scale, halfPacket.Components[0].RawDamageFixed);
    }

    [Fact]
    public void Combo_multipliers_are_applied_to_each_composed_segment_packet()
    {
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Strike, 10)],
            multipliers: [3500, 3500, 5000]);
        var total = Enumerable.Range(0, 3)
            .Select(index => ResolveWeapon(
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
        var packet = DamagePacketComposer.ComposeAttack(
            weapon.EffectiveAttackDamageProfile,
            new CombatantAttack(PhysicalAttack: 500, MagicAttack: 10));
        var result = DamageSettlement.Resolve(packet, Defense(0, 0));

        Assert.Equal(5, result.HpLossRounded);
        Assert.Equal(
            [CombatChannel.Fire, CombatChannel.Water, CombatChannel.Wood],
            result.Outcomes.Select(outcome => outcome.Channel!.Value).ToArray());
    }

    [Fact]
    public void Settlement_result_must_preserve_packet_components_order_raw_amounts_and_healing()
    {
        var packet = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, 2L * CombatChannelRules.Scale),
            new DamagePacketComponent(CombatChannel.Fire, 0),
            new DamagePacketComponent(null, 3L * CombatChannelRules.Scale),
        ],
        healing: 4);

        var valid = new DamageSettlementResult(
        [
            new ChannelSettlementOutcome(
                CombatChannel.Strike, ArmorLayerKind.Physical,
                2L * CombatChannelRules.Scale, 2L * CombatChannelRules.Scale,
                0, 2L * CombatChannelRules.Scale, true, false),
            new ChannelSettlementOutcome(
                null, null,
                3L * CombatChannelRules.Scale, 3L * CombatChannelRules.Scale,
                0, 3L * CombatChannelRules.Scale, true, true),
        ],
        physicalArmorSpentFixed: 0,
        magicArmorSpentFixed: 0,
        hpLossFixed: 5L * CombatChannelRules.Scale,
        healing: 4);

        valid.ValidateAgainst(packet, Defense(0, 0));
        Assert.Throws<InvalidOperationException>(() => new DamageSettlementResult(
        [
            valid.Outcomes[1],
            valid.Outcomes[0],
        ],
        0, 0, 5L * CombatChannelRules.Scale, 4).ValidateAgainst(packet, Defense(0, 0)));
        Assert.Throws<InvalidOperationException>(() => new DamageSettlementResult(
        [
            valid.Outcomes[0] with { RawDamageFixed = 1L * CombatChannelRules.Scale,
                ConsumeFixed = 1L * CombatChannelRules.Scale,
                OverflowFixed = 1L * CombatChannelRules.Scale },
            valid.Outcomes[1],
        ],
        0, 0, 4L * CombatChannelRules.Scale, 4).ValidateAgainst(packet, Defense(0, 0)));
        Assert.Throws<InvalidOperationException>(() => new DamageSettlementResult(
            [valid.Outcomes[0]],
            0, 0, 2L * CombatChannelRules.Scale, 4).ValidateAgainst(packet, Defense(0, 0)));
        Assert.Throws<InvalidOperationException>(() => new DamageSettlementResult(
            valid.Outcomes,
            0, 0, 5L * CombatChannelRules.Scale, 3).ValidateAgainst(packet, Defense(0, 0)));
    }

    [Fact]
    public void Settlement_policy_cannot_spend_more_than_the_supplied_defense_snapshot()
    {
        var physicalPacket = new DamagePacket(
            [new DamagePacketComponent(CombatChannel.Strike, 2L * CombatChannelRules.Scale)], 0);
        var physicalSpend = new DamageSettlementResult(
            [new ChannelSettlementOutcome(
                CombatChannel.Strike, ArmorLayerKind.Physical,
                2L * CombatChannelRules.Scale, 2L * CombatChannelRules.Scale,
                2L * CombatChannelRules.Scale, 0, false, false)],
            2L * CombatChannelRules.Scale, 0, 0, 0);

        physicalSpend.ValidateAgainst(physicalPacket, Defense(2, 0));
        Assert.Throws<InvalidOperationException>(() =>
            physicalSpend.ValidateAgainst(physicalPacket, Defense(1, 0)));

        var magicPacket = new DamagePacket(
            [new DamagePacketComponent(CombatChannel.Fire, 2L * CombatChannelRules.Scale)], 0);
        var magicSpend = new DamageSettlementResult(
            [new ChannelSettlementOutcome(
                CombatChannel.Fire, ArmorLayerKind.Magic,
                2L * CombatChannelRules.Scale, 2L * CombatChannelRules.Scale,
                2L * CombatChannelRules.Scale, 0, false, false)],
            0, 2L * CombatChannelRules.Scale, 0, 0);

        magicSpend.ValidateAgainst(magicPacket, Defense(0, 2));
        Assert.Throws<InvalidOperationException>(() =>
            magicSpend.ValidateAgainst(magicPacket, Defense(0, 1)));

        // Direct-HP remains a legal injected strategy: it spends no armor and does not
        // depend on resistance values in the defense snapshot.
        var directResult = DamageSettlement.ResolveDirectHp(physicalPacket);
        directResult.ValidateAgainst(physicalPacket, Defense(0, 0, (CombatChannel.Strike, 5000)));
    }

    [Fact]
    public void Weapon_and_attribute_scaled_skill_profiles_compose_identical_packets_and_settlement()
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
            var weaponPacket = DamagePacketComposer.ComposeAttack(
                testCase.Weapon.EffectiveAttackDamageProfile,
                testCase.Attack,
                testCase.SegmentMultiplier);
            var skillAttackProfile = new AttackDamageProfile(
                testCase.Weapon.EffectiveAttackDamageProfile.Panel,
                testCase.Weapon.EffectiveAttackDamageProfile.AttackKind,
                testCase.Weapon.EffectiveAttackDamageProfile.AttributeCoefficientBasisPoints);
            var skillPacket = DamagePacketComposer.ComposeAttack(
                skillAttackProfile,
                testCase.Attack,
                testCase.SegmentMultiplier);

            Assert.Equal(weaponPacket.Healing, skillPacket.Healing);
            Assert.Equal(weaponPacket.Components.ToArray(), skillPacket.Components.ToArray());
            var weaponResult = DamageSettlement.Resolve(weaponPacket, testCase.Defense);
            var skillResult = DamageSettlement.Resolve(skillPacket, testCase.Defense);
            Assert.Equal(weaponResult.PhysicalArmorSpentFixed, skillResult.PhysicalArmorSpentFixed);
            Assert.Equal(weaponResult.MagicArmorSpentFixed, skillResult.MagicArmorSpentFixed);
            Assert.Equal(weaponResult.HpLossFixed, skillResult.HpLossFixed);
            Assert.Equal(weaponResult.Healing, skillResult.Healing);
            Assert.Equal(weaponResult.Outcomes.ToArray(), skillResult.Outcomes.ToArray());
        }
    }

    [Fact]
    public void A_composed_packet_can_be_reused_against_fresh_defense_snapshots()
    {
        var weapon = Weapon(
            [new WeaponPanelComponent(CombatChannel.Strike, 10)],
            physicalCoefficient: 5000);
        var packet = DamagePacketComposer.ComposeAttack(
            weapon.EffectiveAttackDamageProfile,
            new CombatantAttack(PhysicalAttack: 10, MagicAttack: 0));

        var armored = DamageSettlement.Resolve(packet, Defense(12, 0));
        var unarmored = DamageSettlement.Resolve(packet, Defense(0, 0));

        Assert.Equal(15L * CombatChannelRules.Scale, packet.Components[0].RawDamageFixed);
        Assert.Equal(3, armored.HpLossRounded);
        Assert.Equal(12, armored.PhysicalArmorSpentRounded);
        Assert.Equal(15, unarmored.HpLossRounded);
    }
}

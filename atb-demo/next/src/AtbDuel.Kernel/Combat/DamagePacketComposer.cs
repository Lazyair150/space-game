namespace AtbDuel.Kernel;

/// </summary>
internal static class DamagePacketComposer
{
    private const long Scale = CombatChannelRules.Scale;

    public static DamagePacket ComposeAttack(
        AttackDamageProfile profile,
        CombatantAttack attack,
        int segmentMultiplierBasisPoints = (int)Scale)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (segmentMultiplierBasisPoints < 0)
            throw new ArgumentOutOfRangeException(
                nameof(segmentMultiplierBasisPoints), "Segment multiplier cannot be negative.");

        var stat = profile.AttackKind == CombatWeaponKind.Magic
            ? attack.MagicAttack
            : attack.PhysicalAttack;
        if (stat < 0)
            throw new ArgumentOutOfRangeException(
                nameof(attack), "The attack attribute used by this profile cannot be negative.");

        var panel = profile.Panel;
        var baseDamage = 0;
        foreach (var component in panel)
        {
            baseDamage = checked(baseDamage + component.Amount);
        }

        if (baseDamage <= 0 || segmentMultiplierBasisPoints <= 0)
        {
            return DamagePacket.Empty;
        }

        // 统一属性系数规则（武器与技能共用本入口）：D = B + A * C / 10000，
        // 其中 B 为面板总值，A 为 AttackKind 选定的单一属性，C 为属性系数（基点）。
        // 系数是攻击力贡献，不是整个面板的缩放；面板为 0 时属性不产生伤害。
        // 当前仅支持 Physical/Magic 二选一，混合属性不在本版本语义内。
        var totalFixed = checked(
            checked((long)baseDamage * Scale)
            + checked((long)profile.AttributeCoefficientBasisPoints * stat));

        // Apply the segment multiplier to the whole attack total first. Then distribute
        // that fixed-point total by panel weight without creating or losing fractional units.
        var segmentTotalFixed = FixedRound.Div(
            checked(totalFixed * segmentMultiplierBasisPoints), Scale);
        var positivePanel = panel.Where(component => component.Amount > 0).ToArray();
        var allocated = new long[positivePanel.Length];
        var remainders = new long[positivePanel.Length];
        long allocatedTotal = 0;
        for (var index = 0; index < positivePanel.Length; index++)
        {
            var weightedTotal = checked(segmentTotalFixed * positivePanel[index].Amount);
            allocated[index] = weightedTotal / baseDamage;
            remainders[index] = weightedTotal % baseDamage;
            allocatedTotal = checked(allocatedTotal + allocated[index]);
        }

        var remainingUnits = segmentTotalFixed - allocatedTotal;
        foreach (var index in Enumerable.Range(0, positivePanel.Length)
            .OrderByDescending(index => remainders[index])
            .ThenBy(index => index)
            .Take(checked((int)remainingUnits)))
        {
            allocated[index] = checked(allocated[index] + 1);
        }

        var components = new List<DamagePacketComponent>(positivePanel.Length);
        for (var index = 0; index < positivePanel.Length; index++)
        {
            components.Add(new DamagePacketComponent(positivePanel[index].Channel, allocated[index]));
        }

        return new DamagePacket(components, 0);
    }

    public static DamagePacket ComposeEffects(
        IReadOnlyList<SkillEffectSpec>? effects,
        int segmentMultiplierBasisPoints = (int)Scale)
    {
        if (segmentMultiplierBasisPoints < 0)
            throw new ArgumentOutOfRangeException(
                nameof(segmentMultiplierBasisPoints), "Segment multiplier cannot be negative.");
        if (effects is null || effects.Count == 0 || segmentMultiplierBasisPoints == 0)
        {
            return DamagePacket.Empty;
        }
        if (effects.Any(effect => effect is null))
            throw new ArgumentException("Skill effects cannot contain null entries.", nameof(effects));

        var components = new List<DamagePacketComponent>(effects.Count);
        long healingFixed = 0;
        foreach (var effect in effects)
        {
            var scaledFixed = FixedRound.Div(
                checked(checked(Math.Abs((long)effect.Amount) * Scale) * segmentMultiplierBasisPoints),
                Scale);
            if (effect.Amount < 0)
            {
                healingFixed = checked(healingFixed + scaledFixed);
            }
            else if (effect.Amount > 0)
            {
                components.Add(new DamagePacketComponent(effect.Channel, scaledFixed));
            }
        }

        // A packet submits healing once, so aggregate all fixed-point healing before rounding.
        var healing = FixedRound.ToInt(healingFixed);
        return new DamagePacket(components, healing);
    }
}


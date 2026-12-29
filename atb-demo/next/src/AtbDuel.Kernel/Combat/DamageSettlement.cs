namespace AtbDuel.Kernel;

/// <summary>
/// Kernel-side damage channel vocabulary. Mirrors the content-side channels; the Authority
/// composition layer maps content channels onto these values. Strike/Slash consume physical
/// armor; the jar-shape elemental channels (wood/fire/earth/metal/water) consume magic armor.
/// </summary>
internal enum CombatChannel
{
    Strike = 0,
    Slash = 1,
    Wood = 2,
    Fire = 3,
    Earth = 4,
    Metal = 5,
    Water = 6,
}

internal enum ArmorLayerKind
{
    Physical = 0,
    Magic = 1,
}

internal enum CombatWeaponKind
{
    Physical = 0,
    Magic = 1,
}

internal static class CombatChannelRules
{
    public const long Scale = 10000;
    public const int ChannelCount = 7;

    public static ArmorLayerKind LayerOf(CombatChannel channel)
        => channel is CombatChannel.Strike or CombatChannel.Slash
            ? ArmorLayerKind.Physical
            : ArmorLayerKind.Magic;

    public static int IndexOf(CombatChannel channel) => (int)channel;
}

internal sealed record WeaponPanelComponent(CombatChannel Channel, int Amount);

/// <summary>
/// Reusable attack recipe. It contains attacker-side panel/scaling rules, but no target data.
/// The action layer turns it into a concrete packet at the moment each segment is composed.
/// </summary>
internal sealed record AttackDamageProfile
{
    public AttackDamageProfile(
        IReadOnlyList<WeaponPanelComponent> panel,
        CombatWeaponKind attackKind,
        int attributeCoefficientBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (!Enum.IsDefined(typeof(CombatWeaponKind), attackKind))
            throw new ArgumentOutOfRangeException(nameof(attackKind), "Attack kind must be a defined weapon kind.");
        if (attributeCoefficientBasisPoints < 0)
            throw new ArgumentOutOfRangeException(
                nameof(attributeCoefficientBasisPoints), "Attribute coefficient cannot be negative.");

        var copied = panel.ToArray();
        if (copied.Any(component => component is null
            || component.Amount < 0
            || !Enum.IsDefined(typeof(CombatChannel), component.Channel)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(panel), "Attack panel components must use a valid channel and non-negative amount.");
        }

        Panel = Array.AsReadOnly(copied);
        AttackKind = attackKind;
        AttributeCoefficientBasisPoints = attributeCoefficientBasisPoints;
    }

    public IReadOnlyList<WeaponPanelComponent> Panel { get; }
    public CombatWeaponKind AttackKind { get; }
    public int AttributeCoefficientBasisPoints { get; }
}

/// <summary>Signed skill effect authored by content: positive is damage, negative is healing.</summary>
internal sealed record SkillEffectSpec(CombatChannel? Channel, int Amount);

/// <summary>Attacker attributes read when composing a concrete damage packet.</summary>
internal readonly record struct CombatantAttack(int PhysicalAttack, int MagicAttack);

/// <summary>
/// Immutable target-side defense snapshot. The action execution layer captures this immediately
/// before each target settlement; the calculator never receives or reads a UnitState.
/// </summary>
internal sealed record TargetDefenseState
{
    public TargetDefenseState(int physicalArmor, int magicArmor, IEnumerable<int> resistanceBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(resistanceBasisPoints);
        if (physicalArmor is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(physicalArmor), "Physical armor must be within 0..1,000,000.");
        if (magicArmor is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(magicArmor), "Magic armor must be within 0..1,000,000.");

        var resistances = resistanceBasisPoints.ToArray();
        if (resistances.Length != CombatChannelRules.ChannelCount
            || resistances.Any(value => value is < 1 or > 1_000_000))
        {
            throw new ArgumentOutOfRangeException(
                nameof(resistanceBasisPoints),
                $"Exactly {CombatChannelRules.ChannelCount} resistance values in 1..1,000,000 are required.");
        }

        PhysicalArmor = physicalArmor;
        MagicArmor = magicArmor;
        ResistanceBasisPoints = Array.AsReadOnly(resistances);
    }

    public int PhysicalArmor { get; }
    public int MagicArmor { get; }
    public IReadOnlyList<int> ResistanceBasisPoints { get; }
}

/// <summary>
/// One already-composed damage channel. RawDamageFixed is the amount before target resistance
/// and armor absorption, with CombatChannelRules.Scale fixed-point precision.
/// A null channel represents direct true HP damage.
/// </summary>
internal sealed record DamagePacketComponent(CombatChannel? Channel, long RawDamageFixed);

/// <summary>
/// Concrete result of attacker-side composition. It contains no weapon, skill, actor, target,
/// RNG, or mutable combat-state references. Healing is kept separate from damage channels.
/// </summary>
internal sealed record DamagePacket
{
    public DamagePacket(IEnumerable<DamagePacketComponent> components, int healing)
    {
        ArgumentNullException.ThrowIfNull(components);
        if (healing < 0)
            throw new ArgumentOutOfRangeException(nameof(healing), "Healing cannot be negative.");

        var copied = components.ToArray();
        if (copied.Any(component => component is null
            || component.RawDamageFixed < 0
            || (component.Channel is CombatChannel channel
                && !Enum.IsDefined(typeof(CombatChannel), channel))))
        {
            throw new ArgumentOutOfRangeException(nameof(components), "Damage packet components must use a valid channel and non-negative fixed-point damage.");
        }

        Components = Array.AsReadOnly(copied);
        Healing = healing;
    }

    public IReadOnlyList<DamagePacketComponent> Components { get; }
    public int Healing { get; }

    public static DamagePacket Empty { get; } = new([], 0);
}

/// <summary>
/// Converts attacker-side definitions into concrete, target-independent packets. Segment
/// multipliers are applied here so the settlement policy only sees final raw channel amounts.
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

internal sealed record ChannelSettlementOutcome(
    CombatChannel? Channel,
    ArmorLayerKind? Layer,
    long RawDamageFixed,
    long ConsumeFixed,
    long ArmorSpentFixed,
    long OverflowFixed,
    bool BrokeArmor,
    bool BypassedArmor);

/// <summary>
/// Pure damage settlement result. All totals are fixed-point with scale 10000; callers round
/// once when applying to integer state. No state, RNG, or events live in this module.
/// </summary>
internal sealed record DamageSettlementResult
{
    public DamageSettlementResult(
        IEnumerable<ChannelSettlementOutcome> outcomes,
        long physicalArmorSpentFixed,
        long magicArmorSpentFixed,
        long hpLossFixed,
        int healing)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var copied = outcomes.ToArray();
        Validate(copied, physicalArmorSpentFixed, magicArmorSpentFixed, hpLossFixed, healing);
        Outcomes = Array.AsReadOnly(copied);
        PhysicalArmorSpentFixed = physicalArmorSpentFixed;
        MagicArmorSpentFixed = magicArmorSpentFixed;
        HpLossFixed = hpLossFixed;
        Healing = healing;
    }

    private static void Validate(
        IReadOnlyList<ChannelSettlementOutcome> outcomes,
        long physicalArmorSpentFixed,
        long magicArmorSpentFixed,
        long hpLossFixed,
        int healing)
    {
        if (physicalArmorSpentFixed < 0 || magicArmorSpentFixed < 0 || hpLossFixed < 0 || healing < 0)
            throw new ArgumentOutOfRangeException(nameof(outcomes), "Settlement totals cannot be negative.");

        long physicalTotal = 0;
        long magicTotal = 0;
        long hpTotal = 0;
        foreach (var outcome in outcomes)
        {
            if (outcome is null
                || outcome.RawDamageFixed < 0
                || outcome.ConsumeFixed < 0
                || outcome.ArmorSpentFixed < 0
                || outcome.OverflowFixed < 0)
                throw new ArgumentOutOfRangeException(nameof(outcomes), "Channel settlement values cannot be negative.");

            if (outcome.Channel is null)
            {
                if (outcome.Layer is not null
                    || !outcome.BypassedArmor
                    || !outcome.BrokeArmor
                    || outcome.ConsumeFixed != outcome.RawDamageFixed
                    || outcome.ArmorSpentFixed != 0
                    || outcome.OverflowFixed != outcome.RawDamageFixed)
                    throw new ArgumentException("Direct damage outcomes must bypass armor and send all raw damage to HP.", nameof(outcomes));
            }
            else
            {
                if (!Enum.IsDefined(typeof(CombatChannel), outcome.Channel.Value)
                    || outcome.Layer != CombatChannelRules.LayerOf(outcome.Channel.Value))
                    throw new ArgumentException("Damage outcome channel and armor layer do not match.", nameof(outcomes));

                if (outcome.BypassedArmor)
                {
                    if (!outcome.BrokeArmor
                        || outcome.ConsumeFixed != outcome.RawDamageFixed
                        || outcome.ArmorSpentFixed != 0
                        || outcome.OverflowFixed != outcome.RawDamageFixed)
                        throw new ArgumentException("Bypassed outcomes must send all raw damage to HP without spending armor.", nameof(outcomes));
                }
                else
                {
                    if (checked(outcome.ArmorSpentFixed + outcome.OverflowFixed) != outcome.ConsumeFixed
                        || outcome.BrokeArmor != (outcome.OverflowFixed > 0))
                        throw new ArgumentException("Armor spend, overflow, and break marker are inconsistent.", nameof(outcomes));
                }

                if (!outcome.BypassedArmor)
                {
                    if (outcome.Layer == ArmorLayerKind.Physical)
                        physicalTotal = checked(physicalTotal + outcome.ArmorSpentFixed);
                    else
                        magicTotal = checked(magicTotal + outcome.ArmorSpentFixed);
                }
            }

            hpTotal = checked(hpTotal + outcome.OverflowFixed);
        }

        if (physicalTotal != physicalArmorSpentFixed
            || magicTotal != magicArmorSpentFixed
            || hpTotal != hpLossFixed)
            throw new ArgumentException("Settlement totals must equal the sum of their channel outcomes.", nameof(outcomes));
    }

    /// <summary>
    /// Verifies that a policy result describes exactly the positive-damage components in the
    /// submitted packet, in their original order, and preserves the packet's healing payload.
    /// Strategy-specific armor math remains policy-owned; packet identity and payload do not.
    /// </summary>
    public void ValidateAgainst(DamagePacket packet, TargetDefenseState defense)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(defense);
        var expected = packet.Components.Where(component => component.RawDamageFixed > 0).ToArray();
        if (Healing != packet.Healing || Outcomes.Count != expected.Length)
            throw new InvalidOperationException("Damage settlement policy changed the packet component count or healing amount.");

        for (var index = 0; index < expected.Length; index++)
        {
            if (Outcomes[index].Channel != expected[index].Channel
                || Outcomes[index].RawDamageFixed != expected[index].RawDamageFixed)
            {
                throw new InvalidOperationException(
                    $"Damage settlement policy changed packet component {index} or its order.");
            }
        }

        // A policy may choose its own resistance/absorption formula, or bypass defense
        // entirely, but it cannot spend more armor than the immutable snapshot supplied
        // for this settlement. Compare fixed-point values before integer rounding.
        var physicalLimit = checked((long)defense.PhysicalArmor * CombatChannelRules.Scale);
        var magicLimit = checked((long)defense.MagicArmor * CombatChannelRules.Scale);
        if (PhysicalArmorSpentFixed > physicalLimit || MagicArmorSpentFixed > magicLimit)
        {
            throw new InvalidOperationException(
                "Damage settlement policy spent more armor than the supplied defense snapshot contains.");
        }
    }

    public IReadOnlyList<ChannelSettlementOutcome> Outcomes { get; }
    public long PhysicalArmorSpentFixed { get; }
    public long MagicArmorSpentFixed { get; }
    public long HpLossFixed { get; }
    public int Healing { get; }

    public bool BrokeArmor => Outcomes.Any(outcome => outcome.BrokeArmor);

    public int PhysicalArmorSpentRounded => FixedRound.ToInt(PhysicalArmorSpentFixed);
    public int MagicArmorSpentRounded => FixedRound.ToInt(MagicArmorSpentFixed);
    public int HpLossRounded => FixedRound.ToInt(HpLossFixed);

    public string Describe()
    {
        if (Outcomes.Count == 0)
        {
            return "none";
        }

        return string.Join(";", Outcomes.Select(outcome =>
        {
            var channel = outcome.Channel?.ToString() ?? "direct";
            var spent = FixedRound.ToInt(outcome.ArmorSpentFixed);
            var overflow = FixedRound.ToInt(outcome.OverflowFixed);
            return $"{channel}:{spent}:{overflow}:{(outcome.BrokeArmor ? 1 : 0)}";
        }));
    }
}

internal static class FixedRound
{
    public static long Div(long numerator, long denominator)
    {
        if (denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denominator), "Denominator must be positive.");
        }

        // Divide before rounding so intermediate addition/negation cannot overflow.
        var quotient = numerator / denominator;
        var remainder = numerator % denominator;
        if (remainder == 0)
        {
            return quotient;
        }

        var threshold = denominator / 2 + denominator % 2;
        if (Math.Abs(remainder) < threshold)
        {
            return quotient;
        }

        return remainder > 0 ? checked(quotient + 1) : checked(quotient - 1);
    }

    public static int ToInt(long fixedValue) => checked((int)Div(fixedValue, CombatChannelRules.Scale));
}

/// <summary>
/// Pure target-side settlement: consume each packet channel in order against the supplied
/// defense snapshot, spend the matching armor pool, and send overflow to HP. This class does
/// not compose attacks, inspect units, mutate state, select targets, or emit events.
/// </summary>
internal static class DamageSettlement
{
    private const long Scale = CombatChannelRules.Scale;

    public static DamageSettlementResult Resolve(DamagePacket packet, TargetDefenseState defense)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(defense);

        var outcomes = new List<ChannelSettlementOutcome>(packet.Components.Count);
        var channelConsumeFixed = BuildChannelConsumptionAllocations(packet, defense);
        var physicalRemaining = (long)Math.Max(0, defense.PhysicalArmor) * Scale;
        var magicRemaining = (long)Math.Max(0, defense.MagicArmor) * Scale;
        long physicalSpent = 0;
        long magicSpent = 0;
        long hpLoss = 0;

        // 多通道结算规则：相同通道先合并计算一次抗性舍入，再按最大余数法把舍入结果
        // 分配回原始组件；护甲仍按内容作者声明的面板组件顺序依次消耗，事件与回放
        // 保留原始面板顺序。同层通道共享护甲池，逐通道归属依赖顺序，但总溢出不变。
        for (var componentIndex = 0; componentIndex < packet.Components.Count; componentIndex++)
        {
            var component = packet.Components[componentIndex];
            var rawFixed = component.RawDamageFixed;
            if (rawFixed <= 0)
            {
                continue;
            }

            if (component.Channel is null)
            {
                // Direct true damage: no armor, no k_c, always counts as broke.
                hpLoss = checked(hpLoss + rawFixed);
                outcomes.Add(new ChannelSettlementOutcome(
                    null, null, rawFixed, rawFixed, 0, rawFixed, true, true));
                continue;
            }

            var channel = component.Channel.Value;
            var layer = CombatChannelRules.LayerOf(channel);
            var consumeFixed = channelConsumeFixed[componentIndex];
            long spent;
            if (layer == ArmorLayerKind.Physical)
            {
                spent = Math.Min(consumeFixed, physicalRemaining);
                physicalRemaining -= spent;
                physicalSpent = checked(physicalSpent + spent);
            }
            else
            {
                spent = Math.Min(consumeFixed, magicRemaining);
                magicRemaining -= spent;
                magicSpent = checked(magicSpent + spent);
            }

            var overflow = checked(consumeFixed - spent);
            hpLoss = checked(hpLoss + overflow);
            outcomes.Add(new ChannelSettlementOutcome(
                channel, layer, rawFixed, consumeFixed, spent, overflow, overflow > 0, false));
        }

        return new DamageSettlementResult(outcomes, physicalSpent, magicSpent, hpLoss, packet.Healing);
    }

    /// <summary>
    /// Resolve a packet as direct HP damage. Channel identity is retained for reporting, but
    /// neither channel resistance nor armor pools participate in this settlement strategy.
    /// </summary>
    public static DamageSettlementResult ResolveDirectHp(DamagePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        var outcomes = new List<ChannelSettlementOutcome>(packet.Components.Count);
        long hpLoss = 0;
        foreach (var component in packet.Components)
        {
            if (component.RawDamageFixed <= 0)
            {
                continue;
            }

            var layer = component.Channel is CombatChannel channel
                ? CombatChannelRules.LayerOf(channel)
                : (ArmorLayerKind?)null;
            hpLoss = checked(hpLoss + component.RawDamageFixed);
            outcomes.Add(new ChannelSettlementOutcome(
                component.Channel,
                layer,
                component.RawDamageFixed,
                component.RawDamageFixed,
                0,
                component.RawDamageFixed,
                true,
                true));
        }

        return new DamageSettlementResult(outcomes, 0, 0, hpLoss, packet.Healing);
    }

    /// <summary>
    /// Converts each channel's raw fixed-point total through its resistance once. If a packet
    /// contains repeated components for the same channel, distribute that rounded total back
    /// to the original components by largest remainder so per-component outcomes still sum
    /// exactly to the channel-level result.
    /// </summary>
    private static long[] BuildChannelConsumptionAllocations(
        DamagePacket packet,
        TargetDefenseState defense)
    {
        var allocations = new long[packet.Components.Count];
        var groups = new Dictionary<CombatChannel, List<int>>();
        for (var index = 0; index < packet.Components.Count; index++)
        {
            var component = packet.Components[index];
            if (component.RawDamageFixed <= 0 || component.Channel is not CombatChannel channel)
            {
                continue;
            }

            if (!groups.TryGetValue(channel, out var indices))
            {
                indices = [];
                groups.Add(channel, indices);
            }

            indices.Add(index);
        }

        foreach (var (channel, indices) in groups)
        {
            var factorBasisPoints = ResistanceAt(defense, channel);
            var remainders = new long[indices.Count];
            long wholeTotal = 0;
            long remainderTotal = 0;
            for (var localIndex = 0; localIndex < indices.Count; localIndex++)
            {
                var componentIndex = indices[localIndex];
                var rawNumerator = checked(packet.Components[componentIndex].RawDamageFixed * Scale);
                var whole = rawNumerator / factorBasisPoints;
                allocations[componentIndex] = whole;
                wholeTotal = checked(wholeTotal + whole);
                remainders[localIndex] = rawNumerator % factorBasisPoints;
                remainderTotal = checked(remainderTotal + remainders[localIndex]);
            }

            // Sum the fractional remainders before rounding. This avoids both repeated
            // per-component rounding and an overflowing aggregate numerator.
            var remainingUnits = FixedRound.Div(remainderTotal, factorBasisPoints);
            foreach (var localIndex in Enumerable.Range(0, indices.Count)
                .OrderByDescending(index => remainders[index])
                .ThenBy(index => index)
                .Take(checked((int)remainingUnits)))
            {
                var componentIndex = indices[localIndex];
                allocations[componentIndex] = checked(allocations[componentIndex] + 1);
            }

            // The per-component allocations must add to the once-rounded channel total.
            // Checked summation also rejects packets whose aggregate consume cannot be represented.
            var allocatedTotal = indices.Aggregate(
                0L,
                (total, index) => checked(total + allocations[index]));
            _ = checked(wholeTotal + remainingUnits);
            if (allocatedTotal != checked(wholeTotal + remainingUnits))
            {
                throw new InvalidOperationException("Channel consumption allocation did not preserve its rounded total.");
            }
        }

        return allocations;
    }

    private static int ResistanceAt(TargetDefenseState defense, CombatChannel channel)
    {
        if (defense.ResistanceBasisPoints is { } values
            && (int)channel < values.Count
            && values[(int)channel] > 0)
        {
            return values[(int)channel];
        }

        return (int)Scale;
    }

    public static DamageSettlementResult Empty()
        => new([], 0, 0, 0, 0);
}

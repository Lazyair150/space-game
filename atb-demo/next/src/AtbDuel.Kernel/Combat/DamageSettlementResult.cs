namespace AtbDuel.Kernel;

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

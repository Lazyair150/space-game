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
/// Shared numeric input for weapon and attribute-scaled skill damage. Domain objects remain
/// distinct; only the panel + attack-attribute scaling contract is shared.
/// </summary>
internal sealed record AttackDamageProfile(
    IReadOnlyList<WeaponPanelComponent> Panel,
    CombatWeaponKind AttackKind,
    int AttributeCoefficientBasisPoints);

/// <summary>
/// Unified effect entry: a signed amount (positive damage, negative healing). A null channel
/// means direct true HP (true damage or healing), bypassing armor and k_c.
/// </summary>
internal sealed record SkillEffectSpec(CombatChannel? Channel, int Amount);

internal readonly record struct CombatantAttack(int PhysicalAttack, int MagicAttack);

internal sealed record TargetDefenseState(
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<int> ResistanceBasisPoints);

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
internal sealed record DamageSettlementResult(
    IReadOnlyList<ChannelSettlementOutcome> Outcomes,
    long PhysicalArmorSpentFixed,
    long MagicArmorSpentFixed,
    long HpLossFixed,
    int Healing)
{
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

        if (numerator >= 0)
        {
            return (numerator + denominator / 2) / denominator;
        }

        return -((-numerator + denominator / 2) / denominator);
    }

    public static int ToInt(long fixedValue) => checked((int)Div(fixedValue, CombatChannelRules.Scale));
}

/// <summary>
/// Pure settlement core: weapon panel -> T = B + k*P/M -> per-channel X_c -> consume = X_c/k_c
/// -> armor absorb -> overflow to true HP -> broke-armor flag. Skill effects enter as a unified
/// signed component list; healing and channel-less damage bypass armor and k_c.
/// </summary>
internal static class DamageSettlement
{
    private const long Scale = CombatChannelRules.Scale;

    public static DamageSettlementResult ResolveWeaponAttack(
        WeaponProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)Scale)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return ResolveAttackDamage(profile.EffectiveAttackDamageProfile, attack, defense, segmentMultiplierBasisPoints);
    }

    public static DamageSettlementResult ResolveAttackDamage(
        AttackDamageProfile profile,
        CombatantAttack attack,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)Scale)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var panel = profile.Panel;
        var baseDamage = 0;
        foreach (var component in panel)
        {
            baseDamage += component.Amount;
        }

        if (baseDamage <= 0 || segmentMultiplierBasisPoints <= 0)
        {
            return Empty();
        }

        var stat = profile.AttackKind == CombatWeaponKind.Magic
            ? attack.MagicAttack
            : attack.PhysicalAttack;
        var totalFixed = baseDamage * Scale + (long)profile.AttributeCoefficientBasisPoints * stat;
        if (totalFixed < 0)
        {
            totalFixed = 0;
        }

        var effects = new List<(CombatChannel? Channel, long RawFixed)>(panel.Count);
        foreach (var component in panel)
        {
            if (component.Amount <= 0)
            {
                continue;
            }

            // X_c = T * amount_c / B, then combo segment multiplier mu.
            var raw = FixedRound.Div(totalFixed * component.Amount, baseDamage);
            raw = FixedRound.Div(raw * segmentMultiplierBasisPoints, Scale);
            effects.Add((component.Channel, raw));
        }

        return Resolve(effects, defense, healing: 0);
    }

    public static DamageSettlementResult ResolveSkillEffects(
        IReadOnlyList<SkillEffectSpec>? effects,
        TargetDefenseState defense,
        int segmentMultiplierBasisPoints = (int)Scale)
    {
        if (effects is null || effects.Count == 0 || segmentMultiplierBasisPoints <= 0)
        {
            return Empty();
        }

        var entries = new List<(CombatChannel? Channel, long RawFixed)>(effects.Count);
        var healing = 0;
        foreach (var effect in effects)
        {
            var scaledFixed = FixedRound.Div((long)Math.Abs(effect.Amount) * Scale * segmentMultiplierBasisPoints, Scale);
            if (effect.Amount < 0)
            {
                healing = checked(healing + FixedRound.ToInt(scaledFixed));
            }
            else if (effect.Amount > 0)
            {
                entries.Add((effect.Channel, scaledFixed));
            }
        }

        return Resolve(entries, defense, healing);
    }

    /// <summary>
    /// Resolve an already-computed ordered sequence of channel raw damages against one target.
    /// Shared by weapon attacks and skill effects; keeps pool consumption strictly sequential.
    /// </summary>
    private static DamageSettlementResult Resolve(
        IReadOnlyList<(CombatChannel? Channel, long RawFixed)> entries,
        TargetDefenseState defense,
        int healing)
    {
        var outcomes = new List<ChannelSettlementOutcome>(entries.Count);
        var physicalRemaining = (long)Math.Max(0, defense.PhysicalArmor) * Scale;
        var magicRemaining = (long)Math.Max(0, defense.MagicArmor) * Scale;
        long physicalSpent = 0;
        long magicSpent = 0;
        long hpLoss = 0;

        foreach (var (channel, rawFixed) in entries)
        {
            if (rawFixed <= 0)
            {
                continue;
            }

            if (channel is null)
            {
                // Direct true damage: no armor, no k_c, always counts as broke.
                hpLoss += rawFixed;
                outcomes.Add(new ChannelSettlementOutcome(
                    null, null, rawFixed, rawFixed, 0, rawFixed, true, true));
                continue;
            }

            var value = channel.Value;
            var layer = CombatChannelRules.LayerOf(value);
            var factorBasisPoints = ResistanceAt(defense, value);
            var consumeFixed = FixedRound.Div(rawFixed * Scale, factorBasisPoints);
            long spent;
            if (layer == ArmorLayerKind.Physical)
            {
                spent = Math.Min(consumeFixed, physicalRemaining);
                physicalRemaining -= spent;
                physicalSpent += spent;
            }
            else
            {
                spent = Math.Min(consumeFixed, magicRemaining);
                magicRemaining -= spent;
                magicSpent += spent;
            }

            var overflow = consumeFixed - spent;
            hpLoss += overflow;
            outcomes.Add(new ChannelSettlementOutcome(
                value, layer, rawFixed, consumeFixed, spent, overflow, overflow > 0, false));
        }

        return new DamageSettlementResult(outcomes, physicalSpent, magicSpent, hpLoss, healing);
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

    public static TargetDefenseState DefenseOf(UnitState unit)
        => new(unit.PhysicalArmor, unit.MagicArmor, unit.ChannelResistanceBasisPoints);

    public static DamageSettlementResult Empty()
        => new([], 0, 0, 0, 0);
}

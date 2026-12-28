namespace AtbDuel.Kernel;

internal enum TargetSide
{
    Enemy = 0,
    Ally = 1,
}

internal enum TargetMode
{
    Single = 0,
    Group = 1,
    Random = 2,
}

internal enum EffectKind
{
    Damage = 0,
    Heal = 1,
}

/// <summary>Immutable weapon definition (content-level in the full system; R1.4 kernel fixture).</summary>
internal enum AttackPatternKind
{
    Direct = 0,
    ChargeFirstEnemy = 1,
}

internal sealed record WeaponProfile(
    string Id,
    string CategoryId,
    int TickModifier,
    TargetMode AttackMode,
    int HitCount,
    int DamagePerHit,
    int Range,
    IReadOnlyList<string>? SkillIds = null,
    IReadOnlyList<WeaponPanelComponent>? DamagePanel = null,
    CombatWeaponKind? AttackKind = null,
    int PhysicalCoefficientBasisPoints = 0,
    int MagicCoefficientBasisPoints = 0,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null,
    AttackPatternKind AttackPattern = AttackPatternKind.Direct)
{
    public int SegmentMultiplier(int segmentIndex)
        => SegmentMultipliersBasisPoints is { Count: > 0 } list && segmentIndex >= 0 && segmentIndex < list.Count
            ? list[segmentIndex]
            : 10000;

    /// <summary>Per-segment channel panel; legacy fixtures without a panel attack with raw strike damage.</summary>
    public IReadOnlyList<WeaponPanelComponent> EffectivePanel =>
        DamagePanel is { Count: > 0 }
            ? DamagePanel
            : [new WeaponPanelComponent(CombatChannel.Strike, DamagePerHit)];

    public CombatWeaponKind EffectiveKind =>
        AttackKind ?? (MagicCoefficientBasisPoints > 0 && PhysicalCoefficientBasisPoints == 0
            ? CombatWeaponKind.Magic
            : CombatWeaponKind.Physical);

    public AttackDamageProfile EffectiveAttackDamageProfile => new(
        EffectivePanel,
        EffectiveKind,
        EffectiveKind == CombatWeaponKind.Magic ? MagicCoefficientBasisPoints : PhysicalCoefficientBasisPoints);
}

/// <summary>Immutable resolved skill-instance profile registered against its concrete owner.</summary>
internal sealed record SkillProfile(
    string CategoryId,
    TargetSide TargetSide,
    int Range,
    TargetMode TargetMode,
    EffectKind EffectKind,
    int Value,
    int MaxTargets,
    bool AllowSelf,
    string? SourceSkillId = null,
    string? DisplayName = null,
    string? SkillInstanceId = null)
{
    /// <summary>Unified signed effect list; legacy single-value profiles fall back to direct HP.</summary>
    public IReadOnlyList<SkillEffectSpec>? Effects { get; init; }

    public IReadOnlyList<SkillEffectSpec> EffectiveEffects => Effects is { Count: > 0 }
        ? Effects
        : [new SkillEffectSpec(null, EffectKind == EffectKind.Heal ? -Value : Value)];

    public AttackDamageProfile? AttackDamageProfile { get; init; }
    public int HitCount { get; init; } = 1;
    public IReadOnlyList<int>? SegmentMultipliersBasisPoints { get; init; }

    public int SegmentMultiplier(int segmentIndex)
        => SegmentMultipliersBasisPoints is { Count: > 0 } values
            && segmentIndex >= 0 && segmentIndex < values.Count
                ? values[segmentIndex]
                : 10000;
}

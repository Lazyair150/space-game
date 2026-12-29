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
    bool CanSelectTargetsBehindUnits = true,
    TargetingPattern? Pattern = null)
{
    public string? AttributeGrade { get; init; }

    /// <summary>统一目标选取原型；缺省由旧字段推导，保证旧内容与旧回放语义不变。</summary>
    public TargetingPattern Targeting => Pattern
        ?? TargetingPattern.FromLegacy(TargetSide.Enemy, Range, false, CanSelectTargetsBehindUnits);

    /// <summary>仅当显式模式偏离旧字段推导语义时才写入回放摘要，保证旧 v1 字节不变。</summary>
    public bool HasNonLegacyPattern => Pattern is { } pattern
        && pattern != TargetingPattern.FromLegacy(TargetSide.Enemy, Range, false, CanSelectTargetsBehindUnits);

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
    public bool CanSelectTargetsBehindUnits { get; init; } = true;
    public TargetingPattern? Pattern { get; init; }
    public string? AttributeGrade { get; init; }

    /// <summary>统一目标选取原型；缺省由旧字段推导，保证旧内容与旧回放语义不变。</summary>
    public TargetingPattern Targeting => Pattern
        ?? TargetingPattern.FromLegacy(TargetSide, Range, AllowSelf, CanSelectTargetsBehindUnits);

    /// <summary>仅当显式模式偏离旧字段推导语义时才写入回放摘要，保证旧 v1 字节不变。</summary>
    public bool HasNonLegacyPattern => Pattern is { } pattern
        && pattern != TargetingPattern.FromLegacy(TargetSide, Range, AllowSelf, CanSelectTargetsBehindUnits);

    public int SegmentMultiplier(int segmentIndex)
        => SegmentMultipliersBasisPoints is { Count: > 0 } values
            && segmentIndex >= 0 && segmentIndex < values.Count
                ? values[segmentIndex]
                : 10000;
}

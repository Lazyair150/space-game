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
internal sealed record WeaponProfile(
    string Id,
    string CategoryId,
    int TickModifier,
    TargetMode AttackMode,
    int HitCount,
    int DamagePerHit,
    int Range,
    IReadOnlyList<string>? SkillIds = null);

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
    string? SkillInstanceId = null);

internal static class UnarmedProfile
{
    public static readonly WeaponProfile Instance = new(
        Id: "unarmed",
        CategoryId: string.Empty,
        TickModifier: 0,
        AttackMode: TargetMode.Single,
        HitCount: 1,
        DamagePerHit: 1,
        Range: 1);
}

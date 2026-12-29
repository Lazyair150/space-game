using AtbDuel.Contracts;

namespace AtbDuel.ContentTool;

public sealed record ContentCounts(int Categories, int Characters, int Weapons, int Skills);

/// <summary>离线枚举的三人（或规则集上场人数）组合配齐可行性；Samples 最多保留前 10 个不可行组合供调优定位。</summary>
public sealed record ComboFeasibility(
    long TotalCombinations,
    long FeasibleCombinations,
    IReadOnlyList<string> InfeasibleSamples);

/// <summary>按武器类别汇总的配平参考指标；全部来自内容包字段，不代表规则判定。</summary>
public sealed record CategoryBalance(
    string Id,
    string Name,
    int WeaponCount,
    int CharacterCoverage,
    int? MinRange,
    int? MaxRange,
    double AverageTotalDamage,
    IReadOnlyList<string> TargetModes,
    int? MinTickModifier,
    int? MaxTickModifier,
    string? SkillId,
    string? SkillName,
    DuelEffectKind? SkillEffect,
    DuelTargetMode? SkillTargetMode,
    int? SkillValue,
    int? SkillMaxTargets);

public sealed record WeaponBalance(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int DamagePerHit,
    int TotalDamage,
    int Range,
    DuelTargetMode TargetMode,
    int TickModifier,
    string? Weight);

public sealed record CharacterBalance(
    string Id,
    string Name,
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> AllowedCategories,
    int EquippableWeaponCount,
    int? MaxAttackTotalDamage,
    string? MaxAttackWeaponId);

public sealed record ContentAnalysisReport(
    bool Valid,
    string ApiVersion,
    string? ContentVersion,
    string? ContentHash,
    DuelRuleset? Ruleset,
    ContentCounts Counts,
    ComboFeasibility? Combinations,
    IReadOnlyList<CategoryBalance> Categories,
    IReadOnlyList<WeaponBalance> Weapons,
    IReadOnlyList<CharacterBalance> Characters,
    IReadOnlyList<DuelError> Errors);

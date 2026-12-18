namespace AtbDuel.Contracts;

/// <summary>内容包规则参数。v1 规则要求 UnitsPerSide == CellsPerSide 且 WeaponsPerUnit == 2。</summary>
public sealed record DuelRuleset(
    int CellsPerSide,
    int UnitsPerSide,
    int HandSize,
    int WeaponsPerUnit);

public sealed record DuelCategoryDef(
    string Id,
    string Name,
    string? Note = null);

public sealed record DuelCharacterDef(
    string Id,
    string Name,
    string Persona,
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> AllowedCategories);

public sealed record DuelWeaponDef(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int DamagePerHit,
    int Range,
    DuelTargetMode TargetMode,
    int TickModifier,
    string? Weight = null,
    string? Note = null);

public sealed record DuelSkillDef(
    string Id,
    string Category,
    string Name,
    DuelEffectKind Effect,
    DuelTargetSide TargetSide,
    int Range,
    DuelTargetMode TargetMode,
    int Value,
    int MaxTargets,
    bool AllowSelf = false,
    string? Note = null);

/// <summary>
/// 公共内容包（角色/武器/类别技能与规则参数）。内容只描述“世界有什么”，
/// 规则算法固定在 Core；修改内容无需改动 Contracts 版本。
/// </summary>
public sealed record DuelContentPack(
    string ContentVersion,
    DuelRuleset Ruleset,
    IReadOnlyList<DuelCategoryDef> Categories,
    IReadOnlyList<DuelCharacterDef> Characters,
    IReadOnlyList<DuelWeaponDef> Weapons,
    IReadOnlyList<DuelSkillDef> Skills);

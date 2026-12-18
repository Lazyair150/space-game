namespace AtbDuel.Core.Content;

// 内容包的未校验输入结构：可由 JSON 反序列化（M1 内容加载）或由 Runtime 从 Contracts DTO 映射得到。
// 字段保持可空，以便校验器统一给出带路径的结构化错误。
internal sealed class ContentPackInput
{
    public string? ContentVersion { get; set; }
    public RulesetInput? Ruleset { get; set; }
    public List<CategoryInput>? Categories { get; set; }
    public List<CharacterInput>? Characters { get; set; }
    public List<WeaponInput>? Weapons { get; set; }
    public List<SkillInput>? Skills { get; set; }
}

internal sealed class RulesetInput
{
    public int? CellsPerSide { get; set; }
    public int? UnitsPerSide { get; set; }
    public int? HandSize { get; set; }
    public int? WeaponsPerUnit { get; set; }
}

internal sealed class CategoryInput
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Note { get; set; }
}

internal sealed class CharacterInput
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Persona { get; set; }
    public int? MaxHp { get; set; }
    public int? BaseTick { get; set; }
    public List<string>? AllowedCategories { get; set; }
}

internal sealed class WeaponInput
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Category { get; set; }
    public int? HitCount { get; set; }
    public int? DamagePerHit { get; set; }
    public int? Range { get; set; }
    public string? TargetMode { get; set; }
    public int? TickModifier { get; set; }
    public string? Weight { get; set; }
    public string? Note { get; set; }
}

internal sealed class SkillInput
{
    public string? Id { get; set; }
    public string? Category { get; set; }
    public string? Name { get; set; }
    public string? Effect { get; set; }
    public string? TargetSide { get; set; }
    public int? Range { get; set; }
    public string? TargetMode { get; set; }
    public int? Value { get; set; }
    public int? MaxTargets { get; set; }
    public bool AllowSelf { get; set; }
    public string? Note { get; set; }
}

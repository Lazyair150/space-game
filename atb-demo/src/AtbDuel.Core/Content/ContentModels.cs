using System.Collections.Immutable;

namespace AtbDuel.Core.Content;

internal enum TargetMode
{
    Single,
    Group,
    Random,
}

internal enum EffectKind
{
    Damage,
    Heal,
}

internal enum TargetSide
{
    Enemy,
    Ally,
}

internal readonly record struct CategoryId(string Value)
{
    public override string ToString() => Value;
}

internal readonly record struct CharacterId(string Value)
{
    public override string ToString() => Value;
}

internal readonly record struct WeaponDefId(string Value)
{
    public override string ToString() => Value;
}

internal readonly record struct SkillId(string Value)
{
    public override string ToString() => Value;
}

internal sealed record Ruleset(int CellsPerSide, int UnitsPerSide, int HandSize, int WeaponsPerUnit)
{
    public int TotalCells => CellsPerSide * 2;

    public int OwnStartCell(Side side) => side == Side.Player0 ? 0 : CellsPerSide;

    public int OwnEndCell(Side side) => side == Side.Player0 ? CellsPerSide - 1 : TotalCells - 1;

    public bool OwnsCell(Side side, int cell) => cell >= OwnStartCell(side) && cell <= OwnEndCell(side);
}

internal sealed record CategoryDef(CategoryId Id, string Name, string? Note);

internal sealed record CharacterDef(
    CharacterId Id,
    string Name,
    string Persona,
    int MaxHp,
    int BaseTick,
    ImmutableArray<CategoryId> AllowedCategories);

internal sealed record WeaponDef(
    WeaponDefId Id,
    string Name,
    CategoryId Category,
    int HitCount,
    int DamagePerHit,
    int Range,
    TargetMode TargetMode,
    int TickModifier,
    string? Weight,
    string? Note);

internal sealed record SkillDef(
    SkillId Id,
    CategoryId Category,
    string Name,
    EffectKind Effect,
    TargetSide TargetSide,
    int Range,
    TargetMode TargetMode,
    int Value,
    int MaxTargets,
    bool AllowSelf,
    string? Note);

internal sealed class DuelContent
{
    private readonly Dictionary<CategoryId, CategoryDef> _categories;
    private readonly Dictionary<CharacterId, CharacterDef> _characters;
    private readonly Dictionary<WeaponDefId, WeaponDef> _weapons;
    private readonly Dictionary<CategoryId, SkillDef> _skillsByCategory;
    private readonly Dictionary<SkillId, SkillDef> _skills;

    public DuelContent(
        string contentVersion,
        Ruleset ruleset,
        ImmutableArray<CategoryDef> categories,
        ImmutableArray<CharacterDef> characters,
        ImmutableArray<WeaponDef> weapons,
        ImmutableArray<SkillDef> skills)
    {
        ContentVersion = contentVersion;
        Ruleset = ruleset;
        Categories = categories;
        Characters = characters;
        Weapons = weapons;
        Skills = skills;

        _categories = categories.ToDictionary(x => x.Id);
        _characters = characters.ToDictionary(x => x.Id);
        _weapons = weapons.ToDictionary(x => x.Id);
        _skillsByCategory = skills.ToDictionary(x => x.Category);
        _skills = skills.ToDictionary(x => x.Id);
    }

    public string ContentVersion { get; }

    public Ruleset Ruleset { get; }

    public ImmutableArray<CategoryDef> Categories { get; }

    public ImmutableArray<CharacterDef> Characters { get; }

    public ImmutableArray<WeaponDef> Weapons { get; }

    public ImmutableArray<SkillDef> Skills { get; }

    public CharacterDef Character(CharacterId id) => _characters[id];

    public WeaponDef Weapon(WeaponDefId id) => _weapons[id];

    public bool TryWeapon(WeaponDefId id, out WeaponDef def) => _weapons.TryGetValue(id, out def!);

    public bool TryCharacter(CharacterId id, out CharacterDef def) => _characters.TryGetValue(id, out def!);

    public CategoryDef Category(CategoryId id) => _categories[id];

    public SkillDef? SkillFor(CategoryId category) =>
        _skillsByCategory.TryGetValue(category, out var skill) ? skill : null;

    public bool TrySkill(SkillId id, out SkillDef skill) => _skills.TryGetValue(id, out skill!);
}

internal enum ContentErrorCode
{
    InvalidJson,
    MissingContentVersion,
    InvalidRuleset,
    InvalidCategory,
    InvalidCharacter,
    InvalidWeapon,
    InvalidSkill,
    DuplicateId,
    UnknownReference,
    DuplicateSkillForCategory,
    InvalidSkillTargeting,
    TooFewCharacters,
    InfeasibleEquipment,
}

internal sealed record ContentError(ContentErrorCode Code, string Path, string Message);

internal sealed record ContentLoadResult(DuelContent? Content, ImmutableArray<ContentError> Errors)
{
    public bool Success => Content is not null && Errors.IsEmpty;
}

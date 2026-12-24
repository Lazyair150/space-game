namespace AtbDuel.Characters;

/// <summary>Weapon category catalog entry. Categories are content data, never kernel constants.</summary>
public sealed record WeaponCategoryDefinition(string Id, string Name, string? Note = null);

/// <summary>Target selection vocabulary shared by weapon attacks and skill levels.</summary>
public enum WeaponTargetMode
{
    Single = 0,
    Group = 1,
    Random = 2,
}

/// <summary>
/// Static weapon template. A weapon template carries only shared attributes; concrete owned
/// weapons are independent WeaponInstance individuals referencing this template. Weapons may
/// repeat both across a lineup and within one character's two weapon slots.
/// </summary>
public sealed record WeaponDefinition(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int DamagePerHit,
    int Range,
    WeaponTargetMode TargetMode,
    int TickModifier,
    string Weight,
    string? Note = null,
    int SkillSlotCapacity = 1);

public enum SkillEffect
{
    Damage = 0,
    Heal = 1,
}

public enum SkillTargetSide
{
    Enemy = 0,
    Ally = 1,
}

/// <summary>
/// One complete authored effect level (Lv.1/Lv.2/Lv.3) of a skill. A level carries its own
/// complete effect semantics and the minimum total Jar demand that activates it. There is no
/// difficulty key, no instance level and no per-order effect override.
/// </summary>
public sealed record SkillPowerTierDefinition(
    int Level,
    int MinimumTotalJars,
    int Value,
    int MaxTargets,
    int Range,
    SkillEffect Effect,
    SkillTargetSide TargetSide,
    WeaponTargetMode TargetMode,
    bool AllowSelf);

/// <summary>
/// Shared skill template. Effects are defined as three explicit levels (Lv.1, Lv.2, Lv.3)
/// with strictly increasing Jar thresholds; a concrete SkillInstance owns its own order slots
/// and the delivered order's configured total Jar count selects the matching level.
/// </summary>
public sealed record SkillDefinition(
    string Id,
    string Name,
    string Category,
    SkillKind Kind = SkillKind.Weapon,
    string? Note = null,
    IReadOnlyList<SkillPowerTierDefinition>? PowerTiers = null);

public enum ProducerOutputKind
{
    Liquid = 0,
    Jar = 1,
    EmptyJar = 2,
}

/// <summary>
/// Producer module definition. Numbers are content parameters; the mechanism itself is
/// producer accumulation, buffering and delivery into the owning character's resource domain.
/// </summary>
public sealed record ProducerModuleDefinition(
    string DefinitionId,
    int IntervalTicks,
    ProducerOutputKind OutputKind,
    int AmountPerCycle,
    int BufferCapacity,
    ShapeId? Shape,
    LiquidKind Liquid);

public enum WorkbenchSlot
{
    Main = 0,
    Secondary = 1,
}

/// <summary>Workbench module definition mapped onto a v3 workbench installed in Main/Secondary.</summary>
public sealed record WorkbenchModuleDefinition(
    string DefinitionId,
    WorkbenchSlot Slot,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<ShapeId> MainShapes,
    IReadOnlyList<ShapeId> ExtraShapes,
    IReadOnlyList<LiquidKind> AcceptedLiquids,
    LiquidKind StoredLiquidType,
    int StoredLiquidCount);

public enum OrderType
{
    A = 0,
    B = 1,
}

public sealed record OrderRequirement(ShapeId Shape, LiquidKind Liquid, int Count);

/// <summary>
/// Resource order recipe used by the character domain executor. In the current rules an order
/// instance belongs to a concrete SkillInstance and carries player-configured requirements;
/// this record is the materialized runtime recipe passed to the domain backend (and the shape
/// of optional content order presets offered by the editor).
/// </summary>
public sealed record OrderModuleDefinition(
    string DefinitionId,
    OrderType Type,
    IReadOnlyList<OrderRequirement> Requirements);

/// <summary>
/// Intrinsic resource-domain parameters plus factory-default module templates for one role
/// template. Runtime module instances are created per unit during compile from preparation
/// configuration; this template owns no runtime state and no order configuration.
/// </summary>
public sealed record RoleWorldConstructDefinition(
    ShapeId Shape,
    LiquidKind Liquid,
    int ResourceZoneInitialCapacity,
    ProducerModuleDefinition Producer,
    WorkbenchModuleDefinition Workbench);

/// <summary>Factory default loadout references used to prefill preparation editors.</summary>
public sealed record RoleConstructDefaults(
    IReadOnlyList<string> ProducerIds,
    string WorkbenchId,
    string CurrentWeaponId,
    string ReserveWeaponId);

/// <summary>
/// Role template. Public battle-card attributes, intrinsic domain parameters, and editor
/// default loadout references. It owns no character instances, weapon instances, skills, order
/// instances, module runtime state or resource stock.
/// </summary>
public sealed record RoleCoreDefinition(
    string Id,
    string Name,
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> WeaponCategories,
    RoleWorldConstructDefinition World,
    string Persona,
    RoleConstructDefaults? Defaults = null,
    int SkillSlotCapacity = 1)
{
    public ShapeId Shape => World.Shape;

    public LiquidKind Liquid => World.Liquid;

    public int ResourceZoneInitialCapacity => World.ResourceZoneInitialCapacity;
}

/// <summary>Versioned content pack v2 (part 2): shared templates and catalogs.</summary>
public sealed record CharacterContentPack(
    string PackId,
    string Version,
    ShapeCatalog Shapes,
    IReadOnlyList<RoleCoreDefinition> Roles,
    IReadOnlyList<WeaponCategoryDefinition> WeaponCategories,
    IReadOnlyList<WeaponDefinition> Weapons,
    IReadOnlyList<SkillDefinition> Skills,
    IReadOnlyList<ProducerModuleDefinition>? ProducerLibrary = null,
    IReadOnlyList<WorkbenchModuleDefinition>? WorkbenchLibrary = null,
    IReadOnlyList<OrderModuleDefinition>? OrderLibrary = null);

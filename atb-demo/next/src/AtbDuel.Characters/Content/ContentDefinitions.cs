namespace AtbDuel.Characters;

/// <summary>Weapon category catalog entry. Categories are content data, never kernel constants.</summary>
public sealed record WeaponCategoryDefinition(string Id, string Name, string? Note = null);

/// <summary>Next-owned weapon target vocabulary; it is data, not a selected combat rule.</summary>
public enum WeaponTargetMode
{
    Single = 0,
    Group = 1,
    Random = 2,
}

/// <summary>
/// Static weapon catalog entry. It carries weapon profile data plus the default skill grants
/// and order-plan grants copied into each concrete weapon instance during authority composition.
/// It contains no executable skill or attack behavior.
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
    IReadOnlyList<string>? DefaultSkillIds = null,
    IReadOnlyList<SkillOrderPlanGrantDefinition>? DefaultSkillOrderPlans = null,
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
/// Shared skill definition: effect and targeting semantics plus explicitly authored power tiers.
/// Ownership and order plans live on concrete SkillInstances, never on this shared definition.
/// </summary>
public sealed record SkillDefinition(
    string Id,
    string Name,
    string Category,
    SkillEffect Effect,
    SkillTargetSide TargetSide,
    WeaponTargetMode TargetMode,
    int Range,
    int Value,
    int MaxTargets,
    bool AllowSelf,
    string? Note = null,
    IReadOnlyList<SkillPowerTierDefinition>? PowerTiers = null,
    SkillKind Kind = SkillKind.Weapon,
    int DefaultLevel = 1,
    int InventoryCopies = 1);

/// <summary>One authored skill effect level. Level is selected only from actual Jar demand; Difficulty is retained as a legacy content key.</summary>
/// <summary>
/// The concrete effect profile selected when an order is delivered with enough Jars for this level.
/// EffectMultiplier scales the base Skill.Value (rounded away from zero); explicit Value
/// overrides the multiplier. Range and MaxTargets are discrete and therefore use explicit
/// overrides rather than implicit scaling.
/// </summary>
public sealed record SkillEffectProfileDefinition(
    decimal? EffectMultiplier = null,
    int? Value = null,
    int? Range = null,
    int? MaxTargets = null,
    SkillEffect? Effect = null,
    SkillTargetSide? TargetSide = null,
    WeaponTargetMode? TargetMode = null,
    bool? AllowSelf = null);

public sealed record SkillPowerTierDefinition(
    int Difficulty,
    int Value,
    int MaxTargets,
    int MinimumTotalJars = 1,
    SkillEffectProfileDefinition? EffectProfile = null,
    int Level = 0);

/// <summary>One order recipe available to one skill instance; it does not define the skill itself.</summary>
/// <summary>Instance-owned binding from one SkillInstance to an order definition. Difficulty is legacy metadata and never selects an effect level.</summary>
public sealed record SkillOrderPlanDefinition(
    string Id,
    string OrderDefinitionId,
    int Difficulty,
    SkillEffectProfileDefinition? EffectProfile = null);

/// <summary>Content grant that materializes an order plan on each matching owned skill instance.</summary>
/// <summary>Content-template grant: Difficulty is the referenced order template's difficulty, not a skill effect tier.</summary>
public sealed record SkillOrderPlanGrantDefinition(
    string SkillDefinitionId,
    string Id,
    string OrderDefinitionId,
    int Difficulty);

public enum ProducerOutputKind
{
    Liquid = 0,
    Jar = 1,
    EmptyJar = 2,
}

/// <summary>
/// Producer module definition. Numbers are content parameters (fixture defaults until R5);
/// the mechanism itself is host-side production accumulation, buffering and delivery.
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
/// Order module definition: resource demand passed to the embedded solver. Skill bindings belong
/// to SkillInstance-owned order plans; SkillId remains a migration-only legacy field and is not
/// used by the new combat.use_skill path.
/// </summary>
public sealed record OrderModuleDefinition(
    string DefinitionId,
    OrderType Type,
    IReadOnlyList<OrderRequirement> Requirements,
    int Difficulty = 0,
    string? SkillId = null);

/// <summary>
/// Materialized resource-world construct carried by one role. Content 2.5 authors only the
/// intrinsic world parameters; the codec resolves the role's factory defaults from the
/// pack-level libraries into these three slots for compatibility with existing consumers
/// and test fixtures. The in-memory runtime never treats the materialized slots as a
/// second editable library: preparation configured copies are what get compiled.
/// Shape/Liquid are intrinsic to the role's domain; configured part compatibility and the
/// single-liquid rule are validated at preparation time.
/// </summary>
public sealed record RoleWorldConstructDefinition(
    ShapeId Shape,
    LiquidKind Liquid,
    int ResourceZoneInitialCapacity,
    ProducerModuleDefinition Producer,
    WorkbenchModuleDefinition Workbench,
    OrderModuleDefinition Order);

/// <summary>Factory loadout references; runtime instances are still created per unit during compile.</summary>
public sealed record RoleConstructDefaults(
    IReadOnlyList<string> ProducerIds,
    string WorkbenchId,
    string OrderId,
    string CurrentWeaponId,
    string ReserveWeaponId)
{
    /// <summary>Compatibility alias for the first default producer; new content owns the full ordered list.</summary>
    public string ProducerId => ProducerIds is { Count: > 0 } ? ProducerIds[0] : string.Empty;
}

/// <summary>
/// Role definition. Public battle-card attributes, intrinsic world parameters, and factory
/// defaults. It owns no weapon instances, module runtime state or resource stock (ADR-0002).
/// Content 2.5 resolves the defaults against the pack libraries and materializes World's
/// compatibility module slots; runtime instances are still created per unit during compile.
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
    IReadOnlyList<string>? DefaultSkillIds = null,
    IReadOnlyList<SkillOrderPlanGrantDefinition>? DefaultSkillOrderPlans = null,
    int SkillSlotCapacity = 1)
{
    public ShapeId Shape => World.Shape;

    public LiquidKind Liquid => World.Liquid;

    public int ResourceZoneInitialCapacity => World.ResourceZoneInitialCapacity;
}

/// <summary>Versioned content pack v2 (part 2): shapes/liquids, role cores with world constructs, catalogs.</summary>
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

namespace AtbDuel.Characters;

/// <summary>
/// Role core (public card definition). Fixed public attributes only; it owns no weapon
/// instances, module instances, resource stock or producer/order runtime state (ADR-0002).
/// Q2 (2026-12-16): single shape / single liquid are personalization parameters for the
/// default producer only and do not constrain other modules, workbenches or domain outputs.
/// </summary>
public sealed record RoleCoreDefinition(
    string Id,
    string Name,
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> WeaponCategories,
    ShapeId Shape,
    LiquidKind Liquid,
    int ResourceZoneInitialCapacity,
    string Persona);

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
/// Static weapon catalog entry. Values are display/content metadata for later S1-c reconstruction;
/// this type is not consumed by Kernel or Authority and establishes no skill/attack rule.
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
    string? Note = null);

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
/// Static skill catalog entry. The type describes metadata only: no effect, targeting, cost or
/// activation rule is bound to this declaration in S1-b.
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
    string? Note = null);

public enum ProducerOutputKind
{
    Liquid = 0,
    Jar = 1,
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
/// Order module definition: resource demand passed to the embedded solver. ATB effect binding
/// and lifecycle semantics are intentionally absent until DG3/R3.
/// </summary>
public sealed record OrderModuleDefinition(
    string DefinitionId,
    OrderType Type,
    IReadOnlyList<OrderRequirement> Requirements,
    int Difficulty = 0);

/// <summary>
/// Explicit initial module kit of one public role (content 2.2 / ADR-0021). The kit only
/// references definitions in the same pack; it never embeds executable mechanics or a
/// second copy of module parameters.
/// </summary>
public sealed record RoleKitDefinition(
    string RoleId,
    string ProducerId,
    string WorkbenchId,
    string OrderId);

/// <summary>Versioned content pack (v2 part 1: shapes/liquids, role cores, module definitions).</summary>
public sealed record CharacterContentPack(
    string PackId,
    string Version,
    ShapeCatalog Shapes,
    IReadOnlyList<RoleCoreDefinition> Roles,
    IReadOnlyList<ProducerModuleDefinition> Producers,
    IReadOnlyList<WorkbenchModuleDefinition> Workbenches,
    IReadOnlyList<OrderModuleDefinition> Orders,
    IReadOnlyList<WeaponCategoryDefinition> WeaponCategories,
    IReadOnlyList<WeaponDefinition> Weapons,
    IReadOnlyList<SkillDefinition> Skills,
    IReadOnlyList<RoleKitDefinition> RoleKits);

/// <summary>
/// Creates the default producer of a role. This is the only place where the role's single
/// shape/liquid constraint is bound (Q2); other producers/workbenches/orders never read it.
/// </summary>
public static class DefaultProducerFactory
{
    public static ProducerModuleDefinition FromRole(
        RoleCoreDefinition role,
        string definitionId,
        int intervalTicks,
        int amountPerCycle,
        int bufferCapacity)
    {
        ArgumentNullException.ThrowIfNull(role);
        return new ProducerModuleDefinition(
            definitionId,
            intervalTicks,
            ProducerOutputKind.Jar,
            amountPerCycle,
            bufferCapacity,
            role.Shape,
            role.Liquid);
    }
}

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
    int ResourceZoneInitialCapacity);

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

/// <summary>Versioned content pack (v2 part 1: shapes/liquids, role cores, module definitions).</summary>
public sealed record CharacterContentPack(
    string PackId,
    string Version,
    ShapeCatalog Shapes,
    IReadOnlyList<RoleCoreDefinition> Roles,
    IReadOnlyList<ProducerModuleDefinition> Producers,
    IReadOnlyList<WorkbenchModuleDefinition> Workbenches,
    IReadOnlyList<OrderModuleDefinition> Orders);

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

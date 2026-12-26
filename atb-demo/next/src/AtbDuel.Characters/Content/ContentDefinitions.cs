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
/// Damage channel vocabulary. Strike and Slash are the two physical channels consumed by the
/// physical armor pool; the five remaining channels reuse the jar shape ids (wood/fire/earth/
/// metal/water) as the provisional elemental set and are consumed by the magic armor pool.
/// Channel identities are stable data keys; names and eventual element semantics are content.
/// </summary>
public enum DamageChannel
{
    Strike = 0,
    Slash = 1,
    Wood = 2,
    Fire = 3,
    Earth = 4,
    Metal = 5,
    Water = 6,
}

public enum ArmorLayer
{
    Physical = 0,
    Magic = 1,
}

public enum WeaponAttackKind
{
    Physical = 0,
    Magic = 1,
}

public static class DamageChannelRules
{
    /// <summary>Resistance values are fixed-point basis points; 10000 = 1.00 (baseline k_c = 1).</summary>
    public const int ResistanceScale = 10000;
    public const int BaselineResistance = ResistanceScale;
    public const int MaxChannelCount = 7;

    public static ArmorLayer LayerOf(DamageChannel channel)
        => channel is DamageChannel.Strike or DamageChannel.Slash
            ? ArmorLayer.Physical
            : ArmorLayer.Magic;

    public static bool IsPhysical(DamageChannel channel) => LayerOf(channel) == ArmorLayer.Physical;

    /// <summary>Elemental channels are temporarily anchored to the jar shape catalog ids.</summary>
    public static ShapeId? ShapeOf(DamageChannel channel) => channel switch
    {
        DamageChannel.Wood => new ShapeId("wood"),
        DamageChannel.Fire => new ShapeId("fire"),
        DamageChannel.Earth => new ShapeId("earth"),
        DamageChannel.Metal => new ShapeId("metal"),
        DamageChannel.Water => new ShapeId("water"),
        _ => null,
    };

    public static bool TryFromShape(ShapeId shape, out DamageChannel channel)
    {
        switch (shape.Value)
        {
            case "wood": channel = DamageChannel.Wood; return true;
            case "fire": channel = DamageChannel.Fire; return true;
            case "earth": channel = DamageChannel.Earth; return true;
            case "metal": channel = DamageChannel.Metal; return true;
            case "water": channel = DamageChannel.Water; return true;
            default: channel = default; return false;
        }
    }

    public static IReadOnlyList<DamageChannel> All { get; } =
    [
        DamageChannel.Strike,
        DamageChannel.Slash,
        DamageChannel.Wood,
        DamageChannel.Fire,
        DamageChannel.Earth,
        DamageChannel.Metal,
        DamageChannel.Water,
    ];

    public static int IndexOf(DamageChannel channel) => (int)channel;
}

/// <summary>One channel contribution on a weapon's per-segment damage panel.</summary>
public sealed record WeaponDamageComponent(DamageChannel Channel, int Amount);

/// <summary>One additive resistance grant provided by an armor item, in basis points (1000 = +0.10).</summary>
public sealed record ChannelResistance(DamageChannel Channel, int BonusBasisPoints);

/// <summary>
/// Armor definition: supplies base physical/magic armor pools and per-channel k_c bonuses.
/// An armor item covers 1-3 channels of one layer only (physical or magic); the two layers
/// never mix on the same item.
/// </summary>
public sealed record ArmorDefinition(
    string Id,
    string Name,
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<ChannelResistance>? ChannelResistances = null,
    string? Note = null) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Armor;

    public string DefinitionId => Id;

    public int BonusBasisPointsFor(DamageChannel channel)
    {
        if (ChannelResistances is null)
        {
            return 0;
        }

        var total = 0;
        foreach (var entry in ChannelResistances)
        {
            if (entry.Channel == channel)
            {
                total += entry.BonusBasisPoints;
            }
        }

        return total;
    }
}

/// <summary>
/// Static weapon template. A weapon template carries only shared attributes; concrete owned
/// weapons are independent WeaponInstance individuals referencing this template. Weapons may
/// repeat both across a lineup and within one character's two weapon slots.
/// <para>
/// Normal-attack semantics: <see cref="TargetMode"/> selects the target set for a segment
/// (Single = the chosen target, Group = every legal enemy in range, Random = one random legal
/// enemy); <see cref="HitCount"/> is the number of segments each selected target receives.
/// Only Single-target weapons may have more than one segment; Group and Random weapons are
/// single-segment. Each segment's damage comes from <see cref="DamagePanel"/>: its components
/// sum to base damage B, are distributed by ratio r_c = amount_c / B, and scale with the
/// holder's physical or magic attack through the matching basis-point coefficient.
/// </para>
/// </summary>
public sealed record WeaponDefinition(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int Range,
    WeaponTargetMode TargetMode,
    int TickModifier,
    IReadOnlyList<WeaponDamageComponent>? DamagePanel = null,
    WeaponAttackKind AttackKind = WeaponAttackKind.Physical,
    int PhysicalCoefficientBasisPoints = 500,
    int MagicCoefficientBasisPoints = 0,
    string? Note = null,
    int SkillSlotCapacity = 1,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Weapon;

    public string DefinitionId => Id;

    /// <summary>Per-segment combo multipliers mu (basis points, 10000 = 1.00); null means all 1.00.</summary>
    public IReadOnlyList<int> SegmentMultipliers => SegmentMultipliersBasisPoints is { Count: > 0 }
        ? SegmentMultipliersBasisPoints
        : Enumerable.Repeat(10000, Math.Max(1, HitCount)).ToArray();

    /// <summary>Per-segment channel panel; null is normalised to an empty panel for validation.</summary>
    public IReadOnlyList<WeaponDamageComponent> Panel => DamagePanel ?? [];

    /// <summary>Base damage B per segment: sum of all channel panel amounts.</summary>
    public int BaseDamage
    {
        get
        {
            var total = 0;
            foreach (var component in Panel)
            {
                total += component.Amount;
            }

            return total;
        }
    }

    /// <summary>Compatibility summary used by projections and legacy display: per-segment base damage.</summary>
    public int DamagePerHit => BaseDamage;
}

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
    bool AllowSelf,
    IReadOnlyList<SkillEffectComponent>? Effects = null)
{
    /// <summary>
    /// Canonical effect list for this level. New content authors <see cref="Effects"/>; legacy
    /// single-value tiers normalize to one direct-HP component (damage positive, heal negative,
    /// no channel) so the kernel has a single Effect[] path.
    /// </summary>
    public IReadOnlyList<SkillEffectComponent> EffectiveEffects => Effects is { Count: > 0 }
        ? Effects
        : [new SkillEffectComponent(null, Effect == SkillEffect.Heal ? -Value : Value)];
}

/// <summary>
/// One unified effect entry: a signed amount (positive damage, negative heal). A null channel
/// is the direct-HP mode (true damage or healing); non-null channels pass through the matching
/// armor pool and k_c. This is the content-side counterpart of the settlement Effect[] model.
/// </summary>
public sealed record SkillEffectComponent(DamageChannel? Channel, int Amount);

/// <summary>
/// Shared skill template. Effects are defined as three explicit levels (Lv.1, Lv.2, Lv.3)
/// with strictly increasing Jar thresholds; a concrete SkillInstance owns its own order slots
/// and the delivered order's configured total Jar count selects the matching level.
/// <para>
/// <see cref="ExclusiveRoleIds"/> is the single ownership hook for role-exclusive character
/// skills: null or empty means a general skill installable by any role; a non-empty list names
/// the role templates that may install it (several roles may share one exclusive skill).
/// Only Character-kind skills may declare exclusive roles.
/// </para>
/// </summary>
public sealed record SkillDefinition(
    string Id,
    string Name,
    string Category,
    SkillKind Kind = SkillKind.Weapon,
    string? Note = null,
    IReadOnlyList<SkillPowerTierDefinition>? PowerTiers = null,
    IReadOnlyList<string>? ExclusiveRoleIds = null) : IConceptTemplate
{
    // SkillDefinition.Kind is the installation category (weapon/character), so the template
    // kind is implemented explicitly to keep the two vocabularies apart.
    ConceptKind IConceptTemplate.Kind => ConceptKind.Skill;

    public string DefinitionId => Id;
}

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
    LiquidKind Liquid) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Module;
}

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
    int StoredLiquidCount) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Module;
}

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
    IReadOnlyList<OrderRequirement> Requirements) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Module;
}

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
    string ReserveWeaponId,
    IReadOnlyList<string>? ArmorIds = null);

/// <summary>
/// Role template. Public battle-card attributes, optional embedded resource-world parameters,
/// and editor default loadout references. <see cref="World"/> is null when the role has no
/// resource system; absence is a legal role shape, not a missing field. It owns no character
/// instances, weapon instances, skills, order instances, module runtime state or resource stock.
/// </summary>
public sealed record RoleCoreDefinition(
    string Id,
    string Name,
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> WeaponCategories,
    RoleWorldConstructDefinition? World,
    string Persona,
    RoleConstructDefaults? Defaults = null,
    int SkillSlotCapacity = 1,
    int PhysicalAttack = 0,
    int MagicAttack = 0) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Character;

    public string DefinitionId => Id;

    public ShapeId? Shape => World?.Shape;

    public LiquidKind? Liquid => World?.Liquid;

    public int? ResourceZoneInitialCapacity => World?.ResourceZoneInitialCapacity;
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
    IReadOnlyList<OrderModuleDefinition>? OrderLibrary = null,
    IReadOnlyList<ArmorDefinition>? ArmorLibrary = null);

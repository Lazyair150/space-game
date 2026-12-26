using AtbDuel.Characters;

namespace AtbDuel.Characters;

/// <summary>
/// Editable intrinsic values owned by one character individual. These values are copied from
/// the selected RoleCoreDefinition at creation and never write back into the shared template.
/// </summary>
public sealed record CharacterInstanceProfile(
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> WeaponCategories,
    int SkillSlotCapacity,
    int PhysicalAttack,
    int MagicAttack,
    CharacterResourceProfile? ResourceWorld)
{
    public static CharacterInstanceProfile FromDefinition(RoleCoreDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new CharacterInstanceProfile(
            definition.MaxHp,
            definition.BaseTick,
            definition.WeaponCategories.ToArray(),
            definition.SkillSlotCapacity,
            definition.PhysicalAttack,
            definition.MagicAttack,
            definition.World is null
                ? null
                : new CharacterResourceProfile(
                    definition.World.Shape.Value,
                    definition.World.Liquid,
                    definition.World.ResourceZoneInitialCapacity));
    }

    public CharacterInstanceProfile Validate(
        RoleCoreDefinition definition,
        ShapeCatalog shapes,
        IReadOnlyCollection<string> weaponCategoryIds)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(weaponCategoryIds);
        if (MaxHp <= 0 || BaseTick <= 0 || PhysicalAttack < 0 || MagicAttack < 0 || SkillSlotCapacity < 0)
            throw new ArgumentException("Character instance attributes contain an invalid combat value.");
        if (WeaponCategories is null)
            throw new ArgumentException("Character instance weapon categories are required.");
        var categories = WeaponCategories
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (categories.Length != WeaponCategories.Count
            || categories.Any(category => !weaponCategoryIds.Contains(category, StringComparer.Ordinal)))
            throw new ArgumentException("Character instance references an unknown or duplicated weapon category.");
        if (ResourceWorld is not null)
        {
            if (definition.World is null)
                throw new ArgumentException("A role without a resource domain cannot enable one through its individual profile.");
            if (string.IsNullOrWhiteSpace(ResourceWorld.ShapeId)
                || !shapes.Contains(new ShapeId(ResourceWorld.ShapeId)))
                throw new ArgumentException("Character instance references an unknown resource JAR shape.");
            if (!Enum.IsDefined(ResourceWorld.Liquid) || ResourceWorld.Liquid == LiquidKind.Empty)
                throw new ArgumentException("Character resource liquid must be Yin or Yang.");
            if (ResourceWorld.ResourceZoneInitialCapacity < 0)
                throw new ArgumentException("Character resource-zone capacity cannot be negative.");
        }

        return this with { WeaponCategories = Array.AsReadOnly(categories) };
    }

    /// <summary>Creates the effective role value consumed by Authority without mutating the template.</summary>
    public RoleCoreDefinition ApplyTo(RoleCoreDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var world = ResourceWorld is null
            ? null
            : definition.World is null
                ? throw new InvalidOperationException("A role without a resource domain cannot enable one through its individual profile.")
                : definition.World with
                {
                    Shape = new ShapeId(ResourceWorld.ShapeId),
                    Liquid = ResourceWorld.Liquid,
                    ResourceZoneInitialCapacity = ResourceWorld.ResourceZoneInitialCapacity,
                };

        return definition with
        {
            MaxHp = MaxHp,
            BaseTick = BaseTick,
            WeaponCategories = WeaponCategories.ToArray(),
            SkillSlotCapacity = SkillSlotCapacity,
            PhysicalAttack = PhysicalAttack,
            MagicAttack = MagicAttack,
            World = world,
        };
    }
}

/// <summary>Per-character resource-domain configuration; shapes are JAR labels, not extra combat mechanics.</summary>
public sealed record CharacterResourceProfile(
    string ShapeId,
    LiquidKind Liquid,
    int ResourceZoneInitialCapacity);

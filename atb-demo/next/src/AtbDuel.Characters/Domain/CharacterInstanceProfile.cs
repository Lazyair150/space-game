using AtbDuel.Characters;

namespace AtbDuel.Characters;

/// <summary>
/// 由单个角色个体拥有的可编辑本体属性。这些值在创建时从
/// 选定的 RoleCoreDefinition 复制而来，后续编辑不会回写共享模板。
/// </summary>
public sealed record CharacterInstanceProfile(
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> WeaponCategories,
    int SkillSlotCapacity,
    int PhysicalAttack,
    int MagicAttack,
    CharacterResourceProfile? ResourceWorld,
    int PhysicalArmor = 0,
    int MagicArmor = 0,
    IReadOnlyList<int>? ChannelResistanceBasisPoints = null)
{
    public static CharacterInstanceProfile FromDefinition(RoleCoreDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new CharacterInstanceProfile(
            definition.MaxHp,
            definition.BaseTick,
            Array.AsReadOnly(definition.WeaponCategories.ToArray()),
            definition.SkillSlotCapacity,
            definition.PhysicalAttack,
            definition.MagicAttack,
            definition.World is null
                ? null
                : new CharacterResourceProfile(
                    definition.World.Shape.Value,
                    definition.World.Liquid,
                    definition.World.ResourceZoneInitialCapacity),
            definition.PhysicalArmor,
            definition.MagicArmor,
            definition.ChannelResistanceBasisPoints is null
                ? null
                : Array.AsReadOnly(definition.ChannelResistanceBasisPoints.ToArray()));
    }

    public CharacterInstanceProfile Validate(
        RoleCoreDefinition definition,
        ShapeCatalog shapes,
        IReadOnlyCollection<string> weaponCategoryIds)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(weaponCategoryIds);
        const int maxCombatInput = 1_000_000;
        if (MaxHp <= 0 || MaxHp > maxCombatInput || BaseTick <= 0
            || PhysicalAttack < 0 || PhysicalAttack > maxCombatInput
            || MagicAttack < 0 || MagicAttack > maxCombatInput
            || PhysicalArmor < 0 || PhysicalArmor > maxCombatInput
            || MagicArmor < 0 || MagicArmor > maxCombatInput
            || SkillSlotCapacity < 0)
            throw new ArgumentException($"Character instance combat values must be within the supported range (HP 1..{maxCombatInput}; attacks and armor 0..{maxCombatInput}).");
        if (ChannelResistanceBasisPoints is { } resistances
            && (resistances.Count != DamageChannelRules.MaxChannelCount || resistances.Any(value => value <= 0 || value > maxCombatInput)))
            throw new ArgumentException($"Character channel resistance values must contain one value between 1 and {maxCombatInput} for every damage channel.");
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
            if (ResourceWorld.JarStocks is { } jarStocks)
            {
                var seenStocks = new HashSet<(string ShapeId, LiquidKind Liquid)>();
                long totalJars = 0;
                foreach (var stock in jarStocks)
                {
                    if (stock is null
                        || string.IsNullOrWhiteSpace(stock.ShapeId)
                        || !shapes.Contains(new ShapeId(stock.ShapeId)))
                        throw new ArgumentException("Character JAR stock references an unknown shape.");
                    if (!Enum.IsDefined(stock.Liquid))
                        throw new ArgumentException("Character JAR stock liquid is invalid.");
                    if (stock.Count <= 0)
                        throw new ArgumentException("Character JAR stock counts must be positive; omit zero-count entries.");
                    if (!seenStocks.Add((stock.ShapeId, stock.Liquid)))
                        throw new ArgumentException("Character JAR stock entries must have unique shape/liquid pairs.");
                    totalJars += stock.Count;
                }
                if (totalJars > ResourceWorld.ResourceZoneInitialCapacity)
                    throw new ArgumentException("Initial JAR stock exceeds the character resource-zone capacity.");
            }
        }

        return this with
        {
            WeaponCategories = Array.AsReadOnly(categories),
            ChannelResistanceBasisPoints = ChannelResistanceBasisPoints is null
                ? null
                : Array.AsReadOnly(ChannelResistanceBasisPoints.ToArray()),
            ResourceWorld = ResourceWorld is null || ResourceWorld.JarStocks is null
                ? ResourceWorld
                : ResourceWorld with { JarStocks = Array.AsReadOnly(ResourceWorld.JarStocks.ToArray()) },
        };
    }

    /// <summary>生成供 Authority 使用的有效角色值，不修改共享模板。</summary>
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
            PhysicalArmor = PhysicalArmor,
            MagicArmor = MagicArmor,
            ChannelResistanceBasisPoints = ChannelResistanceBasisPoints?.ToArray(),
            World = world,
        };
    }
}

/// <summary>一条初始 JAR 库存记录。Count 表示指定形状和液性对应的实体 JAR 数量。</summary>
public sealed record CharacterJarStock(string ShapeId, LiquidKind Liquid, int Count);

/// <summary>
/// 按角色个体保存的资源域配置。ShapeId/Liquid 仍作为旧版
/// 转移主身份；JarStocks 独立描述混合初始库存。
/// </summary>
public sealed record CharacterResourceProfile(
    string ShapeId,
    LiquidKind Liquid,
    int ResourceZoneInitialCapacity,
    IReadOnlyList<CharacterJarStock>? JarStocks = null);

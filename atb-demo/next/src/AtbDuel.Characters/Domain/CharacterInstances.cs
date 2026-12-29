namespace AtbDuel.Characters;

/// <summary>
/// 一个玩家所拥有角色个体的稳定身份。它不同于所引用的共享
/// RoleCoreDefinition，也不同于 Authority 在单场战斗中使用的 UnitId。
/// </summary>
public readonly record struct CharacterInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Character;

    public override string ToString() => Value;
}

/// <summary>
/// 可持久化的角色个体：以唯一身份和显示名称引用共享角色模板。
/// 对局阵容槽位只引用该个体身份，不会因此创建新的角色个体。
/// </summary>
public sealed record CharacterInstance(
    CharacterInstanceId Id,
    string RoleDefinitionId,
    string Name,
    CharacterInstanceProfile? Profile = null)
{
    public CharacterInstance Validate()
    {
        if (string.IsNullOrWhiteSpace(Id.Value))
            throw new ArgumentException("Character instance identity is required.", nameof(Id));
        if (string.IsNullOrWhiteSpace(RoleDefinitionId))
            throw new ArgumentException("Character role definition identity is required.", nameof(RoleDefinitionId));
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 48)
            throw new ArgumentException("Character name must contain 1 to 48 characters.", nameof(Name));
        if (Profile is not { } profile)
            return this;

        // 个体自身验证负责结构完整性与战斗计算安全包络，不假定调用方经过上下文验证。
        // 模板引用、类别目录与 JAR 形状目录由 CharacterInstanceProfile.Validate 负责。
        const int maxCombatInput = 1_000_000;
        if (profile.MaxHp <= 0 || profile.MaxHp > maxCombatInput
            || profile.BaseTick <= 0 || profile.SkillSlotCapacity < 0
            || profile.PhysicalAttack < 0 || profile.PhysicalAttack > maxCombatInput
            || profile.MagicAttack < 0 || profile.MagicAttack > maxCombatInput
            || profile.PhysicalArmor < 0 || profile.PhysicalArmor > maxCombatInput
            || profile.MagicArmor < 0 || profile.MagicArmor > maxCombatInput)
            throw new ArgumentException(
                $"Character instance combat values must be within the supported range (HP 1..{maxCombatInput}; attacks and armor 0..{maxCombatInput}).",
                nameof(Profile));
        if (profile.WeaponCategories is null)
            throw new ArgumentException("Character instance weapon categories are required.", nameof(Profile));
        if (profile.WeaponCategories.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Character instance weapon categories must be non-empty.", nameof(Profile));
        if (profile.ChannelResistanceBasisPoints is { } resistances
            && (resistances.Count != DamageChannelRules.MaxChannelCount
                || resistances.Any(value => value <= 0 || value > maxCombatInput)))
            throw new ArgumentException("Character instance channel resistance profile is invalid.", nameof(Profile));
        if (profile.ResourceWorld is { } world)
        {
            if (world.ResourceZoneInitialCapacity < 0)
                throw new ArgumentException("Character resource-zone capacity cannot be negative.", nameof(Profile));
            if (world.JarStocks is { } jarStocks)
            {
                var seenStocks = new HashSet<(string ShapeId, LiquidKind Liquid)>();
                long totalJars = 0;
                foreach (var stock in jarStocks)
                {
                    if (stock is null
                        || string.IsNullOrWhiteSpace(stock.ShapeId)
                        || !Enum.IsDefined(stock.Liquid)
                        || stock.Count <= 0
                        || !seenStocks.Add((stock.ShapeId, stock.Liquid)))
                        throw new ArgumentException("Character instance JAR stock entries are invalid or duplicated.", nameof(Profile));
                    totalJars += stock.Count;
                }
                if (totalJars > world.ResourceZoneInitialCapacity)
                    throw new ArgumentException("Character instance initial JAR stock exceeds the resource-zone capacity.", nameof(Profile));
            }
        }

        // CharacterInstance is a persistence/domain boundary in its own right.
        // Do not assume callers have passed through the context-aware profile validator.
        var frozenProfile = profile with
        {
            WeaponCategories = Array.AsReadOnly(profile.WeaponCategories.ToArray()),
            ChannelResistanceBasisPoints = profile.ChannelResistanceBasisPoints is null
                ? null
                : Array.AsReadOnly(profile.ChannelResistanceBasisPoints.ToArray()),
            ResourceWorld = profile.ResourceWorld is null || profile.ResourceWorld.JarStocks is null
                ? profile.ResourceWorld
                : profile.ResourceWorld with
                {
                    JarStocks = Array.AsReadOnly(profile.ResourceWorld.JarStocks.ToArray()),
                },
        };
        return this with { Profile = frozenProfile };
    }
}

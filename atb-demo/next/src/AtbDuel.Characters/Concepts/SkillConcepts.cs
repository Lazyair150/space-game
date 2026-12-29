namespace AtbDuel.Characters;

/// <summary>一个具体技能个体的稳定身份，与其共享定义相互独立。</summary>
public readonly record struct SkillInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Skill;

    public override string ToString() => Value;
}

/// <summary>安装类别：技能个体只能安装在角色槽位或武器槽位中。</summary>
public enum SkillKind
{
    Weapon = 0,
    Character = 1,
}

/// <summary>
/// 一个由玩家配置的订单个体，存在于某个具体 SkillInstance 的订单槽位中。
/// 其资源需求由玩家自由配置；订单 JAR 总量决定
/// 订单交付时触发的技能效果等级。
/// </summary>
public sealed record SkillOrderInstance(
    string Id,
    IReadOnlyList<OrderRequirement> Requirements,
    bool Enabled = true)
{
    public long TotalJars => Requirements?.Sum(requirement => (long)requirement.Count) ?? 0;

    public SkillOrderInstance Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
            throw new ArgumentException("Order instance id is required.", nameof(Id));
        if (Requirements is null || Requirements.Count == 0)
            throw new ArgumentException($"Order instance '{Id}' requires at least one resource requirement.", nameof(Requirements));
        var seen = new HashSet<(ShapeId Shape, LiquidKind Liquid)>();
        foreach (var requirement in Requirements)
        {
            if (requirement is null)
                throw new ArgumentException($"Order instance '{Id}' contains a null requirement.", nameof(Requirements));
            if (requirement.Count <= 0)
                throw new ArgumentException($"Order instance '{Id}' requirement count must be positive.", nameof(Requirements));
            if (!seen.Add((requirement.Shape, requirement.Liquid)))
                throw new ArgumentException($"Order instance '{Id}' repeats the same shape/liquid requirement.", nameof(Requirements));
        }
        return this;
    }
}

/// <summary>
/// 一个归玩家所有的具体技能个体。技能定义提供 Lv.1/2/3 效果
/// 表；该个体拥有玩家配置的订单槽。运行时是否可用
/// 完全由其安装位置决定（角色槽位或当前武器槽位）。
/// </summary>
public sealed record SkillInstance(
    SkillInstanceId Id,
    string DefinitionId,
    SkillKind Kind,
    IReadOnlyList<SkillOrderInstance> Orders)
{
    public SkillInstance Validate()
    {
        if (string.IsNullOrWhiteSpace(Id.Value))
            throw new ArgumentException("Skill instance id is required.", nameof(Id));
        if (string.IsNullOrWhiteSpace(DefinitionId))
            throw new ArgumentException("Skill definition id is required.", nameof(DefinitionId));
        if (!Enum.IsDefined(Kind))
            throw new ArgumentOutOfRangeException(nameof(Kind), "Skill kind must be Character or Weapon.");
        ArgumentNullException.ThrowIfNull(Orders);

        var orderIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in Orders)
        {
            if (order is null)
                throw new ArgumentException($"Skill instance '{Id}' contains a null order instance.", nameof(Orders));
            order.Validate();
            if (!orderIds.Add(order.Id))
                throw new ArgumentException($"Skill instance '{Id}' declares duplicate order instance '{order.Id}'.", nameof(Orders));
        }

        return this;
    }

    public SkillOrderInstance? FindOrder(string orderId) =>
        Orders.FirstOrDefault(order => string.Equals(order.Id, orderId, StringComparison.Ordinal));

    public SkillInstance WithOrders(IReadOnlyList<SkillOrderInstance> orders) =>
        (this with { Orders = orders }).Validate();
}

/// <summary>
/// 一条技能安装装配关系：将一个具体技能个体安装到
/// 角色或武器宿主的指定槽位。成员是技能个体的身份句柄，绝不是
/// 其定义或订单槽位的副本。
/// </summary>
public sealed record SkillInstallation(string SlotId, SkillInstance Skill)
{
    public ConceptRef Member => ConceptRef.Of(Skill.Id, Skill.DefinitionId);

    public SkillInstallation Validate()
    {
        if (string.IsNullOrWhiteSpace(SlotId))
            throw new ArgumentException("Skill installation requires a slot id.", nameof(SlotId));
        if (Skill is null)
            throw new ArgumentException("Skill installation requires a skill individual.", nameof(Skill));
        Skill.Validate();
        return this;
    }
}

/// <summary>
/// 归玩家所有的具体技能个体库存。该技能库是席位技能的稳定身份
/// 注册表；安装操作改变技能的槽位位置（一个技能个体
/// 同时最多安装在一个槽位），绝不会复制该个体。
/// </summary>
public sealed class SkillLibrary
{
    private readonly IReadOnlyDictionary<SkillInstanceId, SkillInstance> _instances;

    public SkillLibrary(IEnumerable<SkillInstance>? instances = null)
    {
        var map = new Dictionary<SkillInstanceId, SkillInstance>();
        foreach (var raw in instances ?? [])
        {
            var instance = raw.Validate();
            if (!map.TryAdd(instance.Id, instance))
                throw new ArgumentException($"Duplicate skill instance id '{instance.Id}'.", nameof(instances));
        }
        _instances = map;
    }

    public IReadOnlyCollection<SkillInstance> Instances =>
        Array.AsReadOnly(_instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal).ToArray());

    public bool TryGet(SkillInstanceId id, out SkillInstance instance) =>
        _instances.TryGetValue(id, out instance!);

    public SkillLibrary Add(SkillInstance instance)
    {
        instance.Validate();
        if (_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Skill instance '{instance.Id}' already exists.");
        return new SkillLibrary(_instances.Values.Append(instance));
    }

    public SkillLibrary Remove(SkillInstanceId id)
    {
        if (!_instances.ContainsKey(id))
            return this;
        return new SkillLibrary(_instances.Values.Where(instance => instance.Id != id));
    }

    public SkillLibrary Replace(SkillInstance instance)
    {
        instance.Validate();
        if (!_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Skill instance '{instance.Id}' does not exist.");
        return new SkillLibrary(_instances.Values.Select(item => item.Id == instance.Id ? instance : item));
    }

    public bool Contains(SkillInstanceId id) => _instances.ContainsKey(id);
}

/// <summary>
/// 新技能模型的权威等级解析规则：技能必须明确定义 Lv.1、Lv.2
/// 和 Lv.3，且 JAR 总量阈值严格递增；订单交付时，
/// 触发该订单配置的 JAR 总量所满足的最高等级（大于等于阈值）。
/// </summary>
public static class SkillPowerTierResolver
{
    public static SkillPowerTierDefinition? ResolveForResourceDemand(
        SkillDefinition definition,
        IEnumerable<OrderRequirement> requirements)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        return ResolveForResourceDemand(definition, requirements.Sum(requirement => (long)requirement.Count));
    }

    public static SkillPowerTierDefinition? ResolveForResourceDemand(SkillDefinition definition, long totalJars)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (totalJars < 0)
            throw new ArgumentOutOfRangeException(nameof(totalJars));
        return definition.PowerTiers?
            .Where(tier => tier is not null && tier.MinimumTotalJars <= totalJars)
            .OrderBy(tier => tier!.Level)
            .LastOrDefault();
    }

    public static IReadOnlyList<string> Validate(SkillDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();
        var tiers = definition.PowerTiers;
        if (tiers is null || tiers.Count != 3)
        {
            errors.Add($"Skill '{definition.Id}' must define exactly three effect levels (Lv.1, Lv.2, Lv.3).");
            return errors;
        }

        var byLevel = new Dictionary<int, SkillPowerTierDefinition>();
        foreach (var tier in tiers)
        {
            if (tier is null)
            {
                errors.Add($"Skill '{definition.Id}' contains a null power tier.");
                continue;
            }
            if (tier.Level is < 1 or > 3)
            {
                errors.Add($"Skill '{definition.Id}' power tier level must be 1, 2 or 3.");
                continue;
            }
            if (!byLevel.TryAdd(tier.Level, tier))
            {
                errors.Add($"Skill '{definition.Id}' declares level {tier.Level} more than once.");
                continue;
            }
            if (tier.MinimumTotalJars <= 0)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} minimumTotalJars must be positive.");
            if (tier.Value <= 0)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} value must be positive.");
            if (tier.MaxTargets <= 0)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} maxTargets must be positive.");
            if (tier.Range <= 0)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} range must be positive.");
            if (!Enum.IsDefined(tier.Effect))
                errors.Add($"Skill '{definition.Id}' level {tier.Level} effect is invalid.");
            if (!Enum.IsDefined(tier.TargetSide))
                errors.Add($"Skill '{definition.Id}' level {tier.Level} targetSide is invalid.");
            if (!Enum.IsDefined(tier.TargetMode))
                errors.Add($"Skill '{definition.Id}' level {tier.Level} targetMode is invalid.");
            if (tier.PatternWidth <= 0)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} patternWidth must be positive.");
            if (tier.Affected is { } affected && !Enum.IsDefined(affected))
                errors.Add($"Skill '{definition.Id}' level {tier.Level} affected side is invalid.");
            var effectiveAffected = tier.EffectiveAffected;
            if (tier.Effect == SkillEffect.Damage
                && (effectiveAffected == PatternAffectedSide.Ally
                    || (tier.AllowSelf && effectiveAffected != PatternAffectedSide.Both)))
                errors.Add($"Skill '{definition.Id}' level {tier.Level} damage must affect enemies (or Both for friendly fire) and cannot allow self unless Both.");
            if (tier.Effect == SkillEffect.Heal && effectiveAffected != PatternAffectedSide.Ally)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} heal must affect allies.");
            if (tier.TargetMode == WeaponTargetMode.Single && tier.MaxTargets != 1)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} single-target mode requires maxTargets = 1.");
        }

        for (var level = 1; level <= 3; level++)
        {
            if (!byLevel.ContainsKey(level))
                errors.Add($"Skill '{definition.Id}' is missing effect level {level}.");
        }
        if (byLevel.TryGetValue(1, out var first) && byLevel.TryGetValue(2, out var second) && second.MinimumTotalJars <= first.MinimumTotalJars)
            errors.Add($"Skill '{definition.Id}' must require strictly more Jars for level 2 than level 1.");
        if (byLevel.TryGetValue(2, out var middle) && byLevel.TryGetValue(3, out var last) && last.MinimumTotalJars <= middle.MinimumTotalJars)
            errors.Add($"Skill '{definition.Id}' must require strictly more Jars for level 3 than level 2.");
        return errors;
    }
}

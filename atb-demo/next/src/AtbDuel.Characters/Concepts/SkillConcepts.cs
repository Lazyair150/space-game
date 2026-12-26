namespace AtbDuel.Characters;

/// <summary>Stable identity of one concrete owned skill, distinct from its shared definition.</summary>
public readonly record struct SkillInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Skill;

    public override string ToString() => Value;
}

/// <summary>Installation category: a skill instance belongs in either a character slot or a weapon slot.</summary>
public enum SkillKind
{
    Weapon = 0,
    Character = 1,
}

/// <summary>
/// One player-configured order instance living in a concrete SkillInstance's order slots.
/// Its requirements are freely configured by the player; its total Jar count selects the
/// skill's effect level when the order is delivered.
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
/// One concrete skill individual owned by a player. The definition supplies the Lv.1/2/3 effect
/// table; this instance owns the order slots the player configures. Availability at runtime is
/// determined solely by where the instance is installed (character slot or current weapon slot).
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
/// One skill installation composition relation: a concrete skill individual is installed into a
/// named slot on a character or weapon owner. The member is a handle to the individual, never a
/// copy of its definition or order slots.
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
/// Player-owned inventory of concrete skill individuals. The library is the stable identity
/// registry for a seat's skills; installation moves a skill's slot placement (one skill instance
/// can be installed in at most one slot at a time) and never clones the instance.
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
/// Authoritative level resolution for the new skill model: a skill defines exactly Lv.1, Lv.2
/// and Lv.3 with strictly increasing total-Jar thresholds; a delivered order triggers the
/// highest level whose threshold is met (>=) by that order's configured total Jar count.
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
            if (tier.Effect == SkillEffect.Damage && (tier.TargetSide != SkillTargetSide.Enemy || tier.AllowSelf))
                errors.Add($"Skill '{definition.Id}' level {tier.Level} damage must target enemies and cannot allow self.");
            if (tier.Effect == SkillEffect.Heal && tier.TargetSide != SkillTargetSide.Ally)
                errors.Add($"Skill '{definition.Id}' level {tier.Level} heal must target allies.");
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

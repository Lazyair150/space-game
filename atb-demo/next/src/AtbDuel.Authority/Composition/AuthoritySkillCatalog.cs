using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single translation point between skill/weapon content definitions and neutral Kernel
/// profiles. Skill levels are resolved exclusively from the delivered order's configured total
/// Jar count against the skill definition's Lv.1/2/3 thresholds.
/// </summary>
internal static class AuthoritySkillCatalog
{
    /// <summary>Stable module-definition key for one order instance owned by one skill instance.</summary>
    public static string OrderModuleKey(SkillInstanceId skillInstanceId, string orderInstanceId)
        => $"{skillInstanceId.Value}/order:{orderInstanceId}";

    public static IReadOnlyDictionary<string, SkillProfile> BuildKernelSkills(
        IReadOnlyDictionary<string, SkillInstance> instances,
        IReadOnlyDictionary<string, SkillDefinition> skills)
    {
        var byInstance = new Dictionary<string, SkillProfile>(StringComparer.Ordinal);
        foreach (var instance in instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal))
        {
            if (!skills.TryGetValue(instance.DefinitionId, out var skill))
                throw new ArgumentException($"Skill instance '{instance.Id}' references unknown definition '{instance.DefinitionId}'.", nameof(instances));

            var tier = skill.PowerTiers?.OrderBy(item => item.Level).FirstOrDefault()
                ?? throw new ArgumentException($"Skill definition '{skill.Id}' has no effect levels.", nameof(skills));

            var profile = new SkillProfile(
                CategoryId: skill.Category,
                TargetSide: tier.TargetSide switch
                {
                    SkillTargetSide.Enemy => TargetSide.Enemy,
                    SkillTargetSide.Ally => TargetSide.Ally,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), tier.TargetSide, "Unknown skill target side."),
                },
                Range: tier.Range,
                TargetMode: tier.TargetMode switch
                {
                    WeaponTargetMode.Single => TargetMode.Single,
                    WeaponTargetMode.Group => TargetMode.Group,
                    WeaponTargetMode.Random => TargetMode.Random,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), tier.TargetMode, "Unknown skill target mode."),
                },
                EffectKind: tier.Effect switch
                {
                    SkillEffect.Damage => EffectKind.Damage,
                    SkillEffect.Heal => EffectKind.Heal,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), tier.Effect, "Unknown skill effect."),
                },
                Value: tier.Value,
                MaxTargets: tier.MaxTargets,
                AllowSelf: tier.AllowSelf,
                SourceSkillId: skill.Id,
                DisplayName: skill.Name,
                SkillInstanceId: instance.Id.Value);

            if (!byInstance.TryAdd(instance.Id.Value, profile))
                throw new ArgumentException($"Duplicate skill instance id '{instance.Id}'.", nameof(instances));
        }

        return byInstance;
    }

    public static WeaponProfile? ToWeaponProfile(DuelWeaponDefinition? definition)
    {
        if (definition is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(definition.Id))
        {
            throw new ArgumentException("Weapon definition id is required.");
        }

        if (definition.Range < 0 || definition.HitCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(definition), "Weapon range/hit count is invalid.");
        }

        var mode = definition.AttackMode switch
        {
            DuelAttackMode.Single => TargetMode.Single,
            DuelAttackMode.Group => TargetMode.Group,
            DuelAttackMode.Random => TargetMode.Random,
            _ => throw new ArgumentOutOfRangeException(nameof(definition), "Unknown attack mode."),
        };
        return new WeaponProfile(
            definition.Id,
            definition.CategoryId ?? string.Empty,
            definition.TickModifier,
            mode,
            definition.HitCount,
            definition.DamagePerHit,
            definition.Range,
            []);
    }

    public static ProjectedWeapon ToProjectedWeapon(string id, DuelWeaponDefinition? definition)
    {
        var damage = definition?.DamagePerHit ?? 0;
        var hits = definition?.HitCount ?? 0;
        var range = definition?.Range ?? 0;
        var tick = definition?.TickModifier ?? 0;
        var category = definition?.CategoryId ?? string.Empty;
        var mode = definition?.AttackMode switch
        {
            DuelAttackMode.Group => ProjectedSkillTargetMode.Group,
            DuelAttackMode.Random => ProjectedSkillTargetMode.Random,
            _ => ProjectedSkillTargetMode.Single,
        };
        var maxTargets = mode == ProjectedSkillTargetMode.Single ? 1 : 0;
        return new ProjectedWeapon
        {
            Id = id,
            CategoryId = category,
            TickModifier = tick,
            DamagePerHit = damage,
            HitCount = hits,
            Range = range,
            TargetMode = mode,
            MaxTargets = maxTargets,
        };
    }

    /// <summary>
    /// Resolves a concrete (SkillInstance, order instance) pair carried by one order module in a
    /// character resource domain. The delivered order's configured total Jar count selects the
    /// highest skill level whose threshold is met; below Lv.1 the order cannot trigger the skill.
    /// </summary>
    public static OrderSkillSpec? ResolveOrderSkill(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<string, SkillInstance> instances,
        CharacterDomain domain,
        int orderModuleId,
        string? skillInstanceId,
        string? orderInstanceId)
    {
        ArgumentNullException.ThrowIfNull(domain);
        if (string.IsNullOrWhiteSpace(skillInstanceId) || string.IsNullOrWhiteSpace(orderInstanceId))
            return null;
        if (!instances.TryGetValue(skillInstanceId, out var instance)
            || instance.FindOrder(orderInstanceId) is not { } order
            || !skills.TryGetValue(instance.DefinitionId, out var skill))
            return null;

        var module = domain.Modules
            .OfType<OrderModuleInstance>()
            .FirstOrDefault(item => item.Id.Value == orderModuleId);
        if (module is null
            || !string.Equals(module.Definition.DefinitionId, OrderModuleKey(instance.Id, order.Id), StringComparison.Ordinal))
            return null;

        return ResolveOrderSkillSpec(skill, instance, order);
    }

    public static OrderSkillSpec? ResolveOrderSkillForModule(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<string, SkillInstance> instances,
        OrderModuleInstance module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var key = module.Definition.DefinitionId;
        foreach (var instance in instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal))
        {
            foreach (var order in instance.Orders)
            {
                if (!string.Equals(OrderModuleKey(instance.Id, order.Id), key, StringComparison.Ordinal))
                    continue;
                if (!skills.TryGetValue(instance.DefinitionId, out var skill))
                    return null;
                return ResolveOrderSkillSpec(skill, instance, order);
            }
        }
        return null;
    }

    private static OrderSkillSpec? ResolveOrderSkillSpec(
        SkillDefinition skill,
        SkillInstance instance,
        SkillOrderInstance order)
    {
        var tier = SkillPowerTierResolver.ResolveForResourceDemand(skill, order.TotalJars);
        if (tier is null)
            return null;

        var effectKind = tier.Effect switch
        {
            SkillEffect.Damage => EffectKind.Damage,
            SkillEffect.Heal => EffectKind.Heal,
            _ => throw new InvalidOperationException($"Unsupported skill effect '{tier.Effect}'."),
        };
        var targetSide = tier.TargetSide switch
        {
            SkillTargetSide.Enemy => TargetSide.Enemy,
            SkillTargetSide.Ally => TargetSide.Ally,
            _ => throw new InvalidOperationException($"Unsupported skill target side '{tier.TargetSide}'."),
        };
        var targetMode = tier.TargetMode switch
        {
            WeaponTargetMode.Single => TargetMode.Single,
            WeaponTargetMode.Group => TargetMode.Group,
            WeaponTargetMode.Random => TargetMode.Random,
            _ => throw new InvalidOperationException($"Unsupported skill target mode '{tier.TargetMode}'."),
        };
        return new OrderSkillSpec(
            skill.Id,
            effectKind,
            targetSide,
            targetMode,
            tier.Range,
            tier.Value,
            tier.MaxTargets,
            tier.AllowSelf,
            instance.Id.Value,
            order.Id)
        {
            DisplayName = skill.Name,
            Level = tier.Level,
        };
    }

    public static ProjectedOrderSkill? FindProjectedOrderSkill(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<string, SkillInstance> instances,
        CharacterDomain domain,
        ModuleInstanceId moduleId)
    {
        var module = domain.Modules.OfType<OrderModuleInstance>().FirstOrDefault(item => item.Id == moduleId);
        if (module is null) return null;
        var spec = ResolveOrderSkillForModule(skills, instances, module);
        return spec is null ? null : ToProjectedOrderSkill(spec);
    }

    public static ProjectedOrderSkill ToProjectedOrderSkill(OrderSkillSpec spec)
        => new()
        {
            SkillId = spec.SkillId,
            Name = spec.DisplayName ?? spec.SkillId,
            Level = spec.Level,
            Effect = spec.EffectKind switch
            {
                EffectKind.Damage => ProjectedSkillEffect.Damage,
                EffectKind.Heal => ProjectedSkillEffect.Heal,
                _ => throw new ArgumentOutOfRangeException(nameof(spec), spec.EffectKind, "Unsupported skill effect kind."),
            },
            TargetSide = spec.TargetSide == TargetSide.Ally ? ProjectedSkillTargetSide.Ally : ProjectedSkillTargetSide.Enemy,
            TargetMode = spec.TargetMode switch
            {
                TargetMode.Group => ProjectedSkillTargetMode.Group,
                TargetMode.Random => ProjectedSkillTargetMode.Random,
                _ => ProjectedSkillTargetMode.Single,
            },
            Range = spec.Range,
            Value = spec.Value,
            MaxTargets = spec.MaxTargets,
            AllowSelf = spec.AllowSelf,
        };

    public static ProjectedOrderSkill ToProjectedOrderSkill(SkillDefinition skill, SkillPowerTierDefinition tier)
        => new()
        {
            SkillId = skill.Id,
            Name = skill.Name,
            Level = tier.Level,
            Effect = tier.Effect switch
            {
                SkillEffect.Damage => ProjectedSkillEffect.Damage,
                SkillEffect.Heal => ProjectedSkillEffect.Heal,
                _ => throw new ArgumentOutOfRangeException(nameof(skill), tier.Effect, "Unsupported skill effect."),
            },
            TargetSide = tier.TargetSide == SkillTargetSide.Ally ? ProjectedSkillTargetSide.Ally : ProjectedSkillTargetSide.Enemy,
            TargetMode = tier.TargetMode switch
            {
                WeaponTargetMode.Group => ProjectedSkillTargetMode.Group,
                WeaponTargetMode.Random => ProjectedSkillTargetMode.Random,
                _ => ProjectedSkillTargetMode.Single,
            },
            Range = tier.Range,
            Value = tier.Value,
            MaxTargets = tier.MaxTargets,
            AllowSelf = tier.AllowSelf,
        };

    public static ProjectedOrderSkill? ToProjectedOrderSkill(SkillProfile profile)
    {
        if (profile.SourceSkillId is null || profile.DisplayName is null)
        {
            return null;
        }

        return new ProjectedOrderSkill
        {
            SkillId = profile.SourceSkillId,
            Name = profile.DisplayName,
            Level = 0,
            Effect = profile.EffectKind switch
            {
                EffectKind.Damage => ProjectedSkillEffect.Damage,
                EffectKind.Heal => ProjectedSkillEffect.Heal,
                _ => throw new ArgumentOutOfRangeException(nameof(profile), profile.EffectKind, "Unsupported skill effect kind."),
            },
            TargetSide = profile.TargetSide == TargetSide.Ally
                ? ProjectedSkillTargetSide.Ally
                : ProjectedSkillTargetSide.Enemy,
            TargetMode = profile.TargetMode switch
            {
                TargetMode.Group => ProjectedSkillTargetMode.Group,
                TargetMode.Random => ProjectedSkillTargetMode.Random,
                _ => ProjectedSkillTargetMode.Single,
            },
            Range = profile.Range,
            Value = profile.Value,
            MaxTargets = profile.MaxTargets,
            AllowSelf = profile.AllowSelf,
        };
    }

    public static AtbDuel.Kernel.OrderActionReadiness MapReadiness(Characters.OrderActionReadiness readiness) => readiness switch
    {
        Characters.OrderActionReadiness.Feasible => AtbDuel.Kernel.OrderActionReadiness.Feasible,
        Characters.OrderActionReadiness.SelectionRequired => AtbDuel.Kernel.OrderActionReadiness.SelectionRequired,
        Characters.OrderActionReadiness.NotFound => AtbDuel.Kernel.OrderActionReadiness.NotFound,
        Characters.OrderActionReadiness.Unavailable => AtbDuel.Kernel.OrderActionReadiness.Unavailable,
        Characters.OrderActionReadiness.Infeasible => AtbDuel.Kernel.OrderActionReadiness.Infeasible,
        Characters.OrderActionReadiness.ReadoutRequired => AtbDuel.Kernel.OrderActionReadiness.ReadoutRequired,
        Characters.OrderActionReadiness.ReadoutStale => AtbDuel.Kernel.OrderActionReadiness.ReadoutStale,
        _ => AtbDuel.Kernel.OrderActionReadiness.Unavailable,
    };
}

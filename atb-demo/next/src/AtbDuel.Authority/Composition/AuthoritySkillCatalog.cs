using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single translation point between content skill/weapon definitions and the neutral Kernel
/// profiles keyed by SkillInstanceId plus owner-visible projection metadata. No execution rule lives here: the Kernel
/// ActionPipeline remains the only legality and effect authority, and the content catalog
/// remains the only source of numeric values.
/// </summary>
internal static class AuthoritySkillCatalog
{
    /// <summary>
    /// Shared definitions are resolved into owner-scoped SkillProfiles keyed by SkillInstanceId.
    /// Weapon categories are descriptive metadata only and never select runtime skills.
    /// </summary>
    public static IReadOnlyDictionary<string, SkillProfile> BuildKernelSkills(
        IReadOnlyDictionary<string, SkillInstance> instances,
        IReadOnlyDictionary<string, SkillDefinition> skills)
    {
        var byInstance = new Dictionary<string, SkillProfile>(StringComparer.Ordinal);
        foreach (var instance in instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal))
        {
            if (!skills.TryGetValue(instance.DefinitionId, out var skill))
                throw new ArgumentException($"Skill instance '{instance.Id}' references unknown definition '{instance.DefinitionId}'.", nameof(instances));

            var profile = new SkillProfile(
                CategoryId: skill.Category,
                TargetSide: skill.TargetSide switch
                {
                    SkillTargetSide.Enemy => TargetSide.Enemy,
                    SkillTargetSide.Ally => TargetSide.Ally,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), skill.TargetSide, "Unknown skill target side."),
                },
                Range: skill.Range,
                TargetMode: skill.TargetMode switch
                {
                    WeaponTargetMode.Single => TargetMode.Single,
                    WeaponTargetMode.Group => TargetMode.Group,
                    WeaponTargetMode.Random => TargetMode.Random,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), skill.TargetMode, "Unknown skill target mode."),
                },
                EffectKind: skill.Effect switch
                {
                    SkillEffect.Damage => EffectKind.Damage,
                    SkillEffect.Heal => EffectKind.Heal,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), skill.Effect, "Unknown skill effect."),
                },
                Value: skill.Value,
                MaxTargets: skill.MaxTargets,
                AllowSelf: skill.AllowSelf,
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
            definition.DefaultSkillIds?.ToArray() ?? []);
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
        // DuelWeaponDefinition does not carry a target-count field for basic attacks: Single uses
        // one chosen target; Group/Random target all eligible opponents (see combat candidates).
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

    public static ProjectedOrderSkill? FindProjectedOrderSkill(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        CharacterDomain domain,
        ModuleInstanceId moduleId)
    {
        if (domain.Modules.FirstOrDefault(module => module.Id == moduleId) is not OrderModuleInstance order ||
            order.Definition.SkillId is not { } skillId ||
            !skills.TryGetValue(skillId, out var skill))
        {
            return null;
        }

        if (skill.PowerTiers is { Count: > 0 })
        {
            var tier = SkillPowerTierResolver.ResolveForResourceDemand(skill, order.Definition.Requirements);
            return tier is null ? null : ToProjectedOrderSkill(skill, tier.Difficulty);
        }

        return ToProjectedOrderSkill(skill);
    }

    public static OrderSkillSpec? ResolveOrderSkill(
        AuthoritySetup setup,
        IReadOnlyDictionary<string, SkillInstance> instances,
        CharacterDomain domain,
        int orderId,
        string? skillInstanceId = null,
        string? skillOrderPlanId = null)
        => ResolveOrderSkill(setup.Skills, instances, domain, orderId, skillInstanceId, skillOrderPlanId);

    public static OrderSkillSpec? ResolveOrderSkill(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<string, SkillInstance> instances,
        CharacterDomain domain,
        int orderId,
        string? skillInstanceId = null,
        string? skillOrderPlanId = null)
    {
        var definition = domain.FindExecutableOrderDefinition(new ModuleInstanceId(orderId));
        if (definition is null) return null;

        SkillDefinition skill;
        string resolvedInstanceId;
        string resolvedPlanId;
        SkillEffectProfileDefinition? planEffectProfile = null;
        if (!string.IsNullOrWhiteSpace(skillInstanceId) || !string.IsNullOrWhiteSpace(skillOrderPlanId))
        {
            if (string.IsNullOrWhiteSpace(skillInstanceId)
                || string.IsNullOrWhiteSpace(skillOrderPlanId)
                || !instances.TryGetValue(skillInstanceId, out var instance))
                return null;

            var characterId = domain.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // Public-library instances are not owned by a character or weapon. The Kernel's
            // current action source is derived from installed slot references, so it is the
            // authority for current-weapon availability; this resolver only checks definition
            // and order-plan binding. Legacy owner-scoped instances keep the migration guard.
            var belongsToDomain = instance.Owner.Kind == SkillOwnerKind.PublicLibrary
                || (instance.Owner.Kind == SkillOwnerKind.Character
                    ? string.Equals(instance.Owner.OwnerId, characterId, StringComparison.Ordinal)
                    : instance.Owner.OwnerId.StartsWith($"unit:{characterId}/weapon:", StringComparison.Ordinal));
            if (!belongsToDomain || !skills.TryGetValue(instance.DefinitionId, out skill!))
                return null;

            var plan = instance.FindPlan(skillOrderPlanId);
            if (plan is null
                || !string.Equals(plan.OrderDefinitionId, definition.DefinitionId, StringComparison.Ordinal))
                return null;

            resolvedInstanceId = instance.Id.Value;
            resolvedPlanId = plan.Id;
            planEffectProfile = plan.EffectProfile;
        }
        else
        {
            // Compatibility for old authored packs. New content must bind plans to SkillInstances.
            if (definition.SkillId is not { } legacySkillId || !skills.TryGetValue(legacySkillId, out skill!))
                return null;
            resolvedInstanceId = "legacy:" + legacySkillId;
            resolvedPlanId = "legacy:" + definition.DefinitionId + ":" + definition.Difficulty;
        }

        SkillPowerTierDefinition tier;
        if (skill.PowerTiers is { Count: > 0 })
        {
            var resourceTier = SkillPowerTierResolver.ResolveForResourceDemand(skill, definition.Requirements);
            // A plan selects an order, not a skill level. The delivered order's actual
            // Jar requirements are the only input to effect-level resolution.
            if (resourceTier is null)
                return null;
            tier = resourceTier;
        }
        else
        {
            // Legacy definitions without explicit tiers still use the same Jar-count rule:
            // one baseline level, requiring at least one Jar. Order difficulty is unrelated.
            var totalJars = definition.Requirements.Sum(requirement => (long)requirement.Count);
            if (totalJars < 1)
                return null;
            tier = new SkillPowerTierDefinition(0, skill.Value, skill.MaxTargets, MinimumTotalJars: 1, Level: 1);
        }

        var tierProfile = tier.EffectProfile;
        var effectProfile = planEffectProfile is null
            ? tierProfile
            : new SkillEffectProfileDefinition(
                planEffectProfile.EffectMultiplier ?? tierProfile?.EffectMultiplier,
                planEffectProfile.Value ?? tierProfile?.Value,
                planEffectProfile.Range ?? tierProfile?.Range,
                planEffectProfile.MaxTargets ?? tierProfile?.MaxTargets,
                planEffectProfile.Effect ?? tierProfile?.Effect,
                planEffectProfile.TargetSide ?? tierProfile?.TargetSide,
                planEffectProfile.TargetMode ?? tierProfile?.TargetMode,
                planEffectProfile.AllowSelf ?? tierProfile?.AllowSelf);
        var effect = effectProfile?.Effect ?? skill.Effect;
        var targetSide = effectProfile?.TargetSide ?? skill.TargetSide;
        var targetMode = effectProfile?.TargetMode ?? skill.TargetMode;
        var resolvedTier = tier with { EffectProfile = effectProfile };
        return new OrderSkillSpec(
            skill.Id,
            effect switch
            {
                SkillEffect.Damage => EffectKind.Damage,
                SkillEffect.Heal => EffectKind.Heal,
                _ => throw new InvalidOperationException($"Unsupported skill effect '{effect}'."),
            },
            targetSide switch
            {
                SkillTargetSide.Enemy => TargetSide.Enemy,
                SkillTargetSide.Ally => TargetSide.Ally,
                _ => throw new InvalidOperationException($"Unsupported skill target side '{targetSide}'."),
            },
            targetMode switch
            {
                WeaponTargetMode.Single => TargetMode.Single,
                WeaponTargetMode.Group => TargetMode.Group,
                WeaponTargetMode.Random => TargetMode.Random,
                _ => throw new InvalidOperationException($"Unsupported skill target mode '{targetMode}'."),
            },
            effectProfile?.Range ?? skill.Range,
            SkillPowerTierResolver.ResolveValue(skill, resolvedTier),
            effectProfile?.MaxTargets ?? tier.MaxTargets,
            effectProfile?.AllowSelf ?? skill.AllowSelf,
            resolvedInstanceId,
            resolvedPlanId)
        {
            DisplayName = skill.Name,
        };
    }

    public static ProjectedOrderSkill ToProjectedOrderSkill(OrderSkillSpec spec)
        => new()
        {
            SkillId = spec.SkillId,
            Name = spec.DisplayName ?? spec.SkillId,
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

    public static ProjectedOrderSkill ToProjectedOrderSkill(SkillDefinition skill, int? difficulty = null)
    {
        var tier = difficulty is int selectedDifficulty && skill.PowerTiers is { Count: > 0 }
            ? SkillPowerTierResolver.Resolve(skill, selectedDifficulty)
            : new SkillPowerTierDefinition(difficulty ?? 0, skill.Value, skill.MaxTargets);
        var profile = tier.EffectProfile;
        var effect = profile?.Effect ?? skill.Effect;
        var targetSide = profile?.TargetSide ?? skill.TargetSide;
        var targetMode = profile?.TargetMode ?? skill.TargetMode;
        return new ProjectedOrderSkill
        {
            SkillId = skill.Id,
            Name = skill.Name,
            Effect = effect switch
            {
                SkillEffect.Damage => ProjectedSkillEffect.Damage,
                SkillEffect.Heal => ProjectedSkillEffect.Heal,
                _ => throw new ArgumentOutOfRangeException(nameof(skill), effect, "Unsupported skill effect."),
            },
            TargetSide = targetSide == SkillTargetSide.Ally
                ? ProjectedSkillTargetSide.Ally
                : ProjectedSkillTargetSide.Enemy,
            TargetMode = targetMode switch
            {
                WeaponTargetMode.Group => ProjectedSkillTargetMode.Group,
                WeaponTargetMode.Random => ProjectedSkillTargetMode.Random,
                _ => ProjectedSkillTargetMode.Single,
            },
            Range = profile?.Range ?? skill.Range,
            Value = SkillPowerTierResolver.ResolveValue(skill, tier),
            MaxTargets = profile?.MaxTargets ?? tier.MaxTargets,
            AllowSelf = profile?.AllowSelf ?? skill.AllowSelf,
        };
    }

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

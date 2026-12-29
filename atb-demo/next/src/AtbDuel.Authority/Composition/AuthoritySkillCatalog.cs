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

    /// <summary>把内容层目标选取参数编译为内核统一原型实例。</summary>
    internal static TargetingPattern ToPattern(
        int range, int width, PatternAffectedSide affected, bool allowSelf,
        bool canSelectTargetsBehindUnits, bool requiresOccupant, bool centerAnchored = false)
        => new(
            range,
            width,
            affected switch
            {
                PatternAffectedSide.Enemy => AffectedSide.Enemy,
                PatternAffectedSide.Ally => AffectedSide.Ally,
                PatternAffectedSide.Both => AffectedSide.Both,
                _ => throw new ArgumentOutOfRangeException(nameof(affected), affected, "Unknown affected side."),
            },
            allowSelf,
            canSelectTargetsBehindUnits ? BlockerRule.None : BlockerRule.FirstEligible,
            requiresOccupant,
            centerAnchored || width > 1
                || affected == PatternAffectedSide.Both
                || !requiresOccupant
                ? PatternAnchorMode.Center
                : PatternAnchorMode.Free);

    internal static ProjectedPatternAffectedSide ToProjectedAffected(AffectedSide affected) => affected switch
    {
        AffectedSide.Enemy => ProjectedPatternAffectedSide.Enemy,
        AffectedSide.Ally => ProjectedPatternAffectedSide.Ally,
        AffectedSide.Both => ProjectedPatternAffectedSide.Both,
        _ => throw new ArgumentOutOfRangeException(nameof(affected), affected, "Unknown affected side."),
    };

    internal static ProjectedBlockerRule ToProjectedBlocker(BlockerRule blocker) => blocker switch
    {
        BlockerRule.None => ProjectedBlockerRule.None,
        BlockerRule.FirstEligible => ProjectedBlockerRule.FirstEligible,
        _ => throw new ArgumentOutOfRangeException(nameof(blocker), blocker, "Unknown blocker rule."),
    };

    public static CombatChannel ToKernelChannel(DamageChannel channel) => channel switch
    {
        DamageChannel.Strike => CombatChannel.Strike,
        DamageChannel.Slash => CombatChannel.Slash,
        DamageChannel.Wood => CombatChannel.Wood,
        DamageChannel.Fire => CombatChannel.Fire,
        DamageChannel.Earth => CombatChannel.Earth,
        DamageChannel.Metal => CombatChannel.Metal,
        DamageChannel.Water => CombatChannel.Water,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unsupported damage channel."),
    };

    public static ProjectedDamageChannel ToProjectedChannel(DamageChannel channel) => channel switch
    {
        DamageChannel.Strike => ProjectedDamageChannel.Strike,
        DamageChannel.Slash => ProjectedDamageChannel.Slash,
        DamageChannel.Wood => ProjectedDamageChannel.Wood,
        DamageChannel.Fire => ProjectedDamageChannel.Fire,
        DamageChannel.Earth => ProjectedDamageChannel.Earth,
        DamageChannel.Metal => ProjectedDamageChannel.Metal,
        DamageChannel.Water => ProjectedDamageChannel.Water,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unsupported damage channel."),
    };

    public static ProjectedDamageChannel ToProjectedChannel(CombatChannel channel) => channel switch
    {
        CombatChannel.Strike => ProjectedDamageChannel.Strike,
        CombatChannel.Slash => ProjectedDamageChannel.Slash,
        CombatChannel.Wood => ProjectedDamageChannel.Wood,
        CombatChannel.Fire => ProjectedDamageChannel.Fire,
        CombatChannel.Earth => ProjectedDamageChannel.Earth,
        CombatChannel.Metal => ProjectedDamageChannel.Metal,
        CombatChannel.Water => ProjectedDamageChannel.Water,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unsupported damage channel."),
    };

    public static IReadOnlyList<SkillEffectSpec> ToKernelEffects(SkillPowerTierDefinition tier)
        => tier.EffectiveEffects
            .Select(component => new SkillEffectSpec(
                component.Channel is DamageChannel channel ? ToKernelChannel(channel) : null,
                component.Amount))
            .ToArray();

    public static IReadOnlyList<ProjectedSkillEffectComponent> ToProjectedEffects(SkillPowerTierDefinition tier)
        => tier.EffectiveEffects
            .Select(component => new ProjectedSkillEffectComponent(
                component.Channel is DamageChannel channel ? ToProjectedChannel(channel) : null,
                component.Amount))
            .ToArray();

    public static AttackDamageProfile? ToKernelAttackDamageProfile(SkillPowerTierDefinition tier)
    {
        if (tier.AttackKind is not SkillAttackKind attackKind)
            return null;
        return new AttackDamageProfile(
            tier.EffectiveEffects.Select(component => new WeaponPanelComponent(
                ToKernelChannel(component.Channel
                    ?? throw new InvalidOperationException("An attribute-scaled skill panel requires explicit damage channels.")),
                component.Amount)).ToArray(),
            attackKind.ToString() switch
            {
                "Magic" => CombatWeaponKind.Magic,
                "Physical" => CombatWeaponKind.Physical,
                _ => throw new ArgumentOutOfRangeException(nameof(tier), attackKind, "Unsupported skill attack kind."),
            },
            tier.AttributeCoefficientBasisPoints);
    }

    public static IReadOnlyDictionary<SkillInstanceId, SkillProfile> BuildKernelSkills(
        SkillLibrary inventory,
        IReadOnlyDictionary<string, SkillDefinition> skills)
    {
        var byInstance = new Dictionary<SkillInstanceId, SkillProfile>();
        foreach (var instance in inventory.Instances)
        {
            if (!skills.TryGetValue(instance.DefinitionId, out var skill))
                throw new ArgumentException($"Skill instance '{instance.Id}' references unknown definition '{instance.DefinitionId}'.", nameof(skills));

            var skillErrors = ContentValidation.Validate(skill);
            if (skillErrors.Count > 0)
                throw new ArgumentException($"Skill definition '{skill.Id}' failed content validation: " + string.Join("; ", skillErrors.Select(error => $"{error.Code} at {error.Path}")), nameof(skills));

            var tier = skill.PowerTiers!.OrderBy(item => item.Level).First();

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
                SkillInstanceId: instance.Id.Value)
            {
                Effects = ToKernelEffects(tier),
                AttackDamageProfile = ToKernelAttackDamageProfile(tier),
                HitCount = tier.HitCount,
                SegmentMultipliersBasisPoints = tier.SegmentMultipliersBasisPoints?.ToArray(),
                CanSelectTargetsBehindUnits = tier.CanSelectTargetsBehindUnits,
                Pattern = ToPattern(
                    tier.Range, tier.PatternWidth, tier.EffectiveAffected, tier.AllowSelf,
                    tier.CanSelectTargetsBehindUnits, tier.RequiresOccupant, tier.CenterAnchored),
                AttributeGrade = tier.AttributeGrade?.ToString(),
            };

            if (!byInstance.TryAdd(instance.Id, profile))
                throw new ArgumentException($"Duplicate skill instance id '{instance.Id}'.", nameof(inventory));
        }

        return byInstance;
    }

    /// <summary>
    /// Resolves a concrete (SkillInstance, order instance) pair carried by one order module in a
    /// character resource domain. The delivered order's configured total Jar count selects the
    /// highest skill level whose threshold is met; below Lv.1 the order cannot trigger the skill.
    /// </summary>
    public static OrderSkillSpec? ResolveOrderSkill(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<SkillInstanceId, SkillInstance> instances,
        CharacterDomain domain,
        int orderModuleId,
        string? skillInstanceId,
        string? orderInstanceId)
    {
        ArgumentNullException.ThrowIfNull(domain);
        if (string.IsNullOrWhiteSpace(skillInstanceId) || string.IsNullOrWhiteSpace(orderInstanceId))
            return null;
        if (!instances.TryGetValue(new SkillInstanceId(skillInstanceId), out var instance)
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
        IReadOnlyDictionary<SkillInstanceId, SkillInstance> instances,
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
            Effects = ToKernelEffects(tier),
            AttackDamageProfile = ToKernelAttackDamageProfile(tier),
            HitCount = tier.HitCount,
            SegmentMultipliersBasisPoints = tier.SegmentMultipliersBasisPoints?.ToArray(),
            CanSelectTargetsBehindUnits = tier.CanSelectTargetsBehindUnits,
            Pattern = ToPattern(
                tier.Range, tier.PatternWidth, tier.EffectiveAffected, tier.AllowSelf,
                tier.CanSelectTargetsBehindUnits, tier.RequiresOccupant, tier.CenterAnchored),
            AttributeGrade = tier.AttributeGrade?.ToString(),
        };
    }

    public static ProjectedOrderSkill? FindProjectedOrderSkill(
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<SkillInstanceId, SkillInstance> instances,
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
            Effects = spec.Effects?.Select(effect => new ProjectedSkillEffectComponent(
                effect.Channel is CombatChannel channel ? (ProjectedDamageChannel)(int)channel : null,
                effect.Amount)).ToArray() ?? [],
            AttackKind = spec.AttackDamageProfile?.AttackKind.ToString(),
            AttributeCoefficientBasisPoints = spec.AttackDamageProfile?.AttributeCoefficientBasisPoints ?? 0,
            HitCount = spec.HitCount,
            SegmentMultipliersBasisPoints = spec.SegmentMultipliersBasisPoints?.ToArray(),
            CanSelectTargetsBehindUnits = spec.CanSelectTargetsBehindUnits,
            PatternWidth = spec.Targeting.Width,
            Affected = ToProjectedAffected(spec.Targeting.Affected),
            RequiresOccupant = spec.Targeting.RequiresOccupant,
            Blocker = ToProjectedBlocker(spec.Targeting.Blocker),
            CenterAnchored = spec.Targeting.IsCenterAnchored,
            AttributeGrade = spec.AttributeGrade,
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
            Effects = ToProjectedEffects(tier),
            AttackKind = tier.AttackKind?.ToString(),
            AttributeCoefficientBasisPoints = tier.AttributeCoefficientBasisPoints,
            HitCount = tier.HitCount,
            SegmentMultipliersBasisPoints = tier.SegmentMultipliersBasisPoints?.ToArray(),
            CanSelectTargetsBehindUnits = tier.CanSelectTargetsBehindUnits,
            PatternWidth = tier.PatternWidth,
            Affected = ToProjectedAffected(tier.EffectiveAffected switch
            {
                PatternAffectedSide.Enemy => AffectedSide.Enemy,
                PatternAffectedSide.Ally => AffectedSide.Ally,
                PatternAffectedSide.Both => AffectedSide.Both,
                _ => throw new ArgumentOutOfRangeException(nameof(tier)),
            }),
            RequiresOccupant = tier.RequiresOccupant,
            Blocker = ToProjectedBlocker(tier.CanSelectTargetsBehindUnits ? BlockerRule.None : BlockerRule.FirstEligible),
            CenterAnchored = tier.EffectiveCenterAnchored,
            AttributeGrade = tier.AttributeGrade?.ToString(),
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
            Effects = profile.EffectiveEffects.Select(effect => new ProjectedSkillEffectComponent(
                effect.Channel is CombatChannel channel ? (ProjectedDamageChannel)(int)channel : null,
                effect.Amount)).ToArray(),
            AttackKind = profile.AttackDamageProfile?.AttackKind.ToString(),
            AttributeCoefficientBasisPoints = profile.AttackDamageProfile?.AttributeCoefficientBasisPoints ?? 0,
            HitCount = profile.HitCount,
            SegmentMultipliersBasisPoints = profile.SegmentMultipliersBasisPoints?.ToArray(),
            CanSelectTargetsBehindUnits = profile.CanSelectTargetsBehindUnits,
            PatternWidth = profile.Targeting.Width,
            Affected = ToProjectedAffected(profile.Targeting.Affected),
            RequiresOccupant = profile.Targeting.RequiresOccupant,
            Blocker = ToProjectedBlocker(profile.Targeting.Blocker),
            CenterAnchored = profile.Targeting.IsCenterAnchored,
            AttributeGrade = profile.AttributeGrade,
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

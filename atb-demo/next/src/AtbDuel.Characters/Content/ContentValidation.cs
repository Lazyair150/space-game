namespace AtbDuel.Characters;

public sealed record ContentError(string Code, string Path, string Message);

/// <summary>确定性内容校验（错误代码稳定，不依赖墙上时钟或区域性）。</summary>
public static class ContentValidation
{
    // Conservative input envelope for the fixed-point damage pipeline; not balance data.
    private const int MaxCombatInput = 1_000_000;
    private const int MaxHitCount = 64;

    public static IReadOnlyList<ContentError> Validate(RoleCoreDefinition role, ShapeCatalog shapes)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(shapes);
        var errors = ValidateRoleIntrinsic(role, shapes);
        if (role.World is null)
        {
            return errors;
        }

        var worldPath = "role.world";
        if (role.World.Producer is null)
        {
            errors.Add(new("role.world.producer.missing", worldPath + ".producer", "Role world producer definition is required."));
        }
        else
        {
            errors.AddRange(Prefix(Validate(role.World.Producer, shapes), worldPath + ".producer", "producer"));
        }

        if (role.World.Workbench is null)
        {
            errors.Add(new("role.world.workbench.missing", worldPath + ".workbench", "Role world workbench definition is required."));
        }
        else
        {
            errors.AddRange(Prefix(Validate(role.World.Workbench, shapes), worldPath + ".workbench", "workbench"));
        }

        return errors;
    }

    /// <summary>
    /// 校验身份、属性，以及角色的阴阳与形状轴。共享模块
    /// 在模块库中只校验一次，不会因多个角色将其作为默认值引用而重复校验。
    /// </summary>
    private static List<ContentError> ValidateRoleIntrinsic(RoleCoreDefinition role, ShapeCatalog shapes)
    {
        var errors = new List<ContentError>();
        var path = "role";
        if (string.IsNullOrWhiteSpace(role.Id)) errors.Add(new("role.id.empty", path + ".id", "Role id is required."));
        if (string.IsNullOrWhiteSpace(role.Name)) errors.Add(new("role.name.empty", path + ".name", "Role name is required."));
        if (string.IsNullOrWhiteSpace(role.Persona)) errors.Add(new("role.persona.empty", path + ".persona", "Role persona is required."));
        if (role.MaxHp <= 0) errors.Add(new("role.hp.invalid", path + ".maxHp", "MaxHp must be positive."));
        if (role.MaxHp > MaxCombatInput) errors.Add(new("role.hp.tooLarge", path + ".maxHp", $"MaxHp must not exceed {MaxCombatInput}."));
        if (role.BaseTick <= 0) errors.Add(new("role.tick.invalid", path + ".baseTick", "BaseTick must be positive."));
        if (role.SkillSlotCapacity < 0) errors.Add(new("role.skillSlots.capacity.invalid", path + ".skillSlotCapacity", "Role skill slot capacity cannot be negative."));
        if (role.PhysicalAttack < 0) errors.Add(new("role.physicalAttack.invalid", path + ".physicalAttack", "Physical attack baseline cannot be negative."));
        if (role.PhysicalAttack > MaxCombatInput) errors.Add(new("role.physicalAttack.tooLarge", path + ".physicalAttack", $"Physical attack baseline must not exceed {MaxCombatInput}."));
        if (role.MagicAttack < 0) errors.Add(new("role.magicAttack.invalid", path + ".magicAttack", "Magic attack baseline cannot be negative."));
        if (role.MagicAttack > MaxCombatInput) errors.Add(new("role.magicAttack.tooLarge", path + ".magicAttack", $"Magic attack baseline must not exceed {MaxCombatInput}."));
        if (role.PhysicalArmor < 0) errors.Add(new("role.physicalArmor.invalid", path + ".physicalArmor", "Physical armor baseline cannot be negative."));
        if (role.PhysicalArmor > MaxCombatInput) errors.Add(new("role.physicalArmor.tooLarge", path + ".physicalArmor", $"Physical armor baseline must not exceed {MaxCombatInput}."));
        if (role.MagicArmor < 0) errors.Add(new("role.magicArmor.invalid", path + ".magicArmor", "Magic armor baseline cannot be negative."));
        if (role.MagicArmor > MaxCombatInput) errors.Add(new("role.magicArmor.tooLarge", path + ".magicArmor", $"Magic armor baseline must not exceed {MaxCombatInput}."));
        if (role.ChannelResistanceBasisPoints is { } channelResistance)
        {
            if (channelResistance.Count != DamageChannelRules.MaxChannelCount)
                errors.Add(new("role.channelResistance.count", path + ".channelResistanceBasisPoints", "Role channel resistance must provide one value for every damage channel."));
            if (channelResistance.Any(value => value <= 0))
                errors.Add(new("role.channelResistance.invalid", path + ".channelResistanceBasisPoints", "Role channel resistance values must be positive."));
            if (channelResistance.Any(value => value > MaxCombatInput))
                errors.Add(new("role.channelResistance.tooLarge", path + ".channelResistanceBasisPoints", $"Role channel resistance values must not exceed {MaxCombatInput}."));
        }

        if (role.WeaponCategories is null || role.WeaponCategories.Count == 0)
        {
            errors.Add(new("role.weaponCategories.empty", path + ".weaponCategories", "At least one available weapon category is required."));
        }
        else
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < role.WeaponCategories.Count; i++)
            {
                var category = role.WeaponCategories[i];
                if (string.IsNullOrWhiteSpace(category) || !seen.Add(category))
                {
                    errors.Add(new("role.weaponCategory.invalid", $"{path}.weaponCategories[{i}]", "Weapon category must be non-empty and unique."));
                }
            }
        }

        if (role.World is null)
        {
            // 角色可以完全不启用资源系统：缺席是合法角色形态，不是字段缺失。
            return errors;
        }

        var world = role.World;
        var worldPath = path + ".world";
        if (world.ResourceZoneInitialCapacity <= 0)
        {
            errors.Add(new("role.capacity.invalid", worldPath + ".resourceZoneInitialCapacity", "Resource zone initial capacity must be positive."));
        }
        if (!shapes.Contains(world.Shape))
        {
            errors.Add(new("role.shape.unknown", worldPath + ".shape", "Role shape is not registered in the shape catalog."));
        }
        if (!LiquidSemantics.IsRoleLiquid(world.Liquid))
        {
            errors.Add(new("role.liquid.invalid", worldPath + ".liquid", "Role liquid must be Yin or Yang."));
        }
        return errors;
    }

    private static IReadOnlyList<ContentError> ValidateLibraryRole(
        RoleCoreDefinition role,
        ShapeCatalog shapes,
        IReadOnlySet<string> weaponCategories)
    {
        var errors = ValidateRoleIntrinsic(role, shapes);
        if (role.WeaponCategories is not null)
        {
            for (var i = 0; i < role.WeaponCategories.Count; i++)
            {
                var category = role.WeaponCategories[i];
                if (!string.IsNullOrWhiteSpace(category) && !weaponCategories.Contains(category))
                {
                    errors.Add(new("role.weaponCategory.unknown", $"role.weaponCategories[{i}]", $"Weapon category '{category}' is not declared in weaponCategories."));
                }
            }
        }
        return errors;
    }

    /// <summary>根据已声明目录校验角色及其武器类别引用。</summary>
    public static IReadOnlyList<ContentError> Validate(
        RoleCoreDefinition role,
        ShapeCatalog shapes,
        IReadOnlySet<string> weaponCategories)
    {
        ArgumentNullException.ThrowIfNull(weaponCategories);
        var errors = Validate(role, shapes).ToList();
        if (role.WeaponCategories is null)
        {
            return errors;
        }

        for (var i = 0; i < role.WeaponCategories.Count; i++)
        {
            var category = role.WeaponCategories[i];
            if (!string.IsNullOrWhiteSpace(category) && !weaponCategories.Contains(category))
            {
                errors.Add(new("role.weaponCategory.unknown", $"role.weaponCategories[{i}]", $"Weapon category '{category}' is not declared in weaponCategories."));
            }
        }

        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(WeaponCategoryDefinition category)
    {
        ArgumentNullException.ThrowIfNull(category);
        var errors = new List<ContentError>();
        if (string.IsNullOrWhiteSpace(category.Id))
        {
            errors.Add(new("weaponCategory.id.empty", "weaponCategory.id", "Weapon category id is required."));
        }

        if (string.IsNullOrWhiteSpace(category.Name))
        {
            errors.Add(new("weaponCategory.name.empty", "weaponCategory.name", "Weapon category name is required."));
        }
        if (category.DefaultHitCount is int hitCount && hitCount <= 0)
            errors.Add(new("weaponCategory.defaultHitCount.invalid", "weaponCategory.defaultHitCount", "Default hit count must be positive."));
        if (category.DefaultHitCount is int boundedHitCount && boundedHitCount > MaxHitCount)
            errors.Add(new("weaponCategory.defaultHitCount.tooLarge", "weaponCategory.defaultHitCount", $"Default hit count must not exceed {MaxHitCount}."));
        if (category.DefaultSegmentMultipliersBasisPoints is { } multipliers)
        {
            if (multipliers.Count == 0 || multipliers.Any(value => value <= 0))
                errors.Add(new("weaponCategory.defaultSegmentMultipliers.invalid", "weaponCategory.defaultSegmentMultipliersBasisPoints", "Default segment multipliers must be a non-empty list of positive values."));
            if (category.DefaultHitCount is int defaultCount && multipliers.Count != defaultCount)
                errors.Add(new("weaponCategory.defaultSegmentMultipliers.count", "weaponCategory.defaultSegmentMultipliersBasisPoints", "Default segment multiplier count must match the category default hit count."));
            if (multipliers.Any(value => value > MaxCombatInput))
                errors.Add(new("weaponCategory.defaultSegmentMultipliers.tooLarge", "weaponCategory.defaultSegmentMultipliersBasisPoints", $"Default segment multipliers must not exceed {MaxCombatInput}."));
        }

        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(WeaponDefinition weapon)
    {
        ArgumentNullException.ThrowIfNull(weapon);
        var errors = new List<ContentError>();
        var path = "weapon";
        if (string.IsNullOrWhiteSpace(weapon.Id)) errors.Add(new("weapon.id.empty", path + ".id", "Weapon id is required."));
        if (string.IsNullOrWhiteSpace(weapon.Name)) errors.Add(new("weapon.name.empty", path + ".name", "Weapon name is required."));
        if (string.IsNullOrWhiteSpace(weapon.Category)) errors.Add(new("weapon.category.empty", path + ".category", "Weapon category is required."));
        if (weapon.HitCount <= 0) errors.Add(new("weapon.hitCount.invalid", path + ".hitCount", "HitCount must be positive."));
        if (weapon.HitCount > MaxHitCount) errors.Add(new("weapon.hitCount.tooLarge", path + ".hitCount", $"HitCount must not exceed {MaxHitCount}."));
        if (weapon.Range <= 0) errors.Add(new("weapon.range.invalid", path + ".range", "Weapon range must be positive."));
        if (!Enum.IsDefined(weapon.TargetMode))
        {
            errors.Add(new("weapon.targetMode.invalid", path + ".targetMode", "Weapon targetMode is invalid."));
        }
        if (!Enum.IsDefined(weapon.AttackKind))
        {
            errors.Add(new("weapon.attackKind.invalid", path + ".attackKind", "Weapon attackKind is invalid."));
        }
        if (weapon.PatternWidth <= 0)
            errors.Add(new("weapon.patternWidth.invalid", path + ".patternWidth", "Weapon attack pattern width must be positive."));
        if (weapon.PatternWidth > MaxHitCount)
            errors.Add(new("weapon.patternWidth.tooLarge", path + ".patternWidth", "Weapon attack pattern width exceeds the supported bound."));
        if (weapon.Affected is { } affected && !Enum.IsDefined(affected))
            errors.Add(new("weapon.affected.invalid", path + ".affected", "Weapon affected side is invalid."));
        if (!weapon.RequiresOccupant && weapon.TargetMode == WeaponTargetMode.Single)
            errors.Add(new("weapon.pattern.single.requiresOccupant", path + ".requiresOccupant",
                "A single-target weapon pattern requires an occupant; only Group/Random patterns may be cast on empty cells."));
        if (weapon.PhysicalCoefficientBasisPoints < 0)
            errors.Add(new("weapon.coefficient.invalid", path + ".physicalCoefficientBasisPoints", "Weapon physical coefficient cannot be negative."));
        if (weapon.PhysicalCoefficientBasisPoints > MaxCombatInput)
            errors.Add(new("weapon.coefficient.tooLarge", path + ".physicalCoefficientBasisPoints", $"Weapon coefficient must not exceed {MaxCombatInput}."));
        if (weapon.MagicCoefficientBasisPoints < 0)
            errors.Add(new("weapon.coefficient.invalid", path + ".magicCoefficientBasisPoints", "Weapon magic coefficient cannot be negative."));
        if (weapon.MagicCoefficientBasisPoints > MaxCombatInput)
            errors.Add(new("weapon.coefficient.tooLarge", path + ".magicCoefficientBasisPoints", $"Weapon coefficient must not exceed {MaxCombatInput}."));
        var panel = weapon.Panel;
        if (panel.Count == 0)
        {
            errors.Add(new("weapon.damagePanel.empty", path + ".damagePanel", "A weapon requires at least one damage panel component."));
        }
        else if (panel.Count > DamageChannelRules.MaxChannelCount)
        {
            errors.Add(new("weapon.damagePanel.count", path + ".damagePanel",
                $"A weapon panel may contain at most {DamageChannelRules.MaxChannelCount} distinct channels."));
        }
        if (panel.Count > 0)
        {
            var seenChannels = new HashSet<DamageChannel>();
            var hasPhysical = false;
            var hasElemental = false;
            foreach (var component in panel)
            {
                if (component is null)
                {
                    errors.Add(new("weapon.damagePanel.component.missing", path + ".damagePanel", "Weapon damage panel component must not be null."));
                    continue;
                }
                if (!Enum.IsDefined(component.Channel))
                    errors.Add(new("weapon.damagePanel.channel.invalid", path + ".damagePanel", "Weapon damage channel is invalid."));
                if (component.Amount <= 0)
                    errors.Add(new("weapon.damagePanel.amount.invalid", path + ".damagePanel", "Weapon damage panel amounts must be positive."));
                if (component.Amount > MaxCombatInput)
                    errors.Add(new("weapon.damagePanel.amount.tooLarge", path + ".damagePanel", $"Weapon damage panel amounts must not exceed {MaxCombatInput}."));
                if (!seenChannels.Add(component.Channel))
                    errors.Add(new("weapon.damagePanel.duplicate", path + ".damagePanel", $"Channel '{component.Channel}' appears more than once."));
                if (DamageChannelRules.IsPhysical(component.Channel))
                    hasPhysical = true;
                else
                    hasElemental = true;
            }

            if (weapon.AttackKind == WeaponAttackKind.Magic)
            {
                if (hasPhysical || !hasElemental)
                    errors.Add(new("weapon.panel.magic", path + ".damagePanel", "Magic weapons require one or more elemental channels and cannot contain physical channels."));
                if (weapon.MagicCoefficientBasisPoints <= 0)
                    errors.Add(new("weapon.coefficient.magic", path + ".magicCoefficientBasisPoints", "Magic weapons require a positive magic coefficient."));
            }
            else
            {
                if (!hasPhysical)
                    errors.Add(new("weapon.panel.physical", path + ".damagePanel", "Physical weapons require at least one physical channel."));
                // A physical weapon may also carry any number of distinct elemental
                // components; AttackKind still selects the weapon-wide attack attribute.
                if (weapon.PhysicalCoefficientBasisPoints <= 0)
                    errors.Add(new("weapon.coefficient.physical", path + ".physicalCoefficientBasisPoints", "Physical weapons require a positive physical coefficient."));
            }
        }

        if (weapon.SegmentMultipliersBasisPoints is { } multipliers)
        {
            if (multipliers.Count != weapon.HitCount)
            {
                errors.Add(new("weapon.segmentMultipliers.count", path + ".segmentMultipliersBasisPoints",
                    "Segment multipliers must have one entry per segment (HitCount)."));
            }
            if (multipliers.Any(value => value <= 0))
            {
                errors.Add(new("weapon.segmentMultipliers.invalid", path + ".segmentMultipliersBasisPoints",
                    "Every segment multiplier must be positive."));
            }
            if (multipliers.Any(value => value > MaxCombatInput))
                errors.Add(new("weapon.segmentMultipliers.tooLarge", path + ".segmentMultipliersBasisPoints", $"Segment multipliers must not exceed {MaxCombatInput}."));
            // Segment multipliers are balance data. Enforce shape and positivity here,
            // but do not impose a universal total budget or per-segment share cap.
        }

        if (weapon.SkillSlotCapacity < 0) errors.Add(new("weapon.skillSlots.capacity.invalid", path + ".skillSlotCapacity", "Weapon skill slot capacity cannot be negative."));
        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(SkillDefinition skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var errors = new List<ContentError>();
        var path = "skill";
        if (string.IsNullOrWhiteSpace(skill.Id)) errors.Add(new("skill.id.empty", path + ".id", "Skill id is required."));
        if (string.IsNullOrWhiteSpace(skill.Name)) errors.Add(new("skill.name.empty", path + ".name", "Skill name is required."));
        if (string.IsNullOrWhiteSpace(skill.Category)) errors.Add(new("skill.category.empty", path + ".category", "Skill category is required."));
        if (!Enum.IsDefined(skill.Kind)) errors.Add(new("skill.kind.invalid", path + ".kind", "Skill kind must be Character or Weapon."));

        if (skill.ExclusiveRoleIds is not null)
        {
            if (skill.Kind != SkillKind.Character)
            {
                errors.Add(new("skill.exclusive.kind", path + ".exclusiveRoleIds",
                    "Only character skills may declare exclusive role ownership."));
            }

            if (skill.ExclusiveRoleIds.Count == 0)
            {
                errors.Add(new("skill.exclusive.empty", path + ".exclusiveRoleIds",
                    "Exclusive role ownership must list at least one role, or be omitted for a general skill."));
            }

            var seenExclusiveRoles = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < skill.ExclusiveRoleIds.Count; i++)
            {
                var roleId = skill.ExclusiveRoleIds[i];
                if (string.IsNullOrWhiteSpace(roleId))
                {
                    errors.Add(new("skill.exclusive.role.empty", $"{path}.exclusiveRoleIds[{i}]",
                        "Exclusive role id must not be empty."));
                }
                else if (!seenExclusiveRoles.Add(roleId))
                {
                    errors.Add(new("skill.exclusive.role.duplicate", $"{path}.exclusiveRoleIds[{i}]",
                        $"Role '{roleId}' is listed more than once."));
                }
            }
        }

        var tiers = skill.PowerTiers;
        if (tiers is null || tiers.Count != 3)
        {
            errors.Add(new("skill.powerTiers.count", path + ".powerTiers", "A skill must define exactly three effect levels (Lv.1, Lv.2, Lv.3)."));
            return errors;
        }

        var levels = new HashSet<int>();
        for (var i = 0; i < tiers.Count; i++)
        {
            var tier = tiers[i];
            var tierPath = $"{path}.powerTiers[{i}]";
            if (tier is null)
            {
                errors.Add(new("skill.powerTier.missing", tierPath, "Skill power tier must not be null."));
                continue;
            }
            if (tier.Level is < 1 or > 3)
                errors.Add(new("skill.powerTier.level.invalid", tierPath + ".level", "Power tier level must be 1, 2 or 3."));
            else if (!levels.Add(tier.Level))
                errors.Add(new("skill.powerTier.level.duplicate", tierPath + ".level", "Power tier level must be unique within a skill."));
            if (tier.MinimumTotalJars <= 0) errors.Add(new("skill.powerTier.minimumCost.invalid", tierPath + ".minimumTotalJars", "Power tier minimum total jars must be positive."));
            if (tier.Value <= 0) errors.Add(new("skill.powerTier.value.invalid", tierPath + ".value", "Power tier value must be positive."));
            if (tier.Value > MaxCombatInput) errors.Add(new("skill.powerTier.value.tooLarge", tierPath + ".value", $"Power tier value must not exceed {MaxCombatInput}."));
            if (tier.MaxTargets <= 0) errors.Add(new("skill.powerTier.maxTargets.invalid", tierPath + ".maxTargets", "Power tier maxTargets must be positive."));
            if (tier.Range <= 0) errors.Add(new("skill.powerTier.range.invalid", tierPath + ".range", "Power tier range must be positive."));
            if (!Enum.IsDefined(tier.Effect)) errors.Add(new("skill.powerTier.effect.invalid", tierPath + ".effect", "Power tier effect is invalid."));
            if (!Enum.IsDefined(tier.TargetSide)) errors.Add(new("skill.powerTier.targetSide.invalid", tierPath + ".targetSide", "Power tier targetSide is invalid."));
            if (!Enum.IsDefined(tier.TargetMode)) errors.Add(new("skill.powerTier.targetMode.invalid", tierPath + ".targetMode", "Power tier targetMode is invalid."));
            if (tier.PatternWidth <= 0) errors.Add(new("skill.powerTier.patternWidth.invalid", tierPath + ".patternWidth", "Power tier attack pattern width must be positive."));
            if (tier.PatternWidth > MaxHitCount) errors.Add(new("skill.powerTier.patternWidth.tooLarge", tierPath + ".patternWidth", "Power tier attack pattern width exceeds the supported bound."));
            if (tier.Affected is { } affected && !Enum.IsDefined(affected))
                errors.Add(new("skill.powerTier.affected.invalid", tierPath + ".affected", "Power tier affected side is invalid."));
            var effectiveAffected = tier.EffectiveAffected;
            if (tier.Effect == SkillEffect.Damage
                && (effectiveAffected == PatternAffectedSide.Ally || (tier.AllowSelf && effectiveAffected != PatternAffectedSide.Both)))
                errors.Add(new("skill.powerTier.combo.invalid", tierPath, "Damage levels must affect enemies (or Both for friendly fire) and cannot allow self unless Both."));
            if (tier.Effect == SkillEffect.Heal && effectiveAffected != PatternAffectedSide.Ally)
                errors.Add(new("skill.powerTier.combo.invalid", tierPath, "Heal levels must affect allies."));
            if (!tier.RequiresOccupant && tier.TargetMode == WeaponTargetMode.Single)
                errors.Add(new("skill.powerTier.pattern.single.requiresOccupant", tierPath + ".requiresOccupant",
                    "A single-target power tier requires an occupant; only Group/Random patterns may be cast on empty cells."));

            if (tier.Effects is not null)
            {
                if (tier.Effects.Count == 0)
                    errors.Add(new("skill.powerTier.effects.empty", tierPath + ".effects", "Explicit effects must not be empty."));
                else if (tier.Effects.Count > DamageChannelRules.MaxChannelCount)
                    errors.Add(new("skill.powerTier.effects.count", tierPath + ".effects", $"A skill level may carry at most {DamageChannelRules.MaxChannelCount} effect components."));
                foreach (var component in tier.Effects)
                {
                    if (component is null)
                    {
                        errors.Add(new("skill.powerTier.effect.missing", tierPath + ".effects", "Skill effect component must not be null."));
                        continue;
                    }
                    if (component.Amount == 0)
                        errors.Add(new("skill.powerTier.effect.amount", tierPath + ".effects", "Skill effect amount must be non-zero."));
                    if (component.Amount < -MaxCombatInput || component.Amount > MaxCombatInput)
                        errors.Add(new("skill.powerTier.effect.amount.tooLarge", tierPath + ".effects", $"Skill effect amounts must be within ±{MaxCombatInput}."));
                    if (component.Channel is { } channel && !Enum.IsDefined(channel))
                        errors.Add(new("skill.powerTier.effect.channel", tierPath + ".effects", "Skill effect channel is invalid."));
                    if (tier.Effect == SkillEffect.Heal && (component.Channel is not null || component.Amount >= 0))
                        errors.Add(new("skill.powerTier.effect.sign", tierPath + ".effects", "Heal components must be negative and have no channel."));
                    if (tier.Effect == SkillEffect.Damage && component.Amount <= 0)
                        errors.Add(new("skill.powerTier.effect.sign", tierPath + ".effects", "Damage components must be positive."));
                }
            }
            if (tier.TargetMode == WeaponTargetMode.Single && tier.MaxTargets != 1)
                errors.Add(new("skill.powerTier.maxTargets.invalid", tierPath + ".maxTargets", "Single-target levels require maxTargets = 1."));
            if (tier.HitCount <= 0)
                errors.Add(new("skill.powerTier.hitCount.invalid", tierPath + ".hitCount", "Skill hitCount must be positive."));
            if (tier.HitCount > MaxHitCount)
                errors.Add(new("skill.powerTier.hitCount.tooLarge", tierPath + ".hitCount", $"Skill hitCount must not exceed {MaxHitCount}."));
            if (tier.SegmentMultipliersBasisPoints is { } segmentMultipliers)
            {
                if (segmentMultipliers.Count != tier.HitCount)
                    errors.Add(new("skill.powerTier.segmentMultipliers.count", tierPath + ".segmentMultipliersBasisPoints", "Segment multiplier count must match hitCount."));
                if (segmentMultipliers.Any(value => value <= 0))
                    errors.Add(new("skill.powerTier.segmentMultipliers.invalid", tierPath + ".segmentMultipliersBasisPoints", "Segment multipliers must be positive."));
                if (segmentMultipliers.Any(value => value > MaxCombatInput))
                    errors.Add(new("skill.powerTier.segmentMultipliers.tooLarge", tierPath + ".segmentMultipliersBasisPoints", $"Segment multipliers must not exceed {MaxCombatInput}."));
            }
            if (tier.AttackKind is null)
            {
                if (tier.AttributeCoefficientBasisPoints != 0)
                    errors.Add(new("skill.powerTier.coefficient.source", tierPath + ".attributeCoefficientBasisPoints", "An attribute coefficient requires an attack attribute source."));
            }
            else
            {
                if (!Enum.IsDefined(tier.AttackKind.Value))
                    errors.Add(new("skill.powerTier.attackKind.invalid", tierPath + ".attackKind", "Skill attack kind is invalid."));
                if (tier.AttributeCoefficientBasisPoints <= 0)
                    errors.Add(new("skill.powerTier.coefficient.invalid", tierPath + ".attributeCoefficientBasisPoints", "Attribute-scaled skills require a positive coefficient."));
                if (tier.AttributeCoefficientBasisPoints > MaxCombatInput)
                    errors.Add(new("skill.powerTier.coefficient.tooLarge", tierPath + ".attributeCoefficientBasisPoints", $"Skill coefficient must not exceed {MaxCombatInput}."));
                if (tier.Effect != SkillEffect.Damage
                    || effectiveAffected == PatternAffectedSide.Ally
                    || (tier.AllowSelf && effectiveAffected != PatternAffectedSide.Both))
                    errors.Add(new("skill.powerTier.attack.combo", tierPath, "Attribute-scaled skill panels must affect enemies (or Both for friendly fire) and cannot allow self unless Both."));
                var panel = tier.EffectiveEffects;
                if (panel.Count == 0 || panel.Any(component => component.Channel is null || component.Amount <= 0))
                    errors.Add(new("skill.powerTier.attack.panel", tierPath + ".effects", "Attribute-scaled skill panels require positive damage amounts on explicit damage channels."));
                else if (panel.Sum(component => component.Amount) != tier.Value)
                    errors.Add(new("skill.powerTier.attack.panelTotal", tierPath + ".value", "Value must equal the sum of the attribute-scaled skill panel amounts."));
            }
        }

        foreach (var level in new[] { 1, 2, 3 })
        {
            if (!levels.Contains(level))
                errors.Add(new("skill.powerTier.level.missing", $"{path}.powerTiers", $"Skill is missing effect level {level}."));
        }
        var byLevel = tiers.Where(t => t is not null && t.Level is >= 1 and <= 3).GroupBy(t => t.Level)
            .ToDictionary(g => g.Key, g => g.First());
        if (byLevel.TryGetValue(1, out var l1) && byLevel.TryGetValue(2, out var l2) && l2.MinimumTotalJars <= l1.MinimumTotalJars)
            errors.Add(new("skill.powerTier.threshold.order", $"{path}.powerTiers", "Level 2 must require strictly more Jars than level 1."));
        if (byLevel.TryGetValue(2, out var m) && byLevel.TryGetValue(3, out var l3) && l3.MinimumTotalJars <= m.MinimumTotalJars)
            errors.Add(new("skill.powerTier.threshold.order", $"{path}.powerTiers", "Level 3 must require strictly more Jars than level 2."));
        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(ProducerModuleDefinition producer, ShapeCatalog shapes)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(shapes);
        var errors = new List<ContentError>();
        var path = "producer";
        if (string.IsNullOrWhiteSpace(producer.DefinitionId)) errors.Add(new("producer.id.empty", path + ".definitionId", "Producer definition id is required."));
        if (producer.IntervalTicks <= 0) errors.Add(new("producer.interval.invalid", path + ".intervalTicks", "IntervalTicks must be positive."));
        // 零是合法的已保存配置：生产器仍然是一个明确存在的个体，
        // 但运行时会报告它无法继续生产。负数仍属于
        // 格式错误的数据，必须在结构边界拒绝。
        if (producer.AmountPerCycle < 0) errors.Add(new("producer.amount.invalid", path + ".amountPerCycle", "AmountPerCycle cannot be negative."));
        if (producer.BufferCapacity < 0) errors.Add(new("producer.buffer.invalid", path + ".bufferCapacity", "BufferCapacity cannot be negative."));
        if (!Enum.IsDefined(producer.OutputKind))
        {
            errors.Add(new("producer.outputKind.invalid", path + ".outputKind", "Producer output kind is invalid."));
        }
        else if (producer.OutputKind == ProducerOutputKind.EmptyJar)
        {
            if (producer.Liquid != LiquidKind.Empty)
            {
                errors.Add(new("producer.liquid.invalid", path + ".liquid", "Empty jar production must use LiquidKind.Empty."));
            }
        }
        else if (!LiquidSemantics.IsRoleLiquid(producer.Liquid))
        {
            errors.Add(new("producer.liquid.invalid", path + ".liquid", "Producer liquid must be Yin or Yang."));
        }

        if (producer.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.EmptyJar)
        {
            if (producer.Shape is not ShapeId shape)
            {
                errors.Add(new("producer.shape.required", path + ".shape", "Jar production (filled or empty) requires a shape."));
            }
            else if (!shapes.Contains(shape))
            {
                errors.Add(new("producer.shape.unknown", path + ".shape", "Producer shape is not registered in the shape catalog."));
            }
        }
        else if (producer.OutputKind == ProducerOutputKind.Liquid && producer.Shape is not null)
        {
            errors.Add(new("producer.shape.unexpected", path + ".shape", "Liquid production must not specify a shape."));
        }

        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(WorkbenchModuleDefinition workbench, ShapeCatalog shapes)
    {
        ArgumentNullException.ThrowIfNull(workbench);
        ArgumentNullException.ThrowIfNull(shapes);
        var errors = new List<ContentError>();
        var path = "workbench";
        if (string.IsNullOrWhiteSpace(workbench.DefinitionId)) errors.Add(new("workbench.id.empty", path + ".definitionId", "Workbench definition id is required."));
        // 零容量和空能力集合都是合法的已保存配置；它们
        // 描述的是一个已安装、但运行时可能无法处理资源的模块。
        // 负容量和 null 集合仍属于结构错误。
        if (workbench.JarCapacity < 0 || workbench.LiquidCapacity < 0)
        {
            errors.Add(new("workbench.capacity.invalid", path + ".capacities", "Capacities cannot be negative."));
        }

        if (workbench.MainShapes is null)
        {
            errors.Add(new("workbench.mainShapes.null", path + ".mainShapes", "MainShapes collection is required."));
        }

        var seenShapes = new HashSet<ShapeId>();
        foreach (var (list, listName) in new[]
                 {
                     (workbench.MainShapes, "mainShapes"),
                     (workbench.ExtraShapes, "extraShapes"),
                 })
        {
            if (list is null)
            {
                continue;
            }

            for (var i = 0; i < list.Count; i++)
            {
                var shape = list[i];
                if (!shapes.Contains(shape))
                {
                    errors.Add(new("workbench.shape.unknown", $"{path}.{listName}[{i}]", "Shape is not registered in the shape catalog."));
                }
                else if (!seenShapes.Add(shape))
                {
                    errors.Add(new("workbench.shape.duplicate", $"{path}.{listName}[{i}]", "Shape is declared more than once."));
                }
            }
        }

        if (workbench.AcceptedLiquids is null)
        {
            errors.Add(new("workbench.acceptedLiquids.null", path + ".acceptedLiquids", "AcceptedLiquids collection is required."));
        }
        else
        {
            var seenLiquids = new HashSet<LiquidKind>();
            for (var i = 0; i < workbench.AcceptedLiquids.Count; i++)
            {
                var liquid = workbench.AcceptedLiquids[i];
                if (!LiquidSemantics.IsRoleLiquid(liquid))
                {
                    errors.Add(new("workbench.acceptedLiquid.invalid", $"{path}.acceptedLiquids[{i}]", "Accepted liquid must be Yin or Yang."));
                }
                else if (!seenLiquids.Add(liquid))
                {
                    errors.Add(new("workbench.acceptedLiquid.duplicate", $"{path}.acceptedLiquids[{i}]", "Accepted liquid is listed more than once."));
                }
            }
        }

        if (workbench.StoredLiquidCount < 0 || workbench.StoredLiquidCount > workbench.LiquidCapacity)
        {
            errors.Add(new("workbench.stored.invalid", path + ".storedLiquidCount", "Stored liquid count must be within [0, liquid capacity]."));
        }
        else if (!Enum.IsDefined(workbench.StoredLiquidType))
        {
            errors.Add(new("workbench.stored.invalid", path + ".storedLiquidType", "Stored liquid type is not a registered enum value."));
        }
        // 工作台不接受某种已存储液性，属于运行时不兼容，
        // 而不是配置格式错误。应保留该配置，由运行时报告阻塞原因。

        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(OrderModuleDefinition order, ShapeCatalog shapes)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(shapes);
        var errors = new List<ContentError>();
        var path = "order";
        if (string.IsNullOrWhiteSpace(order.DefinitionId)) errors.Add(new("order.id.empty", path + ".definitionId", "Order definition id is required."));
        if (!Enum.IsDefined(order.Type)) errors.Add(new("order.type.invalid", path + ".type", "Order type must be A or B."));
        if (order.Requirements is null || order.Requirements.Count == 0)
        {
            errors.Add(new("order.requirements.empty", path + ".requirements", "At least one order requirement is required."));
            return errors;
        }

        var seen = new HashSet<(ShapeId Shape, LiquidKind Liquid)>();
        var hasYin = false;
        var hasYang = false;
        var totalJars = 0;
        for (var i = 0; i < order.Requirements.Count; i++)
        {
            var requirement = order.Requirements[i];
            if (requirement is null)
            {
                errors.Add(new("order.requirement.invalid", $"{path}.requirements[{i}]", "Requirement must not be null."));
                continue;
            }

            if (!shapes.Contains(requirement.Shape))
            {
                errors.Add(new("order.requirement.shape.unknown", $"{path}.requirements[{i}].shape", "Shape is not registered in the shape catalog."));
            }

            if (!LiquidSemantics.IsValidJarLiquid(requirement.Liquid))
            {
                errors.Add(new("order.requirement.liquid.invalid", $"{path}.requirements[{i}].liquid", "Requirement liquid is invalid."));
            }

            if (requirement.Count <= 0)
            {
                errors.Add(new("order.requirement.count.invalid", $"{path}.requirements[{i}].count", "Requirement count must be positive."));
            }
            else
            {
                totalJars += requirement.Count;
            }

            if (!seen.Add((requirement.Shape, requirement.Liquid)))
            {
                errors.Add(new("order.requirement.duplicate", $"{path}.requirements[{i}]", "Duplicate requirement type (shape + liquid)."));
            }

            hasYin |= requirement.Liquid == LiquidKind.Yin;
            hasYang |= requirement.Liquid == LiquidKind.Yang;
        }

        // 与既有订单资源需求规则保持兼容：一个订单不能混合阴液和阳液，
        // 应拆分为两个订单，而不是把拒绝延迟到运行时。
        if (hasYin && hasYang)
        {
            errors.Add(new("order.liquid.mixed", $"{path}.requirements", "Order must not mix Yin and Yang liquids; split into separate orders."));
        }

        // 游戏模板规则要求 JarType 条目为 1–9 项、JAR 总数为 1–9 个；必须在内容
        // 边界执行校验，避免超限定义作为合法订单进入求解器。
        if (order.Requirements.Count > MaxOrderTypes)
        {
            errors.Add(new("order.requirements.tooManyTypes", $"{path}.requirements",
                $"An order may declare at most {MaxOrderTypes} JarType lines (got {order.Requirements.Count})."));
        }

        if (totalJars > MaxOrderJars)
        {
            errors.Add(new("order.requirements.totalTooLarge", $"{path}.requirements",
                $"An order may require at most {MaxOrderJars} jars in total (got {totalJars})."));
        }

        return errors;
    }

    private const int MaxOrderTypes = 9;
    private const int MaxOrderJars = 9;

    public static IReadOnlyList<ContentError> Validate(CharacterContentPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var errors = new List<ContentError>();
        if (string.IsNullOrWhiteSpace(pack.PackId)) errors.Add(new("pack.id.empty", "pack.id", "Pack id is required."));
        if (string.IsNullOrWhiteSpace(pack.Version)) errors.Add(new("pack.version.empty", "pack.version", "Pack version is required."));
        if (pack.Shapes is null)
        {
            errors.Add(new("pack.shapes.missing", "pack.shapes", "Shape catalog is required."));
            return errors;
        }

        var gradeCoefficients = new Dictionary<AttackAttributeGrade, int>();
        if (pack.AttackAttributeGrades is not null)
        {
            for (var i = 0; i < pack.AttackAttributeGrades.Count; i++)
            {
                var mapping = pack.AttackAttributeGrades[i];
                if (mapping is null)
                {
                    errors.Add(new("pack.attackAttributeGrade.missing", $"attackAttributeGrades[{i}]", "Attack attribute grade mapping must not be null."));
                    continue;
                }
                if (!Enum.IsDefined(mapping.Grade))
                    errors.Add(new("pack.attackAttributeGrade.invalid", $"attackAttributeGrades[{i}].grade", "Attack attribute grade is invalid."));
                if (mapping.AttributeCoefficientBasisPoints <= 0)
                    errors.Add(new("pack.attackAttributeGrade.coefficient.invalid", $"attackAttributeGrades[{i}].attributeCoefficientBasisPoints", "Grade coefficient must be positive."));
                if (mapping.AttributeCoefficientBasisPoints > MaxCombatInput)
                    errors.Add(new("pack.attackAttributeGrade.coefficient.tooLarge", $"attackAttributeGrades[{i}].attributeCoefficientBasisPoints", $"Grade coefficient must not exceed {MaxCombatInput}."));
                if (!gradeCoefficients.TryAdd(mapping.Grade, mapping.AttributeCoefficientBasisPoints))
                    errors.Add(new("pack.attackAttributeGrade.duplicate", $"attackAttributeGrades[{i}].grade", "Attack attribute grade must be unique."));
            }

            var previousCoefficient = int.MaxValue;
            foreach (var mapping in pack.AttackAttributeGrades.Where(item => item is not null).OrderBy(item => item.Grade))
            {
                if (mapping.AttributeCoefficientBasisPoints > previousCoefficient)
                    errors.Add(new("pack.attackAttributeGrade.order", "attackAttributeGrades", "Grade coefficients must not increase from S toward E."));
                previousCoefficient = mapping.AttributeCoefficientBasisPoints;
            }
        }

        var categoryIds = new HashSet<string>(StringComparer.Ordinal);
        var hasCategories = pack.WeaponCategories is { Count: > 0 };
        if (!hasCategories)
        {
            errors.Add(new("pack.weaponCategories.empty", "weaponCategories", "At least one weapon category is required."));
        }
        else
        {
            for (var i = 0; i < pack.WeaponCategories.Count; i++)
            {
                var category = pack.WeaponCategories[i];
                if (category is null)
                {
                    errors.Add(new("pack.weaponCategory.missing", $"weaponCategories[{i}]", "Weapon category definition must not be null."));
                    continue;
                }

                errors.AddRange(Prefix(Validate(category), $"weaponCategories[{i}]", "weaponCategory"));
                if (!string.IsNullOrWhiteSpace(category.Id) && !categoryIds.Add(category.Id))
                {
                    errors.Add(new("pack.weaponCategory.duplicate", $"weaponCategories[{i}].id", "Duplicate weapon category id in pack."));
                }
            }
        }

        var seenWeaponIds = new HashSet<string>(StringComparer.Ordinal);
        if (pack.Weapons is null || pack.Weapons.Count == 0)
        {
            errors.Add(new("pack.weapons.empty", "weapons", "At least one weapon is required."));
        }
        else
        {
            for (var i = 0; i < pack.Weapons.Count; i++)
            {
                var weapon = pack.Weapons[i];
                if (weapon is null)
                {
                    errors.Add(new("pack.weapon.missing", $"weapons[{i}]", "Weapon definition must not be null."));
                    continue;
                }

                errors.AddRange(Prefix(Validate(weapon), $"weapons[{i}]", "weapon"));
                if (hasCategories && !string.IsNullOrWhiteSpace(weapon.Category) && !categoryIds.Contains(weapon.Category))
                {
                    errors.Add(new("weapon.category.unknown", $"weapons[{i}].category", $"Weapon category '{weapon.Category}' is not declared in weaponCategories."));
                }
                var categoryDefaults = pack.WeaponCategories?.FirstOrDefault(item => item.Id == weapon.Category);
                if (weapon.HitCountInheritedFromCategory
                    && categoryDefaults?.DefaultHitCount != weapon.HitCount)
                    errors.Add(new("weapon.category.defaultHitCount.inheritance", $"weapons[{i}].hitCount", "Inherited hit count must match the referenced category default."));
                if (weapon.SegmentMultipliersInheritedFromCategory
                    && !(weapon.SegmentMultipliersBasisPoints ?? []).SequenceEqual(categoryDefaults?.DefaultSegmentMultipliersBasisPoints ?? []))
                    errors.Add(new("weapon.category.defaultSegmentMultipliers.inheritance", $"weapons[{i}].segmentMultipliersBasisPoints", "Inherited segment multipliers must match the referenced category default."));
                if (weapon.AttributeGrade is AttackAttributeGrade weaponGrade)
                {
                    var actualCoefficient = weapon.AttackKind == WeaponAttackKind.Magic
                        ? weapon.MagicCoefficientBasisPoints
                        : weapon.PhysicalCoefficientBasisPoints;
                    if (!gradeCoefficients.TryGetValue(weaponGrade, out var expectedCoefficient))
                        errors.Add(new("weapon.attributeGrade.mapping.missing", $"weapons[{i}].attributeGrade", $"No coefficient mapping is declared for grade '{weaponGrade}'."));
                    else if (actualCoefficient != expectedCoefficient)
                        errors.Add(new("weapon.attributeGrade.coefficient.mismatch", $"weapons[{i}].attributeGrade", "Weapon coefficient must match the referenced grade mapping."));
                }
                if (!string.IsNullOrWhiteSpace(weapon.Id) && !seenWeaponIds.Add(weapon.Id))
                {
                    errors.Add(new("pack.weapon.duplicate", $"weapons[{i}].id", "Duplicate weapon id in pack."));
                }
            }
        }

        var seenSkillIds = new HashSet<string>(StringComparer.Ordinal);
        if (pack.Skills is null || pack.Skills.Count == 0)
        {
            errors.Add(new("pack.skills.empty", "skills", "At least one skill is required."));
        }
        else
        {
            for (var i = 0; i < pack.Skills.Count; i++)
            {
                var skill = pack.Skills[i];
                if (skill is null)
                {
                    errors.Add(new("pack.skill.missing", $"skills[{i}]", "Skill definition must not be null."));
                    continue;
                }

                errors.AddRange(Prefix(Validate(skill), $"skills[{i}]", "skill"));
                if (hasCategories && !string.IsNullOrWhiteSpace(skill.Category) && !categoryIds.Contains(skill.Category))
                {
                    errors.Add(new("skill.category.unknown", $"skills[{i}].category", $"Skill category '{skill.Category}' is not declared in weaponCategories."));
                }

                if (!string.IsNullOrWhiteSpace(skill.Id) && !seenSkillIds.Add(skill.Id))
                {
                    errors.Add(new("pack.skill.duplicate", $"skills[{i}].id", "Duplicate skill id in pack."));
                }
                foreach (var tier in skill.PowerTiers ?? [])
                {
                    if (tier.AttributeGrade is not AttackAttributeGrade skillGrade)
                        continue;
                    if (tier.AttackKind is null)
                        errors.Add(new("skill.attributeGrade.source.missing", $"skills[{i}].powerTiers[{tier.Level - 1}].attributeGrade", "An attribute grade requires a physical or magic attack source."));
                    if (!gradeCoefficients.TryGetValue(skillGrade, out var expectedCoefficient))
                        errors.Add(new("skill.attributeGrade.mapping.missing", $"skills[{i}].powerTiers[{tier.Level - 1}].attributeGrade", $"No coefficient mapping is declared for grade '{skillGrade}'."));
                    else if (tier.AttributeCoefficientBasisPoints != expectedCoefficient)
                        errors.Add(new("skill.attributeGrade.coefficient.mismatch", $"skills[{i}].powerTiers[{tier.Level - 1}].attributeGrade", "Skill coefficient must match the referenced grade mapping."));
                }
            }
        }

        var seenRoleIds = new HashSet<string>(StringComparer.Ordinal);
        if (pack.Roles is not null)
        {
            for (var i = 0; i < pack.Roles.Count; i++)
            {
                var role = pack.Roles[i];
                if (role is null)
                {
                    errors.Add(new("pack.role.missing", $"roles[{i}]", "Role definition must not be null."));
                    continue;
                }

                var libraryMode = pack.ProducerLibrary is not null && pack.WorkbenchLibrary is not null && pack.OrderLibrary is not null;
                var roleErrors = libraryMode
                    ? (hasCategories ? ValidateLibraryRole(role, pack.Shapes, categoryIds) : ValidateRoleIntrinsic(role, pack.Shapes))
                    : (hasCategories ? Validate(role, pack.Shapes, categoryIds) : Validate(role, pack.Shapes));
                errors.AddRange(Prefix(roleErrors, $"roles[{i}]", "role"));
                if (!seenRoleIds.Add(role.Id ?? string.Empty))
                {
                    errors.Add(new("pack.role.duplicate", $"roles[{i}].id", "Duplicate role id in pack."));
                }
            }
        }

        var producers = pack.ProducerLibrary;
        var workbenches = pack.WorkbenchLibrary;
        var orders = pack.OrderLibrary;
        if (producers is not null || workbenches is not null || orders is not null)
        {
            if (producers is null || workbenches is null || orders is null)
            {
                errors.Add(new("pack.library.incomplete", "producers", "Producers, workbenches and orders libraries must be declared together."));
            }
            else
            {
                var producerIds = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < producers.Count; i++)
                {
                    var item = producers[i];
                    if (item is null) { errors.Add(new("pack.producer.missing", $"producers[{i}]", "Producer definition must not be null.")); continue; }
                    errors.AddRange(Prefix(Validate(item, pack.Shapes), $"producers[{i}]", "producer"));
                    if (!producerIds.Add(item.DefinitionId)) errors.Add(new("pack.producer.duplicate", $"producers[{i}].definitionId", "Duplicate producer id in pack."));
                }
                var workbenchIds = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < workbenches.Count; i++)
                {
                    var item = workbenches[i];
                    if (item is null) { errors.Add(new("pack.workbench.missing", $"workbenches[{i}]", "Workbench definition must not be null.")); continue; }
                    errors.AddRange(Prefix(Validate(item, pack.Shapes), $"workbenches[{i}]", "workbench"));
                    if (!workbenchIds.Add(item.DefinitionId)) errors.Add(new("pack.workbench.duplicate", $"workbenches[{i}].definitionId", "Duplicate workbench id in pack."));
                }
                var orderIds = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < orders.Count; i++)
                {
                    var item = orders[i];
                    if (item is null) { errors.Add(new("pack.order.missing", $"orders[{i}]", "Order definition must not be null.")); continue; }
                    errors.AddRange(Prefix(Validate(item, pack.Shapes), $"orders[{i}]", "order"));
                    if (!orderIds.Add(item.DefinitionId)) errors.Add(new("pack.order.duplicate", $"orders[{i}].definitionId", "Duplicate order id in pack."));
                }
                var weaponsById = pack.Weapons?.Where(w => w is not null).GroupBy(w => w.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal) ?? new Dictionary<string, WeaponDefinition>(StringComparer.Ordinal);
                for (var i = 0; pack.Roles is not null && i < pack.Roles.Count; i++)
                {
                    var role = pack.Roles[i];
                    if (role is null) continue;
                    var defs = role.Defaults;
                    var p = $"roles[{i}].defaults";
                    if (defs is null)
                    {
                        errors.Add(new("role.defaults.missing", p, "Role factory defaults are required."));
                        continue;
                    }
                    if (role.World is null)
                    {
                        // 未启用资源系统的角色没有可引用的生产器/工作台默认项；
                        // 非空引用会指向该角色无法承载的模块。
                        if (defs.ProducerIds is { Count: > 0 })
                        {
                            errors.Add(new("role.default.producer.unexpected", p + ".producerIds", "A role without a resource world cannot declare default producers."));
                        }
                        if (!string.IsNullOrEmpty(defs.WorkbenchId))
                        {
                            errors.Add(new("role.default.workbench.unexpected", p + ".workbenchId", "A role without a resource world cannot declare a default workbench."));
                        }
                    }
                    else if (defs.ProducerIds is null || defs.ProducerIds.Count == 0)
                    {
                        errors.Add(new("role.default.producer.missing", p + ".producerIds", "At least one default producer is required."));
                    }
                    else
                    {
                        var seenDefaults = new HashSet<string>(StringComparer.Ordinal);
                        for (var producerIndex = 0; producerIndex < defs.ProducerIds.Count; producerIndex++)
                        {
                            var producerId = defs.ProducerIds[producerIndex];
                            var producerPath = $"{p}.producerIds[{producerIndex}]";
                            if (!producerIds.Contains(producerId))
                            {
                                errors.Add(new("role.default.producer.unknown", producerPath, $"Unknown producer '{producerId}'."));
                            }
                            if (!seenDefaults.Add(producerId))
                            {
                                errors.Add(new("role.default.producer.duplicate", producerPath, $"Default producer '{producerId}' is repeated."));
                            }
                        }
                    }
                    if (role.World is not null && !workbenchIds.Contains(defs.WorkbenchId)) errors.Add(new("role.default.workbench.unknown", p + ".workbenchId", $"Unknown workbench '{defs.WorkbenchId}'."));
                    foreach (var (key, weaponId) in new[] { ("currentWeaponId", defs.CurrentWeaponId), ("reserveWeaponId", defs.ReserveWeaponId) })
                    {
                        // 空默认值代表正式的未装备状态；只有非空 ID
                        // 才必须解析为已注册的武器模板。
                        if (string.IsNullOrWhiteSpace(weaponId))
                        {
                            continue;
                        }

                        if (!weaponsById.TryGetValue(weaponId, out var weapon))
                        {
                            errors.Add(new("role.default.weapon.unknown", $"{p}.{key}", $"Unknown default weapon '{weaponId}'."));
                        }
                        else if (role.WeaponCategories is null || !role.WeaponCategories.Contains(weapon.Category))
                        {
                            errors.Add(new("role.default.weapon.category", $"{p}.{key}", "Default weapon category is not available to the role."));
                        }
                    }
                }
            }
        }
        ValidateSkillExclusiveRoles(pack, errors);
        ValidateArmors(pack, errors);
        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(ArmorDefinition armor)
    {
        ArgumentNullException.ThrowIfNull(armor);
        var errors = new List<ContentError>();
        const string path = "armor";
        if (string.IsNullOrWhiteSpace(armor.Id)) errors.Add(new("armor.id.empty", path + ".id", "Armor id is required."));
        if (string.IsNullOrWhiteSpace(armor.Name)) errors.Add(new("armor.name.empty", path + ".name", "Armor name is required."));
        if (armor.PhysicalArmor < 0) errors.Add(new("armor.physicalArmor.invalid", path + ".physicalArmor", "Physical armor cannot be negative."));
        if (armor.PhysicalArmor > MaxCombatInput) errors.Add(new("armor.physicalArmor.tooLarge", path + ".physicalArmor", $"Physical armor must not exceed {MaxCombatInput}."));
        if (armor.MagicArmor < 0) errors.Add(new("armor.magicArmor.invalid", path + ".magicArmor", "Magic armor cannot be negative."));
        if (armor.MagicArmor > MaxCombatInput) errors.Add(new("armor.magicArmor.tooLarge", path + ".magicArmor", $"Magic armor must not exceed {MaxCombatInput}."));
        if (armor.PhysicalArmor == 0 && armor.MagicArmor == 0)
            errors.Add(new("armor.pools.empty", path + ".physicalArmor", "An armor item must provide at least one armor pool."));
        if (armor.ChannelResistances is { Count: > 3 })
            errors.Add(new("armor.resistances.count", path + ".channelResistances", "An armor item may cover at most three channels."));
        if (armor.ChannelResistances is { } resistances)
        {
            var seen = new HashSet<DamageChannel>();
            bool? physical = null;
            foreach (var entry in resistances)
            {
                if (entry is null)
                {
                    errors.Add(new("armor.resistance.missing", path + ".channelResistances", "Armor resistance must not be null."));
                    continue;
                }
                if (!Enum.IsDefined(entry.Channel))
                    errors.Add(new("armor.resistance.channel", path + ".channelResistances", "Armor resistance channel is invalid."));
                if (entry.BonusBasisPoints <= 0)
                    errors.Add(new("armor.resistance.invalid", path + ".channelResistances", "Armor resistance bonus must be positive."));
                if (entry.BonusBasisPoints > MaxCombatInput)
                    errors.Add(new("armor.resistance.tooLarge", path + ".channelResistances", $"Armor resistance bonus must not exceed {MaxCombatInput}."));
                if (!seen.Add(entry.Channel))
                    errors.Add(new("armor.resistance.duplicate", path + ".channelResistances", $"Channel '{entry.Channel}' is repeated."));
                var isPhysical = DamageChannelRules.IsPhysical(entry.Channel);
                if (physical is null)
                {
                    physical = isPhysical;
                }
                else if (physical != isPhysical)
                {
                    errors.Add(new("armor.resistance.mixed", path + ".channelResistances", "Physical and elemental resistances must not be mixed on one armor item."));
                }
            }
            if (physical == true && armor.MagicArmor > 0)
                errors.Add(new("armor.pool.mixed", path + ".magicArmor", "Physical-resistance armor cannot also provide a magic armor pool."));
            if (physical == false && armor.PhysicalArmor > 0)
                errors.Add(new("armor.pool.mixed", path + ".physicalArmor", "Elemental-resistance armor cannot also provide a physical armor pool."));
        }
        return errors;
    }

    /// <summary>
    /// 交叉校验防具库身份唯一性以及角色默认防具引用。默认装配
    /// 引用只是编辑器预填提示，因此此处只要求引用对象存在。
    /// </summary>
    private static void ValidateArmors(CharacterContentPack pack, List<ContentError> errors)
    {
        if (pack.ArmorLibrary is null)
        {
            return;
        }

        var armorIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < pack.ArmorLibrary.Count; i++)
        {
            var armor = pack.ArmorLibrary[i];
            if (armor is null)
            {
                errors.Add(new("pack.armor.missing", $"armorLibrary[{i}]", "Armor definition must not be null."));
                continue;
            }
            errors.AddRange(Prefix(Validate(armor), $"armorLibrary[{i}]", "armor"));
            if (!string.IsNullOrWhiteSpace(armor.Id) && !armorIds.Add(armor.Id))
                errors.Add(new("pack.armor.duplicate", $"armorLibrary[{i}].id", $"Duplicate armor id '{armor.Id}'."));
        }

        if (pack.Roles is null)
        {
            return;
        }
        for (var i = 0; i < pack.Roles.Count; i++)
        {
            var defaults = pack.Roles[i]?.Defaults;
            if (defaults?.ArmorIds is not { } ids)
            {
                continue;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var j = 0; j < ids.Count; j++)
            {
                var id = ids[j];
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    errors.Add(new("role.default.armor.invalid", $"roles[{i}].defaults.armorIds[{j}]", "Default armor ids must be non-empty and unique."));
                else if (!armorIds.Contains(id))
                    errors.Add(new("role.default.armor.unknown", $"roles[{i}].defaults.armorIds[{j}]", $"Unknown armor '{id}'."));
            }
        }
    }

    /// <summary>
    /// 交叉校验技能声明的专属角色归属：每个列出的角色 ID
    /// 都必须对应内容包中存在的角色模板。通用技能（归属为 null 或空）
    /// 对所有角色开放，不在此处记录专属归属。
    /// </summary>
    private static void ValidateSkillExclusiveRoles(CharacterContentPack pack, List<ContentError> errors)
    {
        if (pack.Skills is null || pack.Roles is null)
        {
            return;
        }

        var roleIds = pack.Roles.Where(role => role is not null)
            .Select(role => role.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < pack.Skills.Count; i++)
        {
            var skill = pack.Skills[i];
            if (skill?.ExclusiveRoleIds is not { } exclusiveRoleIds)
            {
                continue;
            }

            for (var j = 0; j < exclusiveRoleIds.Count; j++)
            {
                var roleId = exclusiveRoleIds[j];
                if (!string.IsNullOrWhiteSpace(roleId) && !roleIds.Contains(roleId))
                {
                    errors.Add(new("skill.exclusive.role.unknown", $"skills[{i}].exclusiveRoleIds[{j}]",
                        $"Unknown role '{roleId}'."));
                }
            }
        }
    }

    private static IEnumerable<ContentError> Prefix(IEnumerable<ContentError> errors, string prefix, string kind)
    {
        var lead = kind + ".";
        return errors.Select(e => e with
        {
            Path = prefix + "." + (e.Path.StartsWith(lead, StringComparison.Ordinal) ? e.Path[lead.Length..] : e.Path),
        });
    }

    public static IReadOnlyList<ContentError> Validate(ContentRuleset ruleset)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        var errors = new List<ContentError>();
        if (ruleset.CellsPerSide <= 0) errors.Add(new("ruleset.cellsPerSide.invalid", "ruleset.cellsPerSide", "CellsPerSide must be positive."));
        if (ruleset.UnitsPerSide != ruleset.CellsPerSide)
        {
            errors.Add(new("ruleset.unitsPerSide.notDerived", "ruleset.unitsPerSide", "UnitsPerSide is a legacy alias and must equal CellsPerSide."));
        }

        if (ruleset.WeaponsPerUnit <= 0) errors.Add(new("ruleset.weaponsPerUnit.invalid", "ruleset.weaponsPerUnit", "WeaponsPerUnit must be positive."));
        if (ruleset.OrderSchedulerBudget <= 0)
        {
            errors.Add(new("ruleset.orderSchedulerBudget.invalid", "ruleset.orderSchedulerBudget", "OrderSchedulerBudget must be positive."));
        }

        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(ContentPackV2 document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = new List<ContentError>();
        if (string.IsNullOrWhiteSpace(document.ContentVersion))
        {
            errors.Add(new("content.version.missing", "contentVersion", "Content version is required."));
        }
        else if (!string.Equals(document.ContentVersion, ContentPackV2.SupportedContentVersion, StringComparison.Ordinal))
        {
            errors.Add(new("content.version.unsupported", "contentVersion", $"Unsupported contentVersion '{document.ContentVersion}'."));
        }

        if (document.Pack is null)
        {
            errors.Add(new("content.pack.missing", "pack", "Content pack payload is required."));
            return errors;
        }

        if (document.Ruleset is null)
        {
            errors.Add(new("content.ruleset.missing", "ruleset", "Ruleset metadata is required."));
        }
        else
        {
            errors.AddRange(Validate(document.Ruleset));
        }

        errors.AddRange(Validate(document.Pack));

        return errors;
    }
}

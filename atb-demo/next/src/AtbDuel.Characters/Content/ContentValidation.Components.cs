namespace AtbDuel.Characters;

public static partial class ContentValidation
{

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
        if (weapon.Blocker is { } weaponBlocker && !Enum.IsDefined(weaponBlocker))
            errors.Add(new("weapon.blocker.invalid", path + ".blocker", "Weapon blocker rule is invalid."));
        if (!weapon.RequiresOccupant && weapon.TargetMode == WeaponTargetMode.Single)
            errors.Add(new("weapon.pattern.single.requiresOccupant", path + ".requiresOccupant",
                "A single-target weapon pattern requires an occupant; only Group/Random patterns may be cast on empty cells."));
        if ((weapon.PatternWidth > 1 || weapon.Affected is not null || !weapon.RequiresOccupant || weapon.CenterAnchored)
            && !weapon.CenterAnchored)
            errors.Add(new("weapon.pattern.centerAnchored.required", path + ".centerAnchored",
                "A weapon declaring any new targeting-form field must explicitly declare centerAnchored=true."));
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

        errors.AddRange(SkillPowerTierRules.Validate(skill, path));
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
}

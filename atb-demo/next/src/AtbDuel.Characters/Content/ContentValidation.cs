namespace AtbDuel.Characters;

public sealed record ContentError(string Code, string Path, string Message);

/// <summary>Deterministic content validation (stable error codes; no wall clock, no culture).</summary>
public static class ContentValidation
{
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

        if (role.World.Order is null)
        {
            errors.Add(new("role.world.order.missing", worldPath + ".order", "Role world order definition is required."));
        }
        else
        {
            errors.AddRange(Prefix(Validate(role.World.Order, shapes), worldPath + ".order", "order"));
        }

        return errors;
    }

    /// <summary>
    /// Identity, attributes and the role's Yin/Yang + shape axes. Shared modules are validated
    /// once in the library, not once per role that happens to reference them as defaults.
    /// </summary>
    private static List<ContentError> ValidateRoleIntrinsic(RoleCoreDefinition role, ShapeCatalog shapes)
    {
        var errors = new List<ContentError>();
        var path = "role";
        if (string.IsNullOrWhiteSpace(role.Id)) errors.Add(new("role.id.empty", path + ".id", "Role id is required."));
        if (string.IsNullOrWhiteSpace(role.Name)) errors.Add(new("role.name.empty", path + ".name", "Role name is required."));
        if (string.IsNullOrWhiteSpace(role.Persona)) errors.Add(new("role.persona.empty", path + ".persona", "Role persona is required."));
        if (role.MaxHp <= 0) errors.Add(new("role.hp.invalid", path + ".maxHp", "MaxHp must be positive."));
        if (role.BaseTick <= 0) errors.Add(new("role.tick.invalid", path + ".baseTick", "BaseTick must be positive."));
        if (role.SkillSlotCapacity < 0) errors.Add(new("role.skillSlots.capacity.invalid", path + ".skillSlotCapacity", "Role skill slot capacity cannot be negative."));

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
            errors.Add(new("role.world.missing", path + ".world", "Role world construct is required."));
            return errors;
        }

        var worldPath = path + ".world";
        if (role.World.ResourceZoneInitialCapacity <= 0)
        {
            errors.Add(new("role.capacity.invalid", worldPath + ".resourceZoneInitialCapacity", "Resource zone initial capacity must be positive."));
        }
        if (!shapes.Contains(role.World.Shape))
        {
            errors.Add(new("role.shape.unknown", worldPath + ".shape", "Role shape is not registered in the shape catalog."));
        }
        if (!LiquidSemantics.IsRoleLiquid(role.World.Liquid))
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

    /// <summary>Validates a role and its weapon-category references against the declared catalog.</summary>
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
        if (weapon.DamagePerHit <= 0) errors.Add(new("weapon.damagePerHit.invalid", path + ".damagePerHit", "DamagePerHit must be positive."));
        if (weapon.Range <= 0) errors.Add(new("weapon.range.invalid", path + ".range", "Weapon range must be positive."));
        if (!Enum.IsDefined(weapon.TargetMode))
        {
            errors.Add(new("weapon.targetMode.invalid", path + ".targetMode", "Weapon targetMode is invalid."));
        }

        if (string.IsNullOrWhiteSpace(weapon.Weight)) errors.Add(new("weapon.weight.empty", path + ".weight", "Weapon weight is required."));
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
        if (!Enum.IsDefined(skill.Effect)) errors.Add(new("skill.effect.invalid", path + ".effect", "Skill effect is invalid."));
        if (!Enum.IsDefined(skill.TargetSide)) errors.Add(new("skill.targetSide.invalid", path + ".targetSide", "Skill targetSide is invalid."));
        if (!Enum.IsDefined(skill.TargetMode)) errors.Add(new("skill.targetMode.invalid", path + ".targetMode", "Skill targetMode is invalid."));
        if (!Enum.IsDefined(skill.Kind)) errors.Add(new("skill.kind.invalid", path + ".kind", "Skill kind must be Character or Weapon."));
        if (skill.DefaultLevel < 1) errors.Add(new("skill.level.invalid", path + ".defaultLevel", "Skill default level must be at least 1."));
        if (skill.InventoryCopies < 1) errors.Add(new("skill.inventoryCopies.invalid", path + ".inventoryCopies", "Skill inventory copies must be at least 1."));
        if (skill.Range <= 0) errors.Add(new("skill.range.invalid", path + ".range", "Skill range must be positive."));
        if (skill.Value <= 0) errors.Add(new("skill.value.invalid", path + ".value", "Skill value must be positive."));
        if (skill.MaxTargets < 1) errors.Add(new("skill.maxTargets.invalid", path + ".maxTargets", "Skill maxTargets must be at least 1."));
        var tierDifficulties = new HashSet<int>();
        var tierLevels = new HashSet<int>();
        var explicitLevels = new List<SkillPowerTierDefinition>();
        foreach (var (tier, index) in (skill.PowerTiers ?? []).Select((tier, index) => (tier, index)))
        {
            var tierPath = $"{path}.powerTiers[{index}]";
            if (tier is null)
            {
                errors.Add(new("skill.powerTier.missing", tierPath, "Skill power tier must not be null."));
                continue;
            }
            if (tier.Difficulty < 0) errors.Add(new("skill.powerTier.difficulty.invalid", tierPath + ".difficulty", "Power tier difficulty must be non-negative."));
            if (tier.Level < 0) errors.Add(new("skill.powerTier.level.invalid", tierPath + ".level", "Power tier level must be non-negative."));
            if (tier.Level > 0 && !tierLevels.Add(tier.Level)) errors.Add(new("skill.powerTier.level.duplicate", tierPath + ".level", "Power tier level must be unique within a skill."));
            if (tier.Level > 0) explicitLevels.Add(tier);
            if (tier.Value <= 0) errors.Add(new("skill.powerTier.value.invalid", tierPath + ".value", "Power tier value must be positive."));
            if (tier.MaxTargets <= 0) errors.Add(new("skill.powerTier.maxTargets.invalid", tierPath + ".maxTargets", "Power tier maxTargets must be positive."));
            if (tier.MinimumTotalJars <= 0) errors.Add(new("skill.powerTier.minimumCost.invalid", tierPath + ".minimumTotalJars", "Power tier minimum total jars must be positive."));
            if (!tierDifficulties.Add(tier.Difficulty)) errors.Add(new("skill.powerTier.duplicate", tierPath + ".difficulty", "Power tier difficulty must be unique within a skill."));
        }
        var orderedLevels = explicitLevels.OrderBy(tier => tier.Level).ToArray();
        for (var index = 1; index < orderedLevels.Length; index++)
        {
            if (orderedLevels[index].MinimumTotalJars <= orderedLevels[index - 1].MinimumTotalJars)
                errors.Add(new("skill.powerTier.threshold.order", $"{path}.powerTiers", "Each higher skill level must require strictly more Jars."));
        }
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
        if (producer.AmountPerCycle <= 0) errors.Add(new("producer.amount.invalid", path + ".amountPerCycle", "AmountPerCycle must be positive."));
        if (producer.BufferCapacity <= 0) errors.Add(new("producer.buffer.invalid", path + ".bufferCapacity", "BufferCapacity must be positive."));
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
        if (workbench.JarCapacity <= 0 || workbench.LiquidCapacity <= 0)
        {
            errors.Add(new("workbench.capacity.invalid", path + ".capacities", "Capacities must be positive."));
        }

        if (workbench.MainShapes is null || workbench.MainShapes.Count == 0)
        {
            errors.Add(new("workbench.mainShapes.empty", path + ".mainShapes", "At least one main shape is required."));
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

        if (workbench.AcceptedLiquids is null || workbench.AcceptedLiquids.Count == 0)
        {
            errors.Add(new("workbench.acceptedLiquids.empty", path + ".acceptedLiquids", "At least one accepted liquid is required."));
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
        else if (!LiquidSemantics.IsRoleLiquid(workbench.StoredLiquidType) ||
                 workbench.AcceptedLiquids is null ||
                 !workbench.AcceptedLiquids.Contains(workbench.StoredLiquidType))
        {
            // v3 Workbench always needs a concrete stored liquid kind, even when count is zero.
            errors.Add(new("workbench.stored.invalid", path + ".storedLiquidType", "Stored liquid must be an accepted Yin/Yang liquid."));
        }

        return errors;
    }

    public static IReadOnlyList<ContentError> Validate(OrderModuleDefinition order, ShapeCatalog shapes)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(shapes);
        var errors = new List<ContentError>();
        var path = "order";
        if (string.IsNullOrWhiteSpace(order.DefinitionId)) errors.Add(new("order.id.empty", path + ".definitionId", "Order definition id is required."));
        if (order.Difficulty < 0) errors.Add(new("order.difficulty.invalid", path + ".difficulty", "Difficulty metadata must be non-negative."));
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

        // Compatibility with the v3 order demand rule: one order cannot mix Yin and Yang
        // liquids; split it into two orders instead of deferring the rejection to runtime.
        if (hasYin && hasYang)
        {
            errors.Add(new("order.liquid.mixed", $"{path}.requirements", "Order must not mix Yin and Yang liquids; split into separate orders."));
        }

        // The game-template rule is 1–9 JarType lines and 1–9 total jars. Keep it at the content
        // boundary so an oversized definition can never reach the solver as a valid order.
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
                var defaultSkillIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (skillId, skillIndex) in (weapon.DefaultSkillIds ?? []).Select((skillId, skillIndex) => (skillId, skillIndex)))
                {
                    if (string.IsNullOrWhiteSpace(skillId) || !defaultSkillIds.Add(skillId))
                        errors.Add(new("weapon.defaultSkill.invalid", $"weapons[{i}].defaultSkillIds[{skillIndex}]", "Default skill ids must be non-empty and unique."));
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
            }
        }

        var skillDefinitions = pack.Skills?.Where(skill => skill is not null)
            .GroupBy(skill => skill.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal)
            ?? new Dictionary<string, SkillDefinition>(StringComparer.Ordinal);
        var knownSkillIds = skillDefinitions.Keys.ToHashSet(StringComparer.Ordinal);
        for (var roleIndex = 0; pack.Roles is not null && roleIndex < pack.Roles.Count; roleIndex++)
        {
            var role = pack.Roles[roleIndex];
            if (role is null) continue;
            var roleSkillIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (skillId, skillIndex) in (role.DefaultSkillIds ?? []).Select((skillId, skillIndex) => (skillId, skillIndex)))
            {
                if (string.IsNullOrWhiteSpace(skillId) || !roleSkillIds.Add(skillId))
                    errors.Add(new("role.defaultSkill.invalid", $"roles[{roleIndex}].defaultSkillIds[{skillIndex}]", "Role default skill ids must be non-empty and unique."));
                else if (!skillDefinitions.TryGetValue(skillId, out var roleSkill))
                    errors.Add(new("role.defaultSkill.unknown", $"roles[{roleIndex}].defaultSkillIds[{skillIndex}]", $"Default skill '{skillId}' is not declared in skills."));
                else if (roleSkill.Kind != SkillKind.Character)
                    errors.Add(new("role.defaultSkill.kind", $"roles[{roleIndex}].defaultSkillIds[{skillIndex}]", $"Role default skill '{skillId}' must be a Character skill."));
            }
        }
        for (var weaponIndex = 0; pack.Weapons is not null && weaponIndex < pack.Weapons.Count; weaponIndex++)
        {
            var weapon = pack.Weapons[weaponIndex];
            if (weapon?.DefaultSkillIds is null) continue;
            for (var skillIndex = 0; skillIndex < weapon.DefaultSkillIds.Count; skillIndex++)
            {
                var skillId = weapon.DefaultSkillIds[skillIndex];
                if (!skillDefinitions.TryGetValue(skillId, out var weaponSkill))
                    errors.Add(new("weapon.defaultSkill.unknown", $"weapons[{weaponIndex}].defaultSkillIds[{skillIndex}]", $"Default skill '{skillId}' is not declared in skills."));
                else if (weaponSkill.Kind != SkillKind.Weapon)
                    errors.Add(new("weapon.defaultSkill.kind", $"weapons[{weaponIndex}].defaultSkillIds[{skillIndex}]", $"Weapon default skill '{skillId}' must be a Weapon skill."));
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

        // Legacy SkillId validation is retained only for old packs. New packs bind orders
        // through owner-template grants materialized onto concrete SkillInstances.
        var orderBindings = new Dictionary<string, string>(StringComparer.Ordinal);
        var skillValues = pack.Skills?.Where(s => s is not null).GroupBy(s => s.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal)
            ?? new Dictionary<string, int>(StringComparer.Ordinal);
        var allOrderDefinitions = (pack.OrderLibrary ?? [])
            .Where(order => order is not null && !string.IsNullOrWhiteSpace(order.DefinitionId))
            .Concat((pack.Roles ?? []).Where(role => role?.World?.Order is not null
                && !string.IsNullOrWhiteSpace(role.World.Order.DefinitionId)).Select(role => role.World.Order))
            .GroupBy(order => order.DefinitionId, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToDictionary(order => order.DefinitionId, StringComparer.Ordinal);

        void ValidatePlanGrants(
            IReadOnlyList<SkillOrderPlanGrantDefinition>? grants,
            IReadOnlyList<string>? ownerSkillIds,
            string grantPath)
        {
            var grantIds = new HashSet<string>(StringComparer.Ordinal);
            var skillOrderPairs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (grant, grantIndex) in (grants ?? []).Select((grant, grantIndex) => (grant, grantIndex)))
            {
                var path = $"{grantPath}[{grantIndex}]";
                if (grant is null || string.IsNullOrWhiteSpace(grant.Id)
                    || string.IsNullOrWhiteSpace(grant.SkillDefinitionId)
                    || string.IsNullOrWhiteSpace(grant.OrderDefinitionId)
                    || grant.Difficulty < 0)
                {
                    errors.Add(new("skillOrderPlan.invalid", path, "Skill order-plan grant requires non-empty ids and non-negative difficulty."));
                    continue;
                }
                if (!grantIds.Add(grant.Id))
                    errors.Add(new("skillOrderPlan.duplicate", path + ".id", "Order-plan grant ids must be unique within an owner template."));
                if (!skillOrderPairs.Add(grant.SkillDefinitionId + "\\u001f" + grant.OrderDefinitionId))
                    errors.Add(new("skillOrderPlan.duplicateOrder", path + ".orderDefinitionId", "A skill may bind an order definition only once per owner template."));
                if (!(ownerSkillIds ?? []).Contains(grant.SkillDefinitionId, StringComparer.Ordinal))
                    errors.Add(new("skillOrderPlan.skillNotGranted", path + ".skillDefinitionId", "The owner template does not grant the referenced skill."));
                var skillDefinition = (pack.Skills ?? []).FirstOrDefault(skill => skill.Id == grant.SkillDefinitionId);
                if (skillDefinition is null)
                {
                    errors.Add(new("skillOrderPlan.skillUnknown", path + ".skillDefinitionId", $"Unknown skill '{grant.SkillDefinitionId}'."));
                    continue;
                }
                if (!allOrderDefinitions.TryGetValue(grant.OrderDefinitionId, out var orderDefinition))
                {
                    errors.Add(new("skillOrderPlan.orderUnknown", path + ".orderDefinitionId", $"Unknown order '{grant.OrderDefinitionId}'."));
                    continue;
                }
                if (orderDefinition.Difficulty != grant.Difficulty)
                    errors.Add(new("skillOrderPlan.difficultyMismatch", path + ".difficulty", "Plan difficulty must match the referenced order's authored difficulty."));

                if (orderDefinition.Requirements is null)
                {
                    errors.Add(new("skillOrderPlan.orderRequirementsMissing", path + ".orderDefinitionId", "Referenced order has no resource requirements."));
                    continue;
                }
                var totalJars = orderDefinition.Requirements.Where(requirement => requirement is not null).Sum(requirement => (long)requirement.Count);
                var tier = skillDefinition.PowerTiers is { Count: > 0 }
                    ? SkillPowerTierResolver.ResolveForResourceDemand(skillDefinition, totalJars)
                    : grant.Difficulty == skillDefinition.Value
                        ? new SkillPowerTierDefinition(grant.Difficulty, skillDefinition.Value, skillDefinition.MaxTargets)
                        : null;
                if (tier is null)
                {
                    var minimum = skillDefinition.PowerTiers is { Count: > 0 }
                        ? skillDefinition.PowerTiers.Min(candidate => candidate.MinimumTotalJars)
                        : 1;
                    errors.Add(new("skillOrderPlan.costTooLow", path + ".orderDefinitionId",
                        $"Order requires {totalJars} jars, but no authored skill effect tier is available at that resource demand (minimum {minimum})."));
                    continue;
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
                    if (item.SkillId is not null)
                    {
                        if (!skillValues.TryGetValue(item.SkillId, out var skillValue))
                        {
                            errors.Add(new("order.skill.unknown", $"orders[{i}].skillId", $"Legacy order skill '{item.SkillId}' is not declared in skills."));
                        }
                        else
                        {
                            var skillDefinition = (pack.Skills ?? []).First(s => string.Equals(s.Id, item.SkillId, StringComparison.Ordinal));
                            var hasExplicitTiers = skillDefinition.PowerTiers is { Count: > 0 };
                            var tierExists = hasExplicitTiers
                                ? skillDefinition.PowerTiers!.Any(tier => tier.Difficulty == item.Difficulty)
                                : item.Difficulty == skillValue;
                            if (!tierExists)
                            {
                                errors.Add(new("order.difficulty.skillTierMismatch", $"orders[{i}].difficulty",
                                    hasExplicitTiers
                                        ? $"Skill '{item.SkillId}' has no authored power tier for order difficulty {item.Difficulty}."
                                        : "Legacy order difficulty must equal the bound skill value until explicit power tiers are authored."));
                            }
                            else if (hasExplicitTiers && item.Requirements is not null)
                            {
                                var tier = skillDefinition.PowerTiers!.First(candidate => candidate.Difficulty == item.Difficulty);
                                var totalJars = item.Requirements.Where(requirement => requirement is not null).Sum(requirement => (long)requirement.Count);
                                if (totalJars < tier.MinimumTotalJars)
                                    errors.Add(new("order.cost.skillTierMismatch", $"orders[{i}].requirements",
                                        $"Order requires {totalJars} jars, below skill tier minimum {tier.MinimumTotalJars}."));
                            }
                        }
                    }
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
                    if (defs.ProducerIds is null || defs.ProducerIds.Count == 0)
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
                    if (!workbenchIds.Contains(defs.WorkbenchId)) errors.Add(new("role.default.workbench.unknown", p + ".workbenchId", $"Unknown workbench '{defs.WorkbenchId}'."));
                    if (!orderIds.Contains(defs.OrderId)) errors.Add(new("role.default.order.unknown", p + ".orderId", $"Unknown order '{defs.OrderId}'."));
                    foreach (var (key, weaponId) in new[] { ("currentWeaponId", defs.CurrentWeaponId), ("reserveWeaponId", defs.ReserveWeaponId) })
                    {
                        if (!weaponsById.TryGetValue(weaponId ?? string.Empty, out var weapon))
                        {
                            errors.Add(new("role.default.weapon.unknown", $"{p}.{key}", $"Unknown default weapon '{weaponId}'."));
                        }
                        else if (role.WeaponCategories is null || !role.WeaponCategories.Contains(weapon.Category))
                        {
                            errors.Add(new("role.default.weapon.category", $"{p}.{key}", "Default weapon category is not available to the role."));
                        }
                    }
                    if (defs.CurrentWeaponId == defs.ReserveWeaponId) errors.Add(new("role.default.weapon.duplicate", p, "Default current and reserve weapons must differ."));
                }
            }
        }
        for (var weaponIndex = 0; pack.Weapons is not null && weaponIndex < pack.Weapons.Count; weaponIndex++)
        {
            var weapon = pack.Weapons[weaponIndex];
            if (weapon is not null)
                ValidatePlanGrants(weapon.DefaultSkillOrderPlans, weapon.DefaultSkillIds, $"weapons[{weaponIndex}].defaultSkillOrderPlans");
        }
        for (var roleIndex = 0; pack.Roles is not null && roleIndex < pack.Roles.Count; roleIndex++)
        {
            var role = pack.Roles[roleIndex];
            if (role is not null)
                ValidatePlanGrants(role.DefaultSkillOrderPlans, role.DefaultSkillIds, $"roles[{roleIndex}].defaultSkillOrderPlans");
        }

        var grantedOrderIds = (pack.Weapons ?? [])
            .Where(weapon => weapon is not null)
            .SelectMany(weapon => weapon.DefaultSkillOrderPlans ?? [])
            .Concat((pack.Roles ?? []).Where(role => role is not null).SelectMany(role => role.DefaultSkillOrderPlans ?? []))
            .Select(grant => grant.OrderDefinitionId)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var order in allOrderDefinitions.Values)
        {
            if (order.SkillId is null && !grantedOrderIds.Contains(order.DefinitionId))
                errors.Add(new("order.skillPlan.unbound", $"orders[{order.DefinitionId}]", "Order must be granted as a plan by at least one role or weapon skill instance."));
        }

        if (pack.Roles is not null && (producers is null || workbenches is null || orders is null))
        {
            for (var i = 0; i < pack.Roles.Count; i++)
            {
                var order = pack.Roles[i]?.World?.Order;
                if (order is null)
                {
                    continue;
                }

                var skillPath = $"roles[{i}].world.order.skillId";
                if (order.SkillId is not null)
                {
                    if (!seenSkillIds.Contains(order.SkillId))
                        errors.Add(new("order.skill.unknown", skillPath, $"Legacy order skill '{order.SkillId}' is not declared in skills."));

                    if (!string.IsNullOrWhiteSpace(order.DefinitionId))
                    {
                        if (orderBindings.TryGetValue(order.DefinitionId, out var prior) && prior != order.SkillId)
                            errors.Add(new("order.skill.conflict", skillPath, $"Legacy order definition '{order.DefinitionId}' is bound to different skills."));
                        else
                            orderBindings[order.DefinitionId] = order.SkillId;
                    }
                }
            }
        }

        return errors;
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

        if (ruleset.HandSize <= 0) errors.Add(new("ruleset.handSize.invalid", "ruleset.handSize", "HandSize must be positive."));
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

        // Inventory capacity depends on the outer ruleset, not CharacterContentPack.
        var maxUnitsPerSide = Math.Max(1, document.Ruleset?.CellsPerSide ?? 1);
        var pack = document.Pack;
        var skillDefinitions = (pack.Skills ?? []).Where(skill => skill is not null)
            .GroupBy(skill => skill.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        foreach (var skill in skillDefinitions.Values)
        {
            var isRoleDefault = (pack.Roles ?? []).Any(role => (role?.DefaultSkillIds ?? []).Contains(skill.Id, StringComparer.Ordinal));
            var isWeaponDefault = (pack.Weapons ?? []).Any(weapon => (weapon?.DefaultSkillIds ?? []).Contains(skill.Id, StringComparer.Ordinal));
            var requiredCopies = isWeaponDefault
                ? maxUnitsPerSide * 2
                : isRoleDefault ? maxUnitsPerSide : 1;
            if (skill.InventoryCopies < requiredCopies)
            {
                errors.Add(new(
                    "skill.inventoryCopies.insufficient",
                    $"pack.skills[{skill.Id}].inventoryCopies",
                    $"Skill '{skill.Id}' needs at least {requiredCopies} public instances to cover its default equipment slots."));
            }
        }

        return errors;
    }
}

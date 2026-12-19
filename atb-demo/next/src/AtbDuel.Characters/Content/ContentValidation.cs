namespace AtbDuel.Characters;

public sealed record ContentError(string Code, string Path, string Message);

/// <summary>Deterministic content validation (stable error codes; no wall clock, no culture).</summary>
public static class ContentValidation
{
    public static IReadOnlyList<ContentError> Validate(RoleCoreDefinition role, ShapeCatalog shapes)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(shapes);
        var errors = new List<ContentError>();
        var path = "role";
        if (string.IsNullOrWhiteSpace(role.Id)) errors.Add(new("role.id.empty", path + ".id", "Role id is required."));
        if (string.IsNullOrWhiteSpace(role.Name)) errors.Add(new("role.name.empty", path + ".name", "Role name is required."));
        if (string.IsNullOrWhiteSpace(role.Persona)) errors.Add(new("role.persona.empty", path + ".persona", "Role persona is required."));
        if (role.MaxHp <= 0) errors.Add(new("role.hp.invalid", path + ".maxHp", "MaxHp must be positive."));
        if (role.BaseTick <= 0) errors.Add(new("role.tick.invalid", path + ".baseTick", "BaseTick must be positive."));
        if (role.ResourceZoneInitialCapacity <= 0)
        {
            errors.Add(new("role.capacity.invalid", path + ".resourceZoneInitialCapacity", "Resource zone initial capacity must be positive."));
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

        if (!shapes.Contains(role.Shape)) errors.Add(new("role.shape.unknown", path + ".shape", "Role shape is not registered in the shape catalog."));
        if (!LiquidSemantics.IsRoleLiquid(role.Liquid))
        {
            errors.Add(new("role.liquid.invalid", path + ".liquid", "Role liquid must be Yin or Yang."));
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
        if (skill.Range <= 0) errors.Add(new("skill.range.invalid", path + ".range", "Skill range must be positive."));
        if (skill.Value <= 0) errors.Add(new("skill.value.invalid", path + ".value", "Skill value must be positive."));
        if (skill.MaxTargets < 1) errors.Add(new("skill.maxTargets.invalid", path + ".maxTargets", "Skill maxTargets must be at least 1."));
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
        if (!LiquidSemantics.IsRoleLiquid(producer.Liquid))
        {
            errors.Add(new("producer.liquid.invalid", path + ".liquid", "Producer liquid must be Yin or Yang."));
        }

        if (producer.OutputKind == ProducerOutputKind.Jar)
        {
            if (producer.Shape is not ShapeId shape)
            {
                errors.Add(new("producer.shape.required", path + ".shape", "Jar production requires a shape."));
            }
            else if (!shapes.Contains(shape))
            {
                errors.Add(new("producer.shape.unknown", path + ".shape", "Producer shape is not registered in the shape catalog."));
            }
        }
        else if (producer.Shape is not null)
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

        return errors;
    }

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

                var roleErrors = hasCategories
                    ? Validate(role, pack.Shapes, categoryIds)
                    : Validate(role, pack.Shapes);
                errors.AddRange(Prefix(roleErrors, $"roles[{i}]", "role"));
                if (!seenRoleIds.Add(role.Id ?? string.Empty))
                {
                    errors.Add(new("pack.role.duplicate", $"roles[{i}].id", "Duplicate role id in pack."));
                }
            }
        }

        var seenProducerIds = new HashSet<string>(StringComparer.Ordinal);
        if (pack.Producers is not null)
        {
            for (var i = 0; i < pack.Producers.Count; i++)
            {
                var producer = pack.Producers[i];
                if (producer is null)
                {
                    errors.Add(new("pack.producer.missing", $"producers[{i}]", "Producer definition must not be null."));
                    continue;
                }

                errors.AddRange(Prefix(Validate(producer, pack.Shapes), $"producers[{i}]", "producer"));
                if (!seenProducerIds.Add(producer.DefinitionId ?? string.Empty))
                {
                    errors.Add(new("pack.producer.duplicate", $"producers[{i}].definitionId", "Duplicate producer definition id in pack."));
                }
            }
        }

        var seenWorkbenchIds = new HashSet<string>(StringComparer.Ordinal);
        if (pack.Workbenches is not null)
        {
            for (var i = 0; i < pack.Workbenches.Count; i++)
            {
                var workbench = pack.Workbenches[i];
                if (workbench is null)
                {
                    errors.Add(new("pack.workbench.missing", $"workbenches[{i}]", "Workbench definition must not be null."));
                    continue;
                }

                errors.AddRange(Prefix(Validate(workbench, pack.Shapes), $"workbenches[{i}]", "workbench"));
                if (!seenWorkbenchIds.Add(workbench.DefinitionId ?? string.Empty))
                {
                    errors.Add(new("pack.workbench.duplicate", $"workbenches[{i}].definitionId", "Duplicate workbench definition id in pack."));
                }
            }
        }

        var seenOrderIds = new HashSet<string>(StringComparer.Ordinal);
        if (pack.Orders is not null)
        {
            for (var i = 0; i < pack.Orders.Count; i++)
            {
                var order = pack.Orders[i];
                if (order is null)
                {
                    errors.Add(new("pack.order.missing", $"orders[{i}]", "Order definition must not be null."));
                    continue;
                }

                errors.AddRange(Prefix(Validate(order, pack.Shapes), $"orders[{i}]", "order"));
                if (!seenOrderIds.Add(order.DefinitionId ?? string.Empty))
                {
                    errors.Add(new("pack.order.duplicate", $"orders[{i}].definitionId", "Duplicate order definition id in pack."));
                }
            }
        }

        if (pack.RoleKits is null)
        {
            errors.Add(new("pack.roleKits.missing", "roleKits", "Role kit definitions are required."));
        }
        else
        {
            var kitsByRole = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < pack.RoleKits.Count; i++)
            {
                var kit = pack.RoleKits[i];
                if (kit is null)
                {
                    errors.Add(new("pack.roleKit.missing", $"roleKits[{i}]", "Role kit definition must not be null."));
                    continue;
                }

                if (kitsByRole.TryGetValue(kit.RoleId ?? string.Empty, out var previous))
                {
                    errors.Add(new("pack.roleKit.duplicate", $"roleKits[{i}].roleId", $"Duplicate role kit for role '{kit.RoleId}' (first at roleKits[{previous}])."));
                }
                else
                {
                    kitsByRole[kit.RoleId ?? string.Empty] = i;
                }

                if (!seenRoleIds.Contains(kit.RoleId ?? string.Empty))
                {
                    errors.Add(new("pack.roleKit.role.unknown", $"roleKits[{i}].roleId", $"Role '{kit.RoleId}' is not declared in roles."));
                }

                if (!seenProducerIds.Contains(kit.ProducerId ?? string.Empty))
                {
                    errors.Add(new("pack.roleKit.producer.unknown", $"roleKits[{i}].producerId", $"Producer '{kit.ProducerId}' is not declared in producers."));
                }

                if (!seenWorkbenchIds.Contains(kit.WorkbenchId ?? string.Empty))
                {
                    errors.Add(new("pack.roleKit.workbench.unknown", $"roleKits[{i}].workbenchId", $"Workbench '{kit.WorkbenchId}' is not declared in workbenches."));
                }

                if (!seenOrderIds.Contains(kit.OrderId ?? string.Empty))
                {
                    errors.Add(new("pack.roleKit.order.unknown", $"roleKits[{i}].orderId", $"Order '{kit.OrderId}' is not declared in orders."));
                }
            }

            if (pack.Roles is not null)
            {
                for (var i = 0; i < pack.Roles.Count; i++)
                {
                    var roleId = pack.Roles[i]?.Id ?? string.Empty;
                    if (!kitsByRole.ContainsKey(roleId))
                    {
                        errors.Add(new("pack.roleKit.missing", $"roles[{i}].id", $"Role '{roleId}' has no explicit initial kit."));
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
        if (ruleset.UnitsPerSide <= 0) errors.Add(new("ruleset.unitsPerSide.invalid", "ruleset.unitsPerSide", "UnitsPerSide must be positive."));
        else if (ruleset.UnitsPerSide > ruleset.CellsPerSide)
        {
            errors.Add(new("ruleset.unitsPerSide.exceedsCells", "ruleset.unitsPerSide", "UnitsPerSide must not exceed CellsPerSide."));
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
        return errors;
    }
}

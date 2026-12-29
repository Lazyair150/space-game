namespace AtbDuel.Characters;

public static partial class ContentValidation
{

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

}

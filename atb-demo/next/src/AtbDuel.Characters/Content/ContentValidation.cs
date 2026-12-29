namespace AtbDuel.Characters;

public sealed record ContentError(string Code, string Path, string Message);

/// <summary>确定性内容校验（错误代码稳定，不依赖墙上时钟或区域性）。</summary>
public static partial class ContentValidation
{
    // Conservative input envelope for the fixed-point damage pipeline; not balance data.
    internal const int MaxCombatInput = 1_000_000;
    internal const int MaxHitCount = 64;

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

using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

public static partial class ContentPackV2Codec
{
    private static List<AttackAttributeGradeDefinition> ReadAttackAttributeGrades(JsonElement root, List<ContentError> errors)
    {
        var result = new List<AttackAttributeGradeDefinition>();
        if (!root.TryGetProperty("attackAttributeGrades", out var array))
            return result;
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", "$.attackAttributeGrades", "Property 'attackAttributeGrades' must be an array."));
            return result;
        }

        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.attackAttributeGrades[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Attack attribute grade mapping must be an object."));
                index++;
                continue;
            }
            var gradeText = ReadString(item, "grade", path, errors);
            var coefficient = ReadInt(item, "attributeCoefficientBasisPoints", path, errors);
            var grade = ParseEnum<AttackAttributeGrade>(gradeText, "attackGrade.grade.invalid", path + ".grade", errors);
            if (grade is AttackAttributeGrade parsedGrade && coefficient is int value)
                result.Add(new AttackAttributeGradeDefinition(parsedGrade, value));
            index++;
        }

        return result;
    }

    private static List<WeaponCategoryDefinition> ReadWeaponCategories(JsonElement root, List<ContentError> errors)
    {
        var result = new List<WeaponCategoryDefinition>();
        var array = ReadArray(root, "weaponCategories", "$", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.weaponCategories[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Weapon category definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            var defaultHitCount = item.TryGetProperty("defaultHitCount", out _)
                ? ReadInt(item, "defaultHitCount", path, errors)
                : null;
            IReadOnlyList<int>? defaultMultipliers = null;
            if (item.TryGetProperty("defaultSegmentMultipliersBasisPoints", out _))
                defaultMultipliers = ReadIntArray(item, "defaultSegmentMultipliersBasisPoints", path, errors);
            if (id is not null && name is not null)
            {
                result.Add(new WeaponCategoryDefinition(id, name, note, defaultHitCount, defaultMultipliers));
            }

            index++;
        }

        return result;
    }

    private static IReadOnlyList<int>? ReadIntArray(JsonElement item, string name, string path, List<ContentError> errors)
    {
        if (!item.TryGetProperty(name, out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + "." + name, $"Property '{name}' must be an array."));
            return null;
        }
        var result = new List<int>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
            {
                errors.Add(new ContentError("content.field.type", path + "." + name, $"Property '{name}' must contain integers."));
                return null;
            }
            result.Add(value);
        }
        return result;
    }

    private static List<WeaponDamageComponent>? ReadWeaponDamagePanel(
        JsonElement item, string path, List<ContentError> errors)
    {
        if (!item.TryGetProperty("damagePanel", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + ".damagePanel", "Property 'damagePanel' must be an array."));
            return null;
        }

        var result = new List<WeaponDamageComponent>();
        var index = 0;
        foreach (var entry in array.EnumerateArray())
        {
            var entryPath = $"{path}.damagePanel[{index}]";
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", entryPath, "Weapon damage component must be an object."));
                index++;
                continue;
            }
            var channelText = ReadString(entry, "channel", entryPath, errors);
            var amount = ReadInt(entry, "amount", entryPath, errors);
            var channel = ParseEnum<DamageChannel>(
                channelText, "weapon.damagePanel.channel.invalid", entryPath + ".channel", errors);
            if (channel is DamageChannel c && amount is int a)
            {
                result.Add(new WeaponDamageComponent(c, a));
            }
            index++;
        }
        return result;
    }

    private static List<WeaponDefinition> ReadWeapons(
        JsonElement root,
        IReadOnlyList<WeaponCategoryDefinition> categories,
        IReadOnlyList<AttackAttributeGradeDefinition> attackGrades,
        List<ContentError> errors)
    {
        var result = new List<WeaponDefinition>();
        var array = ReadArray(root, "weapons", "$", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.weapons[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Weapon definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var category = ReadString(item, "category", path, errors);
            var categoryDefaults = category is null
                ? null
                : categories.FirstOrDefault(entry => string.Equals(entry.Id, category, StringComparison.Ordinal));
            var hitCountInherited = !item.TryGetProperty("hitCount", out _);
            var hitCount = hitCountInherited && categoryDefaults?.DefaultHitCount is int categoryHitCount
                ? categoryHitCount
                : ReadInt(item, "hitCount", path, errors);
            var range = ReadInt(item, "range", path, errors);
            var targetModeText = ReadString(item, "targetMode", path, errors);
            var canSelectTargetsBehindUnits = item.TryGetProperty("canSelectTargetsBehindUnits", out _)
                ? ReadBool(item, "canSelectTargetsBehindUnits", path, errors)
                : true;
            var patternWidth = item.TryGetProperty("patternWidth", out _)
                ? ReadInt(item, "patternWidth", path, errors)
                : 1;
            var affectedText = ReadNullableString(item, "affected", path, errors);
            var affected = affectedText is null
                ? (PatternAffectedSide?)null
                : ParseEnum<PatternAffectedSide>(affectedText, "weapon.affected.invalid", path + ".affected", errors);
            var requiresOccupant = item.TryGetProperty("requiresOccupant", out _)
                ? ReadBool(item, "requiresOccupant", path, errors)
                : true;
            var centerAnchored = item.TryGetProperty("centerAnchored", out _)
                ? ReadBool(item, "centerAnchored", path, errors)
                : false;
            var blockerText = ReadNullableString(item, "blocker", path, errors);
            var blocker = blockerText is null
                ? (PatternBlockerRule?)null
                : ParseEnum<PatternBlockerRule>(blockerText, "weapon.blocker.invalid", path + ".blocker", errors);
            var tickModifier = ReadInt(item, "tickModifier", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var attackKindText = ReadNullableString(item, "attackKind", path, errors);
            var attackKind = attackKindText is null
                ? WeaponAttackKind.Physical
                : ParseEnum<WeaponAttackKind>(attackKindText, "weapon.attackKind.invalid", path + ".attackKind", errors);
            var attributeGradeText = ReadNullableString(item, "attributeGrade", path, errors);
            var attributeGrade = attributeGradeText is null
                ? (AttackAttributeGrade?)null
                : ParseEnum<AttackAttributeGrade>(attributeGradeText, "weapon.attributeGrade.invalid", path + ".attributeGrade", errors);
            var physicalCoefficient = item.TryGetProperty("physicalCoefficientBasisPoints", out _)
                ? ReadInt(item, "physicalCoefficientBasisPoints", path, errors)
                : 500;
            var magicCoefficient = item.TryGetProperty("magicCoefficientBasisPoints", out _)
                ? ReadInt(item, "magicCoefficientBasisPoints", path, errors)
                : 0;
            if (attributeGrade is AttackAttributeGrade selectedGrade)
            {
                var mapping = attackGrades.FirstOrDefault(entry => entry.Grade == selectedGrade);
                if (mapping is null)
                    errors.Add(new ContentError("weapon.attributeGrade.mapping.missing", path + ".attributeGrade", $"No coefficient mapping is declared for grade '{selectedGrade}'."));
                else if (attackKind == WeaponAttackKind.Magic)
                    magicCoefficient = mapping.AttributeCoefficientBasisPoints;
                else
                    physicalCoefficient = mapping.AttributeCoefficientBasisPoints;
            }
            var panel = ReadWeaponDamagePanel(item, path, errors);
            IReadOnlyList<int>? segmentMultipliers = null;
            var segmentMultipliersInherited = !item.TryGetProperty("segmentMultipliersBasisPoints", out _)
                && categoryDefaults?.DefaultSegmentMultipliersBasisPoints is { } categoryMultipliers
                && hitCount is int effectiveHitCount
                && categoryMultipliers.Count == effectiveHitCount;
            if (item.TryGetProperty("segmentMultipliersBasisPoints", out _))
            {
                segmentMultipliers = ReadIntArray(item, "segmentMultipliersBasisPoints", path, errors);
            }
            else if (segmentMultipliersInherited)
            {
                segmentMultipliers = categoryDefaults!.DefaultSegmentMultipliersBasisPoints;
            }
            if (panel is null && !item.TryGetProperty("damagePanel", out _))
            {
                var legacyDamage = ReadInt(item, "damagePerHit", path, errors);
                if (legacyDamage is int legacy)
                {
                    panel = [new WeaponDamageComponent(DamageChannel.Strike, legacy)];
                }
            }
            var targetMode = ParseEnum<WeaponTargetMode>(
                targetModeText, "weapon.targetMode.invalid", path + ".targetMode", errors);
            if (id is null || name is null || category is null || hitCount is null || panel is null
                || range is null || tickModifier is null || skillSlotCapacity is null
                || skillSlotCapacity < 0 || physicalCoefficient is null || magicCoefficient is null
                || (targetModeText is not null && targetMode is null)
                || canSelectTargetsBehindUnits is null
                || patternWidth is null || patternWidth < 1
                || (affectedText is not null && affected is null)
                || requiresOccupant is null
                || centerAnchored is null
                || (blockerText is not null && blocker is null)
                || (attackKindText is not null && attackKind is null)
                || (attributeGradeText is not null && attributeGrade is null)
                || (attributeGrade is not null && (attackGrades.FirstOrDefault(entry => entry.Grade == attributeGrade.Value) is null))
                || (item.TryGetProperty("segmentMultipliersBasisPoints", out _) && segmentMultipliers is null))
            {
                index++;
                continue;
            }

            result.Add(new WeaponDefinition(
                id,
                name,
                category,
                hitCount.Value,
                range.Value,
                targetMode ?? WeaponTargetMode.Single,
                tickModifier.Value,
                panel,
                attackKind ?? WeaponAttackKind.Physical,
                physicalCoefficient.Value,
                magicCoefficient.Value,
                note,
                skillSlotCapacity.Value,
                segmentMultipliers,
                hitCountInherited,
                segmentMultipliersInherited,
                canSelectTargetsBehindUnits.Value,
                attributeGrade,
                patternWidth.Value,
                affected,
                requiresOccupant.Value,
                centerAnchored.Value,
                blocker));
            index++;
        }

        return result;
    }

    private static List<SkillEffectComponent>? ReadSkillEffects(
        JsonElement item, string path, List<ContentError> errors)
    {
        if (!item.TryGetProperty("effects", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + ".effects", "Property 'effects' must be an array."));
            return null;
        }

        var result = new List<SkillEffectComponent>();
        var index = 0;
        foreach (var entry in array.EnumerateArray())
        {
            var entryPath = $"{path}.effects[{index}]";
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", entryPath, "Skill effect must be an object."));
                index++;
                continue;
            }
            var channelText = ReadNullableString(entry, "channel", entryPath, errors);
            var channel = channelText is null
                ? (DamageChannel?)null
                : ParseEnum<DamageChannel>(channelText, "skill.effect.channel.invalid", entryPath + ".channel", errors);
            var amount = ReadInt(entry, "amount", entryPath, errors);
            if (amount is int value && (channelText is null || channel is not null))
            {
                result.Add(new SkillEffectComponent(channel, value));
            }
            index++;
        }
        return result;
    }

    private static IReadOnlyList<SkillPowerTierDefinition>? ReadSkillPowerTiers(
        JsonElement skill, string path, IReadOnlyList<AttackAttributeGradeDefinition> attackGrades, List<ContentError> errors)
    {
        if (!skill.TryGetProperty("powerTiers", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + ".powerTiers", "Property 'powerTiers' must be an array."));
            return null;
        }

        var result = new List<SkillPowerTierDefinition>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var tierPath = $"{path}.powerTiers[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", tierPath, "Skill power tier must be an object."));
                index++;
                continue;
            }
            var level = ReadInt(item, "level", tierPath, errors);
            var value = ReadInt(item, "value", tierPath, errors);
            var maxTargets = ReadInt(item, "maxTargets", tierPath, errors);
            var range = ReadInt(item, "range", tierPath, errors);
            var jars = ReadInt(item, "minimumTotalJars", tierPath, errors);
            var effectText = ReadString(item, "effect", tierPath, errors);
            // 新内容只写 affected；旧内容仍可写 targetSide，二者都不存在时报错。
            var sideText = ReadNullableString(item, "targetSide", tierPath, errors);
            var targetModeText = ReadString(item, "targetMode", tierPath, errors);
            var allowSelf = ReadBool(item, "allowSelf", tierPath, errors);
            var canSelectTargetsBehindUnits = item.TryGetProperty("canSelectTargetsBehindUnits", out _)
                ? ReadBool(item, "canSelectTargetsBehindUnits", tierPath, errors)
                : true;
            var patternWidth = item.TryGetProperty("patternWidth", out _)
                ? ReadInt(item, "patternWidth", tierPath, errors)
                : 1;
            var affectedText = ReadNullableString(item, "affected", tierPath, errors);
            var affected = affectedText is null
                ? (PatternAffectedSide?)null
                : ParseEnum<PatternAffectedSide>(affectedText, "skill.affected.invalid", tierPath + ".affected", errors);
            var requiresOccupant = item.TryGetProperty("requiresOccupant", out _)
                ? ReadBool(item, "requiresOccupant", tierPath, errors)
                : true;
            var centerAnchored = item.TryGetProperty("centerAnchored", out _)
                ? ReadBool(item, "centerAnchored", tierPath, errors)
                : false;
            var blockerText = ReadNullableString(item, "blocker", tierPath, errors);
            var blocker = blockerText is null
                ? (PatternBlockerRule?)null
                : ParseEnum<PatternBlockerRule>(blockerText, "skill.blocker.invalid", tierPath + ".blocker", errors);
            var attackKindText = ReadNullableString(item, "attackKind", tierPath, errors);
            var attackKind = attackKindText is null
                ? (SkillAttackKind?)null
                : ParseEnum<SkillAttackKind>(attackKindText, "skill.attackKind.invalid", tierPath + ".attackKind", errors);
            var attributeGradeText = ReadNullableString(item, "attributeGrade", tierPath, errors);
            var attributeGrade = attributeGradeText is null
                ? (AttackAttributeGrade?)null
                : ParseEnum<AttackAttributeGrade>(attributeGradeText, "skill.attributeGrade.invalid", tierPath + ".attributeGrade", errors);
            var attributeCoefficient = item.TryGetProperty("attributeCoefficientBasisPoints", out _)
                ? ReadInt(item, "attributeCoefficientBasisPoints", tierPath, errors)
                : 0;
            if (attributeGrade is AttackAttributeGrade selectedGrade)
            {
                var mapping = attackGrades.FirstOrDefault(entry => entry.Grade == selectedGrade);
                if (mapping is null)
                    errors.Add(new ContentError("skill.attributeGrade.mapping.missing", tierPath + ".attributeGrade", $"No coefficient mapping is declared for grade '{selectedGrade}'."));
                else
                    attributeCoefficient = mapping.AttributeCoefficientBasisPoints;
            }
            var hitCount = item.TryGetProperty("hitCount", out _)
                ? ReadInt(item, "hitCount", tierPath, errors)
                : 1;
            var segmentMultipliers = item.TryGetProperty("segmentMultipliersBasisPoints", out _)
                ? ReadIntArray(item, "segmentMultipliersBasisPoints", tierPath, errors)
                : null;
            var effects = ReadSkillEffects(item, tierPath, errors);
            var effect = ParseEnum<SkillEffect>(effectText, "skill.effect.invalid", tierPath + ".effect", errors);
            SkillTargetSide? side;
            if (sideText is not null)
                side = ParseEnum<SkillTargetSide>(sideText, "skill.targetSide.invalid", tierPath + ".targetSide", errors);
            else if (affected is PatternAffectedSide declaredAffected)
                side = declaredAffected == PatternAffectedSide.Ally ? SkillTargetSide.Ally : SkillTargetSide.Enemy;
            else
            {
                errors.Add(new ContentError("skill.targetSide.required", tierPath + ".targetSide",
                    "Either 'affected' or legacy 'targetSide' must be declared."));
                side = null;
            }
            var targetMode = ParseEnum<WeaponTargetMode>(targetModeText, "skill.targetMode.invalid", tierPath + ".targetMode", errors);
            if (level is int l && value is int v && maxTargets is int m && range is int r && jars is int j
                && allowSelf is bool allow && canSelectTargetsBehindUnits is bool canSelectBehind
                && patternWidth is int patternWidthValue && patternWidthValue >= 1
                && requiresOccupant is bool requiresOccupantValue
                && centerAnchored is bool centerAnchoredValue
                && (affectedText is null || affected is not null)
                && (blockerText is null || blocker is not null)
                && effect is SkillEffect e && side is SkillTargetSide ts
                && targetMode is WeaponTargetMode mode && attributeCoefficient is int coefficient
                && hitCount is int hits
                && (attackKindText is null || attackKind is not null)
                && (attributeGradeText is null || attributeGrade is not null)
                && (attributeGrade is null || attackGrades.Any(entry => entry.Grade == attributeGrade.Value))
                && (!item.TryGetProperty("segmentMultipliersBasisPoints", out _) || segmentMultipliers is not null))
            {
                result.Add(new SkillPowerTierDefinition(
                    l, j, v, m, r, e, ts, mode, allow, effects,
                    attackKind, coefficient, hits, segmentMultipliers, canSelectBehind, attributeGrade,
                    patternWidthValue, affected, requiresOccupantValue, centerAnchoredValue, blocker));
            }
            index++;
        }
        return result;
    }

    private static List<SkillDefinition> ReadSkills(
        JsonElement root, IReadOnlyList<AttackAttributeGradeDefinition> attackGrades, List<ContentError> errors)
    {
        var result = new List<SkillDefinition>();
        var array = ReadArray(root, "skills", "$", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.skills[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Skill definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var category = ReadString(item, "category", path, errors);
            var kindText = ReadNullableString(item, "kind", path, errors);
            var kind = ParseEnum<SkillKind>(kindText, "skill.kind.invalid", path + ".kind", errors);
            var note = ReadNullableString(item, "note", path, errors);
            var powerTiers = ReadSkillPowerTiers(item, path, attackGrades, errors);
            var hasExclusive = item.TryGetProperty("exclusiveRoleIds", out _);
            var exclusiveRoleIds = hasExclusive ? ReadStringArray(item, "exclusiveRoleIds", path, errors) : null;
            if (id is null || name is null || category is null || powerTiers is null
                || (kindText is not null && kind is null)
                || (hasExclusive && exclusiveRoleIds is null))
            {
                index++;
                continue;
            }

            result.Add(new SkillDefinition(id, name, category, kind ?? SkillKind.Weapon, note, powerTiers, exclusiveRoleIds));
            index++;
        }

        return result;
    }
}

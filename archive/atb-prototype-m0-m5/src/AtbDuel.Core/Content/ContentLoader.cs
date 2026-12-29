using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtbDuel.Core.Content;

internal static class ContentLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.Strict,
    };

    public static ContentLoadResult LoadFromFile(string path)
    {
        if (!File.Exists(path))
        {
            return new ContentLoadResult(
                null,
                ImmutableArray.Create(new ContentError(ContentErrorCode.InvalidJson, "$", $"内容文件不存在：{path}")));
        }

        return LoadFromJson(File.ReadAllText(path));
    }

    public static ContentLoadResult LoadFromJson(string json)
    {
        ContentPackInput? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ContentPackInput>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new ContentLoadResult(
                null,
                ImmutableArray.Create(new ContentError(ContentErrorCode.InvalidJson, "$", ex.Message)));
        }

        if (dto is null)
        {
            return new ContentLoadResult(
                null,
                ImmutableArray.Create(new ContentError(ContentErrorCode.InvalidJson, "$", "内容 JSON 为空。")));
        }

        return LoadFromInput(dto);
    }

    internal static ContentLoadResult LoadFromInput(ContentPackInput dto)
    {
        var errors = new List<ContentError>();

        if (string.IsNullOrWhiteSpace(dto.ContentVersion))
            errors.Add(new ContentError(ContentErrorCode.MissingContentVersion, "$.contentVersion", "contentVersion 不能为空。"));

        var ruleset = ValidateRuleset(dto.Ruleset, errors);
        var categories = ValidateCategories(dto.Categories, errors);
        var categoryIds = categories.Select(x => x.Id).ToHashSet();
        var characters = ValidateCharacters(dto.Characters, categoryIds, errors);
        var weapons = ValidateWeapons(dto.Weapons, categoryIds, errors);
        var skills = ValidateSkills(dto.Skills, categoryIds, errors);

        if (errors.Count > 0 || ruleset is null)
            return new ContentLoadResult(null, errors.ToImmutableArray());

        var content = new DuelContent(
            dto.ContentVersion!.Trim(),
            ruleset,
            categories.ToImmutableArray(),
            characters.ToImmutableArray(),
            weapons.ToImmutableArray(),
            skills.ToImmutableArray());

        ValidatePoolSizeAndFeasibility(content, errors);
        if (errors.Count > 0)
            return new ContentLoadResult(null, errors.ToImmutableArray());

        return new ContentLoadResult(content, ImmutableArray<ContentError>.Empty);
    }

    private static Ruleset? ValidateRuleset(RulesetInput? dto, List<ContentError> errors)
    {
        if (dto is null)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidRuleset, "$.ruleset", "ruleset 缺失。"));
            return null;
        }

        var cells = dto.CellsPerSide ?? 0;
        var units = dto.UnitsPerSide ?? 0;
        var hand = dto.HandSize ?? 0;
        var weapons = dto.WeaponsPerUnit ?? 0;
        var ok = true;

        if (cells < 1)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidRuleset, "$.ruleset.cellsPerSide", "cellsPerSide 必须 >= 1。"));
            ok = false;
        }

        if (units < 1)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidRuleset, "$.ruleset.unitsPerSide", "unitsPerSide 必须 >= 1。"));
            ok = false;
        }

        if (cells >= 1 && units >= 1 && units != cells)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidRuleset, "$.ruleset", "v1 规则集要求 unitsPerSide 等于 cellsPerSide（双方各占满己方全部格位）。"));
            ok = false;
        }

        if (hand < units || hand < 1)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidRuleset, "$.ruleset.handSize", "handSize 必须 >= unitsPerSide 且 >= 1。"));
            ok = false;
        }

        if (weapons != 2)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidRuleset, "$.ruleset.weaponsPerUnit", "v1 规则要求每单位恰好 2 把武器（当前/后备）。"));
            ok = false;
        }

        return ok ? new Ruleset(cells, units, hand, weapons) : null;
    }

    private static List<CategoryDef> ValidateCategories(List<CategoryInput>? list, List<ContentError> errors)
    {
        var result = new List<CategoryDef>();
        if (list is null || list.Count == 0)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidCategory, "$.categories", "categories 不能为空。"));
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var path = $"$.categories[{i}]";
            if (item is null)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCategory, path, "类别项为空。"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCategory, path, "类别 id 与 name 不能为空。"));
                continue;
            }

            if (!seen.Add(item.Id))
            {
                errors.Add(new ContentError(ContentErrorCode.DuplicateId, path + ".id", $"类别 id 重复：{item.Id}"));
                continue;
            }

            result.Add(new CategoryDef(new CategoryId(item.Id), item.Name, item.Note));
        }

        return result;
    }

    private static List<CharacterDef> ValidateCharacters(
        List<CharacterInput>? list,
        HashSet<CategoryId> categoryIds,
        List<ContentError> errors)
    {
        var result = new List<CharacterDef>();
        if (list is null || list.Count == 0)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, "$.characters", "characters 不能为空。"));
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var path = $"$.characters[{i}]";
            if (item is null)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, path, "角色项为空。"));
                continue;
            }

            var ok = true;
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, path, "角色 id 与 name 不能为空。"));
                ok = false;
            }
            else if (!seen.Add(item.Id))
            {
                errors.Add(new ContentError(ContentErrorCode.DuplicateId, path + ".id", $"角色 id 重复：{item.Id}"));
                ok = false;
            }

            if ((item.MaxHp ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, path + ".maxHp", "maxHp 必须 >= 1。"));
                ok = false;
            }

            if ((item.BaseTick ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, path + ".baseTick", "baseTick 必须 >= 1。"));
                ok = false;
            }

            var allowed = ImmutableArray.CreateBuilder<CategoryId>();
            if (item.AllowedCategories is null || item.AllowedCategories.Count == 0)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, path + ".allowedCategories", "至少需要 1 个可用武器类别。"));
                ok = false;
            }
            else
            {
                var seenCats = new HashSet<string>(StringComparer.Ordinal);
                for (var j = 0; j < item.AllowedCategories.Count; j++)
                {
                    var raw = item.AllowedCategories[j];
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, $"{path}.allowedCategories[{j}]", "类别引用为空。"));
                        ok = false;
                        continue;
                    }

                    if (!seenCats.Add(raw))
                    {
                        errors.Add(new ContentError(ContentErrorCode.InvalidCharacter, $"{path}.allowedCategories[{j}]", $"角色可用类别重复：{raw}"));
                        ok = false;
                        continue;
                    }

                    var id = new CategoryId(raw);
                    if (!categoryIds.Contains(id))
                    {
                        errors.Add(new ContentError(ContentErrorCode.UnknownReference, $"{path}.allowedCategories[{j}]", $"未知武器类别：{raw}"));
                        ok = false;
                        continue;
                    }

                    allowed.Add(id);
                }
            }

            if (ok)
            {
                result.Add(new CharacterDef(
                    new CharacterId(item.Id!),
                    item.Name!,
                    item.Persona ?? string.Empty,
                    item.MaxHp!.Value,
                    item.BaseTick!.Value,
                    allowed.ToImmutable()));
            }
        }

        return result;
    }

    private static List<WeaponDef> ValidateWeapons(
        List<WeaponInput>? list,
        HashSet<CategoryId> categoryIds,
        List<ContentError> errors)
    {
        var result = new List<WeaponDef>();
        if (list is null || list.Count == 0)
        {
            errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, "$.weapons", "weapons 不能为空。"));
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var path = $"$.weapons[{i}]";
            if (item is null)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path, "武器项为空。"));
                continue;
            }

            var ok = true;
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path, "武器 id 与 name 不能为空。"));
                ok = false;
            }
            else if (!seen.Add(item.Id))
            {
                errors.Add(new ContentError(ContentErrorCode.DuplicateId, path + ".id", $"武器 id 重复：{item.Id}"));
                ok = false;
            }

            CategoryId category = default;
            if (string.IsNullOrWhiteSpace(item.Category) || !categoryIds.Contains(new CategoryId(item.Category)))
            {
                errors.Add(new ContentError(ContentErrorCode.UnknownReference, path + ".category", $"未知武器类别：{item.Category}"));
                ok = false;
            }
            else
            {
                category = new CategoryId(item.Category);
            }

            if ((item.HitCount ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path + ".hitCount", "hitCount 必须 >= 1。"));
                ok = false;
            }

            if ((item.DamagePerHit ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path + ".damagePerHit", "damagePerHit 必须 >= 1。"));
                ok = false;
            }

            if ((item.Range ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path + ".range", "range 必须 >= 1。"));
                ok = false;
            }

            if (!TryParseEnum(item.TargetMode, out TargetMode mode))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path + ".targetMode", $"无效目标模式：{item.TargetMode}"));
                ok = false;
            }

            if (item.TickModifier is null)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidWeapon, path + ".tickModifier", "tickModifier 缺失。"));
                ok = false;
            }

            if (ok)
            {
                result.Add(new WeaponDef(
                    new WeaponDefId(item.Id!),
                    item.Name!,
                    category,
                    item.HitCount!.Value,
                    item.DamagePerHit!.Value,
                    item.Range!.Value,
                    mode,
                    item.TickModifier!.Value,
                    item.Weight,
                    item.Note));
            }
        }

        return result;
    }

    private static List<SkillDef> ValidateSkills(
        List<SkillInput>? list,
        HashSet<CategoryId> categoryIds,
        List<ContentError> errors)
    {
        var result = new List<SkillDef>();
        if (list is null)
            return result;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var seenCategories = new HashSet<CategoryId>();
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var path = $"$.skills[{i}]";
            if (item is null)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path, "技能项为空。"));
                continue;
            }

            var ok = true;
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path, "技能 id 与 name 不能为空。"));
                ok = false;
            }
            else if (!seen.Add(item.Id))
            {
                errors.Add(new ContentError(ContentErrorCode.DuplicateId, path + ".id", $"技能 id 重复：{item.Id}"));
                ok = false;
            }

            CategoryId category = default;
            if (string.IsNullOrWhiteSpace(item.Category) || !categoryIds.Contains(new CategoryId(item.Category)))
            {
                errors.Add(new ContentError(ContentErrorCode.UnknownReference, path + ".category", $"未知武器类别：{item.Category}"));
                ok = false;
            }
            else
            {
                category = new CategoryId(item.Category);
                if (!seenCategories.Add(category))
                {
                    errors.Add(new ContentError(ContentErrorCode.DuplicateSkillForCategory, path + ".category", $"类别 {item.Category} 定义了多个技能。"));
                    ok = false;
                }
            }

            if (!TryParseEnum(item.Effect, out EffectKind effect))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path + ".effect", $"无效效果种类：{item.Effect}"));
                ok = false;
            }

            if (!TryParseEnum(item.TargetSide, out TargetSide side))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path + ".targetSide", $"无效目标阵营：{item.TargetSide}"));
                ok = false;
            }

            if (!TryParseEnum(item.TargetMode, out TargetMode mode))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path + ".targetMode", $"无效目标模式：{item.TargetMode}"));
                ok = false;
            }

            if ((item.Range ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path + ".range", "range 必须 >= 1。"));
                ok = false;
            }

            if ((item.Value ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path + ".value", "value 必须 >= 1。"));
                ok = false;
            }

            if ((item.MaxTargets ?? 0) < 1)
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkill, path + ".maxTargets", "maxTargets 必须 >= 1。"));
                ok = false;
            }

            if (ok && ((effect == EffectKind.Damage && side != TargetSide.Enemy) ||
                       (effect == EffectKind.Heal && side != TargetSide.Ally)))
            {
                errors.Add(new ContentError(ContentErrorCode.InvalidSkillTargeting, path, "伤害技能只能作用于敌方，治疗技能只能作用于己方。"));
                ok = false;
            }

            if (ok)
            {
                result.Add(new SkillDef(
                    new SkillId(item.Id!),
                    category,
                    item.Name!,
                    effect,
                    side,
                    item.Range!.Value,
                    mode,
                    item.Value!.Value,
                    item.MaxTargets!.Value,
                    item.AllowSelf,
                    item.Note));
            }
        }

        return result;
    }

    private static void ValidatePoolSizeAndFeasibility(DuelContent content, List<ContentError> errors)
    {
        var ruleset = content.Ruleset;
        if (ruleset.HandSize * 2 > content.Characters.Length)
        {
            errors.Add(new ContentError(
                ContentErrorCode.TooFewCharacters,
                "$.characters",
                $"角色池至少需要 {ruleset.HandSize * 2} 名角色，当前 {content.Characters.Length} 名。"));
            return;
        }

        var combination = new List<CharacterDef>();
        var feasible = true;
        var failed = ImmutableArray<CharacterId>.Empty;

        void Search(int start)
        {
            if (!feasible)
                return;

            if (combination.Count == ruleset.UnitsPerSide)
            {
                if (!CanEquip(content, combination))
                {
                    feasible = false;
                    failed = combination.Select(c => c.Id).ToImmutableArray();
                }

                return;
            }

            for (var i = start; i < content.Characters.Length && feasible; i++)
            {
                combination.Add(content.Characters[i]);
                Search(i + 1);
                combination.RemoveAt(combination.Count - 1);
            }
        }

        Search(0);
        if (!feasible)
        {
            errors.Add(new ContentError(
                ContentErrorCode.InfeasibleEquipment,
                "$.characters",
                $"以下角色组合无法配齐互不重复的合法武器：{string.Join(", ", failed)}"));
        }
    }

    private static bool CanEquip(DuelContent content, IReadOnlyList<CharacterDef> characters)
    {
        var pairOptions = new List<List<(WeaponDefId First, WeaponDefId Second)>>();
        foreach (var character in characters)
        {
            var eligible = content.Weapons
                .Where(w => character.AllowedCategories.Contains(w.Category))
                .Select(w => w.Id)
                .ToList();

            var pairs = new List<(WeaponDefId, WeaponDefId)>();
            for (var i = 0; i < eligible.Count; i++)
            {
                for (var j = i + 1; j < eligible.Count; j++)
                    pairs.Add((eligible[i], eligible[j]));
            }

            if (pairs.Count == 0)
                return false;

            pairOptions.Add(pairs);
        }

        pairOptions.Sort((a, b) => a.Count.CompareTo(b.Count));
        var used = new HashSet<WeaponDefId>();

        bool Assign(int index)
        {
            if (index == pairOptions.Count)
                return true;

            foreach (var (first, second) in pairOptions[index])
            {
                if (!used.Add(first))
                    continue;
                if (!used.Add(second))
                {
                    used.Remove(first);
                    continue;
                }

                if (Assign(index + 1))
                    return true;

                used.Remove(second);
                used.Remove(first);
            }

            return false;
        }

        return Assign(0);
    }

    private static bool TryParseEnum<T>(string? text, out T value) where T : struct, Enum
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (!Enum.TryParse(text, ignoreCase: true, out value))
            return false;
        return Enum.IsDefined(value);
    }
}

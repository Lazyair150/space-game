using AtbDuel.Contracts;
using AtbDuel.Runtime;

namespace AtbDuel.ContentTool;

/// <summary>
/// 内容包离线分析：权威校验复用 Runtime 的 DuelSession.TryCreate（与宿主同一入口），
/// 额外提供配平汇总与全部角色组合的武器配齐枚举，供内容调优定位问题。
/// 本工具只依赖 Contracts + Runtime，不接触 Core 内部类型。
/// </summary>
public static class ContentAnalyzer
{
    private const int InfeasibleSampleLimit = 10;

    public static ContentAnalysisReport Analyze(DuelContentPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);

        var valid = DuelSession.TryCreate(pack, 0, out var session, out var createErrors);
        string? contentHash = null;
        if (valid && session is not null)
            contentHash = session.GetSnapshot(DuelSide.Player0).ContentHash;

        var categories = SafeList(pack.Categories);
        var characters = SafeList(pack.Characters);
        var weapons = SafeList(pack.Weapons);
        var skills = SafeList(pack.Skills);
        var errors = valid ? Array.Empty<DuelError>() : createErrors.ToArray();

        var weaponBalances = weapons
            .Select(weapon => new WeaponBalance(
                weapon.Id,
                weapon.Name,
                weapon.Category,
                weapon.HitCount,
                weapon.DamagePerHit,
                weapon.HitCount * weapon.DamagePerHit,
                weapon.Range,
                weapon.TargetMode,
                weapon.TickModifier,
                weapon.Weight))
            .OrderBy(item => item.Category, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToArray();

        var categoryBalances = categories
            .Select(category =>
            {
                var categoryWeapons = weapons.Where(weapon => weapon.Category == category.Id).ToArray();
                var coverage = characters.Count(character =>
                    character.AllowedCategories is not null && character.AllowedCategories.Contains(category.Id));
                var skill = skills.FirstOrDefault(item => item.Category == category.Id);
                return new CategoryBalance(
                    category.Id,
                    category.Name,
                    categoryWeapons.Length,
                    coverage,
                    categoryWeapons.Length == 0 ? null : categoryWeapons.Min(weapon => weapon.Range),
                    categoryWeapons.Length == 0 ? null : categoryWeapons.Max(weapon => weapon.Range),
                    categoryWeapons.Length == 0
                        ? 0
                        : Math.Round(
                            categoryWeapons.Average(weapon => (double)weapon.HitCount * weapon.DamagePerHit),
                            2,
                            MidpointRounding.AwayFromZero),
                    categoryWeapons
                        .Select(weapon => weapon.TargetMode.ToString())
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(mode => mode, StringComparer.Ordinal)
                        .ToArray(),
                    categoryWeapons.Length == 0 ? null : categoryWeapons.Min(weapon => weapon.TickModifier),
                    categoryWeapons.Length == 0 ? null : categoryWeapons.Max(weapon => weapon.TickModifier),
                    skill?.Id,
                    skill?.Name,
                    skill?.Effect,
                    skill?.TargetMode,
                    skill?.Value,
                    skill?.MaxTargets);
            })
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .ToArray();

        var characterBalances = characters
            .Select(character =>
            {
                var allowed = character.AllowedCategories is null
                    ? Array.Empty<string>()
                    : character.AllowedCategories
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();
                var allowedSet = allowed.ToHashSet(StringComparer.Ordinal);
                var eligible = weapons.Where(weapon => allowedSet.Contains(weapon.Category)).ToArray();
                var best = eligible
                    .OrderByDescending(weapon => weapon.HitCount * weapon.DamagePerHit)
                    .ThenBy(weapon => weapon.Id, StringComparer.Ordinal)
                    .FirstOrDefault();
                return new CharacterBalance(
                    character.Id,
                    character.Name,
                    character.MaxHp,
                    character.BaseTick,
                    allowed,
                    eligible.Length,
                    best is null ? null : best.HitCount * best.DamagePerHit,
                    best?.Id);
            })
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .ToArray();

        return new ContentAnalysisReport(
            valid,
            DuelApiVersion.Version,
            pack.ContentVersion,
            contentHash,
            pack.Ruleset,
            new ContentCounts(categories.Count, characters.Count, weapons.Count, skills.Count),
            TryEnumerateCombinations(pack),
            categoryBalances,
            weaponBalances,
            characterBalances,
            errors);
    }

    private static IReadOnlyList<T> SafeList<T>(IReadOnlyList<T>? items) where T : class =>
        items is null ? [] : items.Where(item => item is not null).ToArray();

    /// <summary>
    /// 枚举全部上场角色组合，检查每组能否各配 2 把互不重复且符合可用类别的武器。
    /// 与内容包硬约束一致；数据缺失或规则集不满足 v1（weaponsPerUnit != 2）时跳过并返回 null。
    /// </summary>
    private static ComboFeasibility? TryEnumerateCombinations(DuelContentPack pack)
    {
        var ruleset = pack.Ruleset;
        if (ruleset is null || ruleset.UnitsPerSide < 1 || ruleset.WeaponsPerUnit != 2)
            return null;

        var characters = SafeList(pack.Characters);
        var weapons = SafeList(pack.Weapons);
        if (characters.Count < ruleset.UnitsPerSide)
            return new ComboFeasibility(0, 0, []);

        var eligibleByCharacter = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var character in characters)
        {
            if (string.IsNullOrWhiteSpace(character.Id) || character.AllowedCategories is null)
                return null;
            var allowed = character.AllowedCategories
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToHashSet(StringComparer.Ordinal);
            var eligible = weapons
                .Where(weapon => !string.IsNullOrWhiteSpace(weapon.Id) && allowed.Contains(weapon.Category))
                .Select(weapon => weapon.Id)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (!eligibleByCharacter.TryAdd(character.Id, eligible))
                return null;
        }

        long total = 0;
        long feasible = 0;
        var samples = new List<string>();
        var chosen = new List<string>(ruleset.UnitsPerSide);

        void Search(int start)
        {
            if (chosen.Count == ruleset.UnitsPerSide)
            {
                total++;
                if (CanEquipDistinctPairs(chosen, eligibleByCharacter))
                {
                    feasible++;
                }
                else if (samples.Count < InfeasibleSampleLimit)
                {
                    samples.Add(string.Join(",", chosen));
                }

                return;
            }

            for (var i = start; i < characters.Count; i++)
            {
                chosen.Add(characters[i].Id);
                Search(i + 1);
                chosen.RemoveAt(chosen.Count - 1);
            }
        }

        Search(0);
        return new ComboFeasibility(total, feasible, samples);
    }

    private static bool CanEquipDistinctPairs(
        IReadOnlyList<string> chosenCharacters,
        IReadOnlyDictionary<string, string[]> eligibleByCharacter)
    {
        var pairOptions = new List<List<(string First, string Second)>>(chosenCharacters.Count);
        foreach (var characterId in chosenCharacters)
        {
            var eligible = eligibleByCharacter[characterId];
            var pairs = new List<(string, string)>();
            for (var i = 0; i < eligible.Length; i++)
            {
                for (var j = i + 1; j < eligible.Length; j++)
                    pairs.Add((eligible[i], eligible[j]));
            }

            if (pairs.Count == 0)
                return false;
            pairOptions.Add(pairs);
        }

        pairOptions.Sort((first, second) => first.Count.CompareTo(second.Count));
        var used = new HashSet<string>(StringComparer.Ordinal);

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
}

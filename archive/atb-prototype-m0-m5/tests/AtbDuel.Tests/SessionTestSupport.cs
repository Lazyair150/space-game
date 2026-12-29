using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Runtime;
using Xunit;

namespace AtbDuel.Tests;

/// <summary>M2 会话/契约测试的公共夹具：从 pack.json 反序列化 Contracts 内容包并驱动 DuelSession。</summary>
internal static class SessionTestSupport
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ContentPackPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "content", "base", "pack.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("未能定位 content/base/pack.json。");
    }

    public static DuelContentPack LoadBaseContentPack()
    {
        var json = File.ReadAllText(ContentPackPath());
        var pack = JsonSerializer.Deserialize<DuelContentPack>(json, JsonOptions);
        Assert.NotNull(pack);
        return pack!;
    }

    public static string Serialize(object value) => JsonSerializer.Serialize(value, JsonOptions);

    public static DuelSession CreateSession(DuelContentPack? pack = null, ulong seed = 20261215)
    {
        pack ??= LoadBaseContentPack();
        var ok = DuelSession.TryCreate(pack, seed, out var session, out var errors);
        Assert.True(ok, string.Join("; ", errors.Select(e => $"{e.Code}@{e.Path}: {e.Detail}")));
        Assert.NotNull(session);
        Assert.Empty(errors);
        return session!;
    }

    public static DuelSetupSubmission AutoSetup(
        DuelContentPack content,
        DuelSnapshot snapshot,
        DuelSide side,
        IReadOnlyList<string>? chosen = null,
        Func<DuelWeaponDef, bool>? weaponFilter = null)
    {
        var hand = snapshot.Players.Single(player => player.Side == side).Hand;
        var characters = chosen ?? hand.Take(content.Ruleset.UnitsPerSide).ToArray();
        Assert.Equal(content.Ruleset.UnitsPerSide, characters.Count);

        var candidateLists = characters
            .Select(characterId =>
            {
                var character = content.Characters.Single(c => c.Id == characterId);
                return content.Weapons
                    .Where(weapon => character.AllowedCategories.Contains(weapon.Category) &&
                                     (weaponFilter?.Invoke(weapon) ?? true))
                    .Select(weapon => weapon.Id)
                    .ToList();
            })
            .ToList();

        var chosenPairs = new List<(string Current, string Reserve)>();
        var used = new HashSet<string>(StringComparer.Ordinal);

        bool Assign(int index)
        {
            if (index == characters.Count)
                return true;

            var candidates = candidateLists[index];
            for (var i = 0; i < candidates.Count; i++)
            {
                for (var j = 0; j < candidates.Count; j++)
                {
                    if (i == j)
                        continue;

                    var current = candidates[i];
                    var reserve = candidates[j];
                    if (!used.Add(current))
                        continue;
                    if (!used.Add(reserve))
                    {
                        used.Remove(current);
                        continue;
                    }

                    chosenPairs.Add((current, reserve));
                    if (Assign(index + 1))
                        return true;

                    chosenPairs.RemoveAt(chosenPairs.Count - 1);
                    used.Remove(reserve);
                    used.Remove(current);
                }
            }

            return false;
        }

        Assert.True(Assign(0), "契约测试自动配装失败。");
        var units = new List<DuelSetupUnit>(characters.Count);
        for (var i = 0; i < characters.Count; i++)
        {
            var cell = side == DuelSide.Player0
                ? i
                : content.Ruleset.CellsPerSide + i;
            units.Add(new DuelSetupUnit(characters[i], chosenPairs[i].Current, chosenPairs[i].Reserve, cell));
        }

        return new DuelSetupSubmission(units);
    }

    public static void AssertSuccess(DuelCommandResult result)
    {
        Assert.True(result.Success, result.Error?.ToString() ?? "expected success");
        Assert.Null(result.Error);
    }

    public static void AssertFailure(DuelCommandResult result, DuelErrorCode code)
    {
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Equal(code, result.Error!.Code);
        Assert.Empty(result.Events);
    }

    public static DuelSession StartBattle(
        DuelContentPack pack,
        ulong seed = 20261215,
        Func<DuelWeaponDef, bool>? p0Filter = null,
        Func<DuelWeaponDef, bool>? p1Filter = null)
    {
        var session = CreateSession(pack, seed);
        var p0 = session.GetSnapshot(DuelSide.Player0);
        AssertSuccess(session.SubmitSetup(DuelSide.Player0, AutoSetup(pack, p0, DuelSide.Player0, weaponFilter: p0Filter)));
        var p1 = session.GetSnapshot(DuelSide.Player1);
        AssertSuccess(session.SubmitSetup(DuelSide.Player1, AutoSetup(pack, p1, DuelSide.Player1, weaponFilter: p1Filter)));
        AssertSuccess(session.BeginBattle());
        return session;
    }

    public static DuelSnapshot AdvanceUntilPending(DuelSession session, DuelSide viewer, int maxTicks = 100)
    {
        for (var i = 0; i < maxTicks; i++)
        {
            var snapshot = session.GetSnapshot(viewer);
            if (snapshot.PendingUnitId is not null)
                return snapshot;
            AssertSuccess(session.AdvanceTick());
        }

        throw new InvalidOperationException($"在 {maxTicks} 个 tick 内没有产生待指派行动。");
    }

    /// <summary>与 GoldenTraceTests 相同思路的确定性脚本策略：遍历合法计划并优先选择有交战动作的最后一项。</summary>
    public static DuelActionPlan ChooseScriptedPlan(
        DuelSession session,
        DuelContentPack pack,
        DuelSnapshot snapshot,
        DuelSide side)
    {
        var unitId = snapshot.PendingUnitId ?? throw new InvalidOperationException("没有待指派行动。");
        var active = snapshot.Units.Single(unit => unit.Id == unitId);
        var prepOptions = new List<DuelPrepAction> { new(DuelPrepKind.None) };
        if (active.ReserveWeapon is not null)
            prepOptions.Add(new DuelPrepAction(DuelPrepKind.Switch));
        foreach (var ally in snapshot.Units)
        {
            if (ally.Dead || ally.Owner != active.Owner || ally.Id == active.Id)
                continue;
            if (Math.Abs(ally.Cell - active.Cell) == 1)
                prepOptions.Add(new DuelPrepAction(DuelPrepKind.Swap, ally.Id));
        }

        var plans = new List<DuelActionPlan>();
        foreach (var order in new[] { DuelActionOrder.PrepFirst, DuelActionOrder.CombatFirst })
        {
            foreach (var prep in prepOptions)
            {
                var basePlan = new DuelActionPlan(
                    order,
                    prep,
                    new DuelCombatAction(DuelCombatKind.None));
                var basePreview = session.PreviewPlan(side, basePlan);
                if (!basePreview.Success)
                    continue;

                var preview = basePreview.Preview!;
                var combatOptions = new List<DuelCombatAction> { new(DuelCombatKind.None) };
                var attackMode = preview.EffectiveWeaponDefId is null
                    ? DuelTargetMode.Single
                    : pack.Weapons.Single(weapon => weapon.Id == preview.EffectiveWeaponDefId).TargetMode;
                if (attackMode == DuelTargetMode.Single)
                {
                    foreach (var target in preview.AttackCandidates)
                        combatOptions.Add(new DuelCombatAction(DuelCombatKind.Attack, target));
                }
                else
                {
                    combatOptions.Add(new DuelCombatAction(DuelCombatKind.Attack));
                }

                if (preview.SkillId is not null && preview.SkillCandidates.Count > 0)
                {
                    var skill = pack.Skills.Single(item => item.Id == preview.SkillId);
                    if (skill.TargetMode == DuelTargetMode.Single)
                    {
                        foreach (var target in preview.SkillCandidates)
                            combatOptions.Add(new DuelCombatAction(DuelCombatKind.Skill, target));
                    }
                    else
                    {
                        combatOptions.Add(new DuelCombatAction(DuelCombatKind.Skill));
                    }
                }

                foreach (var combat in combatOptions)
                {
                    var plan = basePlan with { Combat = combat };
                    if (session.PreviewPlan(side, plan).Success)
                        plans.Add(plan);
                }
            }
        }

        var combatPlan = plans.LastOrDefault(plan => plan.Combat.Kind != DuelCombatKind.None);
        return combatPlan ?? plans.FirstOrDefault(plan => plan.Combat.Kind == DuelCombatKind.None) ??
               new DuelActionPlan(
                   DuelActionOrder.PrepFirst,
                   new DuelPrepAction(DuelPrepKind.None),
                   new DuelCombatAction(DuelCombatKind.None));
    }

    public static void PlayToEnd(DuelSession session, DuelContentPack pack, int maxSteps = 3000)
    {
        var steps = 0;
        while (session.GetSnapshot(DuelSide.Player0).Phase != DuelPhase.GameOver && steps < maxSteps)
        {
            steps++;
            var snapshot = session.GetSnapshot(DuelSide.Player0);
            if (snapshot.PendingUnitId is null)
            {
                AssertSuccess(session.AdvanceTick());
                continue;
            }

            var active = snapshot.Units.Single(unit => unit.Id == snapshot.PendingUnitId);
            var ownerSnapshot = session.GetSnapshot(active.Owner);
            var plan = ChooseScriptedPlan(session, pack, ownerSnapshot, active.Owner);
            AssertSuccess(session.SubmitPlan(active.Owner, plan));
        }

        Assert.True(steps < maxSteps, "对局未在步数上限内结束。");
        Assert.Equal(DuelPhase.GameOver, session.GetSnapshot(DuelSide.Player0).Phase);
    }

    public static DuelContentPack WithExtraHiddenWeapons(DuelContentPack pack)
    {
        var extra = pack.Weapons
            .Select((weapon, index) => weapon with { Id = $"extra-{index:D2}", Name = "隐藏·" + weapon.Name })
            .ToArray();
        return pack with { Weapons = pack.Weapons.Concat(extra).ToArray() };
    }
}

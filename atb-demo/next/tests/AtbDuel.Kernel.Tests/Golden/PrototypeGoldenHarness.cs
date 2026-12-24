using System.Text.Json;
using System.Text.RegularExpressions;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>Summary returned after a successful prototype-golden semantic regression run.</summary>
internal sealed record GoldenHarnessSummary(
    int TickCommands,
    int ActionCommands,
    int ReadySelections,
    int IgnoredRandomTieBreaks,
    int FinalRevision,
    int FinalEventCount);

internal sealed record PropertyBattleFixture(
    UnitSeed[] Units,
    IReadOnlyDictionary<string, SkillProfile> Skills,
    ulong Seed);

/// <summary>
/// Semantic comparator between the frozen prototype golden trace and the new kernel.
/// It feeds every recorded tick and action plan through the new kernel and compares observable
/// battle facts (rounds, ticks, HP, positions, weapons, effects, settlement, final state).
/// </summary>
internal static class PrototypeGoldenHarness
{
    private const string RulesetId = "prototype-golden-harness.v1";
    private static readonly Regex SetupUnitRegex = new(@"^([^:]+):([^/]+)/([^@]+)@(\d+)$", RegexOptions.Compiled);
    private static readonly Regex ReadySelectedRegex = new(@"^ReadySelected rev=\d+ unit=(\S+) ready=\[([^\]]*)\] tie=(True|False)$", RegexOptions.Compiled);
    private static readonly Regex TickRegex = new(@"^TickAdvanced rev=\d+ round=(\d+) tick=(\d+) progress=\[([^\]]*)\]$", RegexOptions.Compiled);
    private static readonly Regex ActionCommittedRegex = new(@"^ActionCommitted rev=\d+ unit=(\S+) order=(\S+) prep=(\S+) combat=(\S+)$", RegexOptions.Compiled);
    private static readonly Regex RoundStartedRegex = new(@"^RoundStarted rev=\d+ round=(\d+) caps=\[(.*)\]$", RegexOptions.Compiled);
    private static readonly Regex DamageRegex = new(@"^Damage rev=\d+ source=(\S+) target=(\S+) op=\S+ req=\d+ hp=(\d+)->(\d+) weapon=(\S*) died=(True|False)$", RegexOptions.Compiled);
    private static readonly Regex HealRegex = new(@"^Heal rev=\d+ source=(\S+) target=(\S+) skill=\S+ req=\d+ hp=(\d+)->(\d+)$", RegexOptions.Compiled);
    private static readonly Regex WeaponConsumedRegex = new(@"^WeaponConsumed rev=\d+ unit=(\S+) consumed=(\S+) promoted=(\S*)$", RegexOptions.Compiled);
    private static readonly Regex PositionSwappedRegex = new(@"^PositionSwapped rev=\d+ unit=(\S+) other=(\S+) cells=(\d+)/(\d+)$", RegexOptions.Compiled);
    private static readonly Regex UnitDiedRegex = new(@"^UnitDied rev=\d+ unit=(\S+)$", RegexOptions.Compiled);
    private static readonly Regex RoundEndedRegex = new(@"^RoundEnded rev=\d+ round=(\d+)$", RegexOptions.Compiled);
    private static readonly Regex UnitRemovedRegex = new(@"^UnitRemoved rev=\d+ unit=(\S+) cell=(\d+)$", RegexOptions.Compiled);
    private static readonly Regex UnitAdvancedRegex = new(@"^UnitAdvanced rev=\d+ unit=(\S+) (\d+)->(\d+)$", RegexOptions.Compiled);
    private static readonly Regex GameEndedRegex = new(@"^GameEnded rev=\d+ winner=(\S+)$", RegexOptions.Compiled);
    private static readonly Regex ActionEndedRegex = new(@"^ActionEnded rev=\d+ unit=(\S+)$", RegexOptions.Compiled);
    private static readonly Regex TargetTokenRegex = new(@"^([A-Za-z]+)(?:\(([^)]+)\))?$", RegexOptions.Compiled);

    public static GoldenHarnessSummary Run(string repositoryRoot)
    {
        var packPath = Path.Combine(repositoryRoot, "content", "base", "pack.json");
        var tracePath = Path.Combine(repositoryRoot, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt");
        Assert.True(File.Exists(packPath), "Missing prototype content pack: " + packPath);
        Assert.True(File.Exists(tracePath), "Missing frozen prototype golden trace: " + tracePath);

        var content = LoadContent(packPath);
        var golden = ParseGolden(File.ReadAllLines(tracePath));

        var ids = new Dictionary<string, UnitId>(StringComparer.Ordinal);
        var names = new Dictionary<UnitId, string>();
        var nextId = 1;
        foreach (var setup in golden.InitialSetup)
        {
            ids[setup.Name] = new UnitId(nextId);
            names[new UnitId(nextId)] = setup.Name;
            nextId++;
        }

        var seeds = BuildSeeds(golden, content);

        var readyPolicy = new GoldenReadyPolicy(
            golden.ReadyExpectations.Select(e => new ReadyExpectation(
                ids[e.UnitName],
                e.UnitName,
                e.ReadyNames,
                e.Tie)).ToArray(),
            names);
        var policies = new TimingPolicySet { ReadySelection = readyPolicy };

        var match = KernelMatch.Create(
            golden.Seed,
            seeds,
            policies: policies,
            skills: content.SkillsByCategory,
            rulesetId: RulesetId);

        var weaponDefByInstance = new Dictionary<WeaponInstanceId, string>();
        foreach (var unit in match.State.Battle.Units)
        {
            Assert.NotNull(unit.Current);
            Assert.NotNull(unit.Reserve);
            weaponDefByInstance[unit.Current!.InstanceId] = unit.Current.Profile.Id;
            weaponDefByInstance[unit.Reserve!.InstanceId] = unit.Reserve.Profile.Id;
        }

        Assert.True(match.BeginBattle());
        Assert.Equal(1, match.Revision);
        AssertInitialRoundStarted(match, golden.InitialRoundStarted, names);

        var tickCommands = 0;
        var actionCommands = 0;
        var ignoredRandomTieBreaks = 0;

        foreach (var group in golden.Groups)
        {
            if (group.IsTick)
            {
                tickCommands++;
                var beforeEvents = match.Events.Count;
                Assert.True(match.AdvanceTick(), "AdvanceTick rejected at golden round/tick " + group.Round + "/" + group.Tick);
                var newEvents = match.Events.Skip(beforeEvents).Select(e => e.Event).ToList();
                AssertTickResult(match, group, names, newEvents);
                ignoredRandomTieBreaks += group.Following.Count(l => l.StartsWith("Random ", StringComparison.Ordinal));
                Assert.DoesNotContain(group.Following, l => l.StartsWith("RoundEnded ", StringComparison.Ordinal));
            }
            else
            {
                actionCommands++;
                AssertAction(match, group, ids, names, weaponDefByInstance);
                ignoredRandomTieBreaks += group.Following.Count(l => l.StartsWith("Random ", StringComparison.Ordinal));
            }
        }

        Assert.Equal(0, readyPolicy.Remaining);
        Assert.Equal(KernelPhase.GameOver, match.State.Battle.Phase);
        AssertFinalState(match, golden.Final, ids, names);

        return new GoldenHarnessSummary(
            tickCommands,
            actionCommands,
            golden.ReadyExpectations.Count,
            ignoredRandomTieBreaks,
            (int)match.Revision,
            match.Events.Count);
    }

    /// <summary>
    /// Starting battle converted from the frozen golden setup, for property-based playouts.
    /// The same six units, weapons and skills are used; setup/hand mechanics stay out of R1.
    /// </summary>
    public static PropertyBattleFixture LoadStartingBattle(string repositoryRoot)
    {
        var packPath = Path.Combine(repositoryRoot, "content", "base", "pack.json");
        var tracePath = Path.Combine(repositoryRoot, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt");
        var content = LoadContent(packPath);
        var golden = ParseGolden(File.ReadAllLines(tracePath));
        return new PropertyBattleFixture(BuildSeeds(golden, content), content.SkillsByCategory, golden.Seed);
    }

    private static UnitSeed[] BuildSeeds(GoldenTrace golden, ContentData content)
    {
        var nextId = 1;
        var seeds = new List<UnitSeed>();
        foreach (var setup in golden.InitialSetup)
        {
            seeds.Add(UnitSeed.Battle(
                nextId++,
                setup.Side,
                setup.Cell,
                content.Characters[setup.CharId].BaseTick,
                maxHp: content.Characters[setup.CharId].MaxHp,
                currentWeapon: content.Weapons[setup.CurrentWeaponId],
                reserveWeapon: content.Weapons[setup.ReserveWeaponId]));
        }

        return seeds.ToArray();
    }

    private static void AssertInitialRoundStarted(
        KernelMatch match,
        GoldenRoundStarted expected,
        IReadOnlyDictionary<UnitId, string> names)
    {
        var started = Assert.Single(match.Events.Select(e => e.Event).OfType<RoundStarted>());
        Assert.Equal(1, started.Round);
        AssertTargetsEqual(expected.Caps, started.Targets, names);
    }

    private static void AssertTickResult(
        KernelMatch match,
        GoldenGroup group,
        IReadOnlyDictionary<UnitId, string> names,
        IReadOnlyList<KernelEvent> newEvents)
    {
        Assert.Equal(group.Round, match.State.Battle.Round);
        Assert.Equal(group.Tick, match.State.Battle.WorldTick);

        var expectedProgress = group.Progress
            .Select(p => p.UnitName + ":" + p.Progress)
            .ToArray();
        var actualProgress = match.State.Battle.Units
            .Where(u => !u.Dead && !u.Acted)
            .OrderBy(u => u.Id)
            .Select(u => names[u.Id] + ":" + u.Progress)
            .ToArray();
        Assert.Equal(expectedProgress, actualProgress);

        var advanced = Assert.Single(newEvents.OfType<TickAdvanced>());
        Assert.Equal(group.Tick, advanced.WorldTick);
        Assert.Equal(match.State.Battle.Units.Count, advanced.Progress.Count);
        foreach (var view in advanced.Progress)
        {
            Assert.Equal(match.State.Battle.Find(view.Unit)!.Progress, view.Progress);
        }
    }

    private static void AssertAction(
        KernelMatch match,
        GoldenGroup group,
        IReadOnlyDictionary<string, UnitId> ids,
        IReadOnlyDictionary<UnitId, string> names,
        IReadOnlyDictionary<WeaponInstanceId, string> weaponDefByInstance)
    {
        var action = group.Action!;
        var actionUnitId = ids[action.UnitName];
        Assert.Equal(actionUnitId, match.State.Battle.PendingUnitId);

        var plan = BuildPlan(action, ids);
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, "Plan preview rejected for " + action.UnitName + ": " + preview.Reject);

        var beforeEvents = match.Events.Count;
        var submission = match.SubmitPlan(plan);
        Assert.True(submission.Accepted, "Plan rejected for " + action.UnitName + ": " + submission.Reject);
        var newEvents = match.Events.Skip(beforeEvents).Select(e => e.Event).ToList();

        var executed = newEvents.OfType<ActionStepExecuted>().ToList();
        Assert.Equal(plan.Steps.Count, executed.Count);
        Assert.Empty(newEvents.OfType<ActionSkipped>());
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            Assert.Equal(plan.Steps[i].ActionId, executed[i].ActionId);
            Assert.Equal(plan.Steps[i].TargetUnitId, executed[i].Target);
        }

        var consumed = Assert.Single(newEvents.OfType<ActionConsumed>());
        Assert.Equal(actionUnitId, consumed.Unit);

        var effects = ParseEffects(group.Following);

        Assert.Equal(effects.ActionEnded, new[] { action.UnitName });

        AssertDamageEqual(action, effects.Damage, newEvents.OfType<DamageDealt>().ToList(), ids);
        AssertHealEqual(action, effects.Heal, newEvents.OfType<Healed>().ToList(), ids);

        var actualDeaths = newEvents.OfType<UnitDied>().Select(e => e.Unit).OrderBy(id => id.Value).ToArray();
        Assert.Equal(effects.UnitDied.Select(n => ids[n]).OrderBy(id => id.Value).ToArray(), actualDeaths);

        var actualConsumed = newEvents.OfType<WeaponConsumed>().ToList();
        Assert.Equal(effects.WeaponConsumed.Count, actualConsumed.Count);
        for (var i = 0; i < effects.WeaponConsumed.Count; i++)
        {
            var expected = effects.WeaponConsumed[i];
            Assert.Equal(ids[expected.Unit], actualConsumed[i].Unit);
            Assert.Equal(expected.ConsumedWeapon, weaponDefByInstance[actualConsumed[i].Consumed]);
            if (expected.PromotedWeapon is null)
            {
                Assert.Null(actualConsumed[i].Promoted);
            }
            else
            {
                Assert.NotNull(actualConsumed[i].Promoted);
                Assert.Equal(expected.PromotedWeapon, weaponDefByInstance[actualConsumed[i].Promoted!.Value]);
            }
        }

        var actualSwaps = newEvents.OfType<UnitsSwapped>().ToList();
        Assert.Equal(effects.PositionSwapped.Count, actualSwaps.Count);
        for (var i = 0; i < effects.PositionSwapped.Count; i++)
        {
            var expected = effects.PositionSwapped[i];
            Assert.Equal(ids[expected.Unit], actualSwaps[i].Actor);
            Assert.Equal(ids[expected.Other], actualSwaps[i].Target);
            Assert.Equal(expected.UnitNewCell + 1, match.State.Battle.Find(ids[expected.Unit])!.Cell);
            Assert.Equal(expected.OtherNewCell + 1, match.State.Battle.Find(ids[expected.Other])!.Cell);
        }

        Assert.Equal(effects.RoundEnded, newEvents.OfType<RoundEnded>().Select(e => e.Round).ToArray());
        Assert.Equal(
            effects.UnitRemoved.Select(n => ids[n]).OrderBy(id => id.Value).ToArray(),
            newEvents.OfType<UnitRemoved>().Select(e => e.Unit).OrderBy(id => id.Value).ToArray());
        Assert.Equal(
            effects.UnitAdvanced.Select(a => (ids[a.Unit], a.FromCell + 1, a.ToCell + 1)).ToArray(),
            newEvents.OfType<UnitAdvanced>().Select(e => (e.Unit, e.FromCell, e.ToCell)).ToArray());

        var actualRoundStarted = newEvents.OfType<RoundStarted>().ToList();
        Assert.Equal(effects.RoundStarted.Count, actualRoundStarted.Count);
        for (var i = 0; i < effects.RoundStarted.Count; i++)
        {
            Assert.Equal(effects.RoundStarted[i].Round, actualRoundStarted[i].Round);
            AssertTargetsEqual(effects.RoundStarted[i].Caps, actualRoundStarted[i].Targets, names);
        }

        var actualEnded = newEvents.OfType<GameEnded>().Select(e => e.Outcome).ToArray();
        Assert.Equal(effects.GameEnded.Select(MapWinner).ToArray(), actualEnded);
    }

    private static void AssertDamageEqual(
        GoldenAction action,
        IReadOnlyList<GoldenDamage> expected,
        IReadOnlyList<DamageDealt> actual,
        IReadOnlyDictionary<string, UnitId> ids)
    {
        Assert.Equal(expected.Count, actual.Count);
        var expectedByTarget = expected
            .GroupBy(e => ids[e.Target])
            .ToDictionary(g => g.Key, g => g.Select(e => (Source: ids[e.Source], e.BeforeHp, e.AfterHp, Died: e.Died)).ToArray());
        var actualByTarget = actual
            .GroupBy(e => e.Target)
            .ToDictionary(g => g.Key, g => g.Select(e => (e.Source, e.BeforeHp, e.AfterHp, Died: e.AfterHp == 0)).ToArray());
        Assert.Equal(
            expectedByTarget.Keys.OrderBy(k => k.Value).ToArray(),
            actualByTarget.Keys.OrderBy(k => k.Value).ToArray());
        foreach (var target in expectedByTarget.Keys)
        {
            var exp = expectedByTarget[target];
            var act = actualByTarget[target];
            Assert.True(
                exp.SequenceEqual(act),
                $"Damage mismatch for action {action.UnitName}: expected {string.Join(";", exp)} actual {string.Join(";", act)}");
        }
    }

    private static void AssertHealEqual(
        GoldenAction action,
        IReadOnlyList<GoldenHeal> expected,
        IReadOnlyList<Healed> actual,
        IReadOnlyDictionary<string, UnitId> ids)
    {
        Assert.Equal(expected.Count, actual.Count);
        var expectedByTarget = expected
            .GroupBy(e => ids[e.Target])
            .ToDictionary(g => g.Key, g => g.Select(e => (Source: ids[e.Source], e.BeforeHp, e.AfterHp)).ToArray());
        var actualByTarget = actual
            .GroupBy(e => e.Target)
            .ToDictionary(g => g.Key, g => g.Select(e => (e.Source, e.BeforeHp, e.AfterHp)).ToArray());
        Assert.Equal(
            expectedByTarget.Keys.OrderBy(k => k.Value).ToArray(),
            actualByTarget.Keys.OrderBy(k => k.Value).ToArray());
        foreach (var target in expectedByTarget.Keys)
        {
            var exp = expectedByTarget[target];
            var act = actualByTarget[target];
            Assert.True(
                exp.SequenceEqual(act),
                $"Heal mismatch for action {action.UnitName}: expected {string.Join(";", exp)} actual {string.Join(";", act)}");
        }
    }

    private static void AssertTargetsEqual(
        IReadOnlyList<(string UnitName, int Target)> expected,
        IReadOnlyList<UnitTickView> actual,
        IReadOnlyDictionary<UnitId, string> names)
    {
        var expectedMap = expected.ToDictionary(x => x.UnitName, x => x.Target, StringComparer.Ordinal);
        var actualMap = actual.ToDictionary(x => names[x.Unit], x => x.TickTarget, StringComparer.Ordinal);
        Assert.Equal(expectedMap.Count, actualMap.Count);
        foreach (var pair in expectedMap)
        {
            Assert.True(actualMap.ContainsKey(pair.Key), "Missing target entry for " + pair.Key);
            Assert.Equal(pair.Value, actualMap[pair.Key]);
        }
    }

    private static void AssertFinalState(
        KernelMatch match,
        GoldenFinal expected,
        IReadOnlyDictionary<string, UnitId> ids,
        IReadOnlyDictionary<UnitId, string> names)
    {
        Assert.Equal(expected.Round, match.State.Battle.Round);
        Assert.Equal(expected.Tick, match.State.Battle.WorldTick);
        Assert.Equal(KernelPhase.GameOver, match.State.Battle.Phase);
        Assert.Equal(MapWinner(expected.Winner), match.State.Battle.Outcome);
        Assert.Null(match.State.Battle.PendingUnitId);

        var expectedUnits = expected.Units
            .OrderBy(u => ids[u.Name].Value)
            .ToArray();
        var actualUnits = match.State.Battle.Units
            .OrderBy(u => u.Id.Value)
            .ToArray();
        Assert.Equal(expectedUnits.Length, actualUnits.Length);

        for (var i = 0; i < expectedUnits.Length; i++)
        {
            var e = expectedUnits[i];
            var a = actualUnits[i];
            Assert.Equal(names[a.Id], e.Name);
            Assert.Equal(e.Side, a.Side);
            Assert.Equal(e.Cell, a.Cell);
            Assert.Equal(e.Hp, a.Hp);
            Assert.Equal(e.MaxHp, a.MaxHp);
            Assert.Equal(e.Dead, a.Dead);
            Assert.Equal(e.Progress, a.Progress);
            Assert.Equal(e.TickTarget, a.TickTarget);
            Assert.Equal(e.Acted, a.Acted);
            AssertWeapon(e.CurrentWeapon, e.CurrentRevealed, a.Current);
            AssertWeapon(e.ReserveWeapon, e.ReserveRevealed, a.Reserve);
        }
    }

    private static void AssertWeapon(string? expectedProfileId, bool expectedRevealed, WeaponState? actual)
    {
        if (expectedProfileId is null)
        {
            Assert.Null(actual);
            return;
        }

        Assert.NotNull(actual);
        Assert.Equal(expectedProfileId, actual!.Profile.Id);
        Assert.Equal(expectedRevealed, actual.Revealed);
    }

    private static KernelOutcome MapWinner(string winner) => winner switch
    {
        "Player0" => KernelOutcome.Player0Win,
        "Player1" => KernelOutcome.Player1Win,
        "Draw" => KernelOutcome.Draw,
        "None" => KernelOutcome.Ongoing,
        _ => throw new InvalidOperationException("Unknown golden winner: " + winner),
    };

    private static KernelPlan BuildPlan(GoldenAction action, IReadOnlyDictionary<string, UnitId> ids)
    {
        var prep = new List<PlanStep>();
        if (action.Prep != "None")
        {
            var prepMatch = TargetTokenRegex.Match(action.Prep);
            Assert.True(prepMatch.Success, "Cannot parse prep token: " + action.Prep);
            var token = prepMatch.Groups[1].Value;
            var target = prepMatch.Groups[2].Success ? (UnitId?)ids[prepMatch.Groups[2].Value] : null;
            var actionId = token switch
            {
                "Switch" => BaselineActions.PrepSwitch,
                "Swap" => BaselineActions.PrepSwap,
                _ => throw new InvalidOperationException("Unknown golden prep token: " + action.Prep),
            };
            prep.Add(new PlanStep(actionId, target));
        }

        var combat = new List<PlanStep>();
        if (action.Combat != "None")
        {
            var combatMatch = TargetTokenRegex.Match(action.Combat);
            Assert.True(combatMatch.Success, "Cannot parse combat token: " + action.Combat);
            var token = combatMatch.Groups[1].Value;
            var target = combatMatch.Groups[2].Success ? (UnitId?)ids[combatMatch.Groups[2].Value] : null;
            var actionId = token switch
            {
                "Attack" => BaselineActions.CombatAttack,
                "Skill" => throw new InvalidOperationException(
                    "Historical prototype Skill actions are not replayable; use combat.use_skill with a SkillInstanceId and SkillOrderInstanceId."),
                _ => throw new InvalidOperationException("Unknown golden combat token: " + action.Combat),
            };
            combat.Add(new PlanStep(actionId, target));
        }

        List<PlanStep> steps = action.Order switch
        {
            "PrepFirst" => [.. prep, .. combat],
            "CombatFirst" => [.. combat, .. prep],
            _ => throw new InvalidOperationException("Unknown golden action order: " + action.Order),
        };
        return new KernelPlan(steps);
    }

    private static GoldenEffects ParseEffects(IReadOnlyList<string> lines)
    {
        var effects = new GoldenEffects();
        foreach (var line in lines)
        {
            if (line.StartsWith("Damage ", StringComparison.Ordinal))
            {
                var m = DamageRegex.Match(line);
                Assert.True(m.Success, "Unparsed Damage line: " + line);
                effects.Damage.Add(new GoldenDamage(
                    m.Groups[1].Value,
                    m.Groups[2].Value,
                    int.Parse(m.Groups[3].Value),
                    int.Parse(m.Groups[4].Value),
                    m.Groups[6].Value == "True"));
            }
            else if (line.StartsWith("Heal ", StringComparison.Ordinal))
            {
                var m = HealRegex.Match(line);
                Assert.True(m.Success, "Unparsed Heal line: " + line);
                effects.Heal.Add(new GoldenHeal(
                    m.Groups[1].Value,
                    m.Groups[2].Value,
                    int.Parse(m.Groups[3].Value),
                    int.Parse(m.Groups[4].Value)));
            }
            else if (line.StartsWith("WeaponConsumed ", StringComparison.Ordinal))
            {
                var m = WeaponConsumedRegex.Match(line);
                Assert.True(m.Success, "Unparsed WeaponConsumed line: " + line);
                effects.WeaponConsumed.Add(new GoldenWeaponConsumed(
                    m.Groups[1].Value,
                    m.Groups[2].Value,
                    m.Groups[3].Value.Length == 0 ? null : m.Groups[3].Value));
            }
            else if (line.StartsWith("PositionSwapped ", StringComparison.Ordinal))
            {
                var m = PositionSwappedRegex.Match(line);
                Assert.True(m.Success, "Unparsed PositionSwapped line: " + line);
                effects.PositionSwapped.Add(new GoldenSwap(
                    m.Groups[1].Value,
                    m.Groups[2].Value,
                    int.Parse(m.Groups[3].Value),
                    int.Parse(m.Groups[4].Value)));
            }
            else if (line.StartsWith("UnitDied ", StringComparison.Ordinal))
            {
                var m = UnitDiedRegex.Match(line);
                Assert.True(m.Success, "Unparsed UnitDied line: " + line);
                effects.UnitDied.Add(m.Groups[1].Value);
            }
            else if (line.StartsWith("RoundEnded ", StringComparison.Ordinal))
            {
                var m = RoundEndedRegex.Match(line);
                Assert.True(m.Success, "Unparsed RoundEnded line: " + line);
                effects.RoundEnded.Add(int.Parse(m.Groups[1].Value));
            }
            else if (line.StartsWith("UnitRemoved ", StringComparison.Ordinal))
            {
                var m = UnitRemovedRegex.Match(line);
                Assert.True(m.Success, "Unparsed UnitRemoved line: " + line);
                effects.UnitRemoved.Add(m.Groups[1].Value);
            }
            else if (line.StartsWith("UnitAdvanced ", StringComparison.Ordinal))
            {
                var m = UnitAdvancedRegex.Match(line);
                Assert.True(m.Success, "Unparsed UnitAdvanced line: " + line);
                effects.UnitAdvanced.Add(new GoldenAdvance(
                    m.Groups[1].Value,
                    int.Parse(m.Groups[2].Value),
                    int.Parse(m.Groups[3].Value)));
            }
            else if (line.StartsWith("RoundStarted ", StringComparison.Ordinal))
            {
                var m = RoundStartedRegex.Match(line);
                Assert.True(m.Success, "Unparsed RoundStarted line: " + line);
                effects.RoundStarted.Add(new GoldenRoundStarted(
                    int.Parse(m.Groups[1].Value),
                    ParseCaps(m.Groups[2].Value)));
            }
            else if (line.StartsWith("GameEnded ", StringComparison.Ordinal))
            {
                var m = GameEndedRegex.Match(line);
                Assert.True(m.Success, "Unparsed GameEnded line: " + line);
                effects.GameEnded.Add(m.Groups[1].Value);
            }
            else if (line.StartsWith("ActionEnded ", StringComparison.Ordinal))
            {
                var m = ActionEndedRegex.Match(line);
                Assert.True(m.Success, "Unparsed ActionEnded line: " + line);
                effects.ActionEnded.Add(m.Groups[1].Value);
            }
            else if (line.StartsWith("SkillCast ", StringComparison.Ordinal) ||
                     line.StartsWith("ReadySelected ", StringComparison.Ordinal) ||
                     line.StartsWith("Random ", StringComparison.Ordinal))
            {
                // SkillCast is represented by ActionStepExecuted(combat.skill); readiness selection
                // is compared through the oracle policy; Random tie draws are an intentional R1 difference.
            }
            else
            {
                throw new InvalidOperationException("Unexpected golden line inside action group: " + line);
            }
        }

        return effects;
    }

    private static IReadOnlyList<(string UnitName, int Target)> ParseCaps(string raw)
    {
        if (raw.Length == 0)
        {
            return [];
        }

        return raw.Split(',')
            .Select(part =>
            {
                var pieces = part.Split('=');
                return (pieces[0], int.Parse(pieces[1]));
            })
            .ToArray();
    }

    private static GoldenTrace ParseGolden(string[] lines)
    {
        var seedLine = lines.First(l => l.StartsWith("initialSeeds=", StringComparison.Ordinal));
        var seed = ulong.Parse(seedLine["initialSeeds=".Length..]);
        var finalLine = lines.First(l => l.StartsWith("final=", StringComparison.Ordinal));
        var final = ParseFinal(finalLine["final=".Length..]);

        var readyExpectations = new List<GoldenReady>();
        foreach (var line in lines)
        {
            if (!line.StartsWith("ReadySelected ", StringComparison.Ordinal))
            {
                continue;
            }

            var m = ReadySelectedRegex.Match(line);
            Assert.True(m.Success, "Unparsed ReadySelected line: " + line);
            var readyNames = m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
            readyExpectations.Add(new GoldenReady(
                m.Groups[1].Value,
                readyNames,
                m.Groups[3].Value == "True"));
        }

        GoldenRoundStarted? initialRoundStarted = null;
        var groups = new List<GoldenGroup>();
        foreach (var line in lines)
        {
            if (line.StartsWith("RoundStarted ", StringComparison.Ordinal) && groups.Count == 0 && initialRoundStarted is null)
            {
                var m = RoundStartedRegex.Match(line);
                Assert.True(m.Success, "Unparsed initial RoundStarted line: " + line);
                initialRoundStarted = new GoldenRoundStarted(int.Parse(m.Groups[1].Value), ParseCaps(m.Groups[2].Value));
                continue;
            }

            if (line.StartsWith("TickAdvanced ", StringComparison.Ordinal))
            {
                var m = TickRegex.Match(line);
                Assert.True(m.Success, "Unparsed TickAdvanced line: " + line);
                var progress = m.Groups[3].Value
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part =>
                    {
                        var pieces = part.Split(':');
                        return (UnitName: pieces[0], Progress: int.Parse(pieces[1]));
                    })
                    .ToArray();
                var group = new GoldenGroup(true, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), progress, null, []);
                groups.Add(group);
                continue;
            }

            if (line.StartsWith("ActionCommitted ", StringComparison.Ordinal))
            {
                var m = ActionCommittedRegex.Match(line);
                Assert.True(m.Success, "Unparsed ActionCommitted line: " + line);
                var action = new GoldenAction(
                    m.Groups[1].Value,
                    m.Groups[2].Value,
                    m.Groups[3].Value,
                    m.Groups[4].Value);
                var group = new GoldenGroup(false, 0, 0, [], action, []);
                groups.Add(group);
                continue;
            }

            if (groups.Count > 0)
            {
                groups[^1].Following.Add(line);
            }
        }

        Assert.NotNull(initialRoundStarted);
        Assert.NotEmpty(groups);
        return new GoldenTrace(seed, final.InitialSetup, initialRoundStarted!, readyExpectations, groups, final);
    }

    private static GoldenFinal ParseFinal(string body)
    {
        var phase = string.Empty;
        var round = 0;
        var tick = 0;
        var winner = string.Empty;
        var setups = new List<SetupUnit>();
        var units = new List<GoldenFinalUnit>();

        foreach (var segment in body.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = segment.Split('=', 2);
            switch (kv[0])
            {
                case "phase":
                    phase = kv[1];
                    break;
                case "round":
                    round = int.Parse(kv[1]);
                    break;
                case "tick":
                    tick = int.Parse(kv[1]);
                    break;
                case "winner":
                    winner = kv[1];
                    break;
                case "setup":
                    setups.AddRange(ParseSetup(kv[1], setups.Count == 0 ? KernelSide.Player0 : KernelSide.Player1));
                    break;
                case "unit":
                    units.Add(ParseFinalUnit(kv[1]));
                    break;
            }
        }

        Assert.Equal("GameOver", phase);
        Assert.Equal(6, setups.Count);
        return new GoldenFinal(round, tick, winner, setups, units);
    }

    private static IEnumerable<SetupUnit> ParseSetup(string raw, KernelSide side)
    {
        foreach (var item in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var m = SetupUnitRegex.Match(item);
            Assert.True(m.Success, "Unparsed setup entry: " + item);
            var charId = m.Groups[1].Value;
            yield return new SetupUnit(
                (side == KernelSide.Player0 ? "p0-" : "p1-") + charId,
                side,
                int.Parse(m.Groups[4].Value) + 1,
                charId,
                m.Groups[2].Value,
                m.Groups[3].Value);
        }
    }

    private static GoldenFinalUnit ParseFinalUnit(string raw)
    {
        var parts = raw.Split(',');
        Assert.True(parts.Length >= 4, "Malformed final unit line: " + raw);
        var values = parts.Skip(3)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        var hp = values["hp"].Split('/');
        var prog = values["prog"].Split('/');
        var (curId, curRevealed) = ParseWeaponField(values["cur"]);
        var (resId, resRevealed) = ParseWeaponField(values["res"]);
        return new GoldenFinalUnit(
            parts[0],
            parts[1] == "Player0" ? KernelSide.Player0 : KernelSide.Player1,
            int.Parse(values["cell"]) + 1,
            int.Parse(hp[0]),
            int.Parse(hp[1]),
            values["dead"] == "True",
            int.Parse(prog[0]),
            int.Parse(prog[1]),
            values["acted"] == "True",
            curId,
            curRevealed,
            resId,
            resRevealed);
    }

    private static (string? Id, bool Revealed) ParseWeaponField(string raw)
    {
        if (raw == "-")
        {
            return (null, false);
        }

        var pieces = raw.Split(':');
        return (pieces[0], pieces[1] == "True");
    }

    private static ContentData LoadContent(string packPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(packPath));
        var root = document.RootElement;
        var characters = new Dictionary<string, CharacterDef>(StringComparer.Ordinal);
        foreach (var c in root.GetProperty("characters").EnumerateArray())
        {
            characters[c.GetProperty("id").GetString()!] = new CharacterDef(
                c.GetProperty("maxHp").GetInt32(),
                c.GetProperty("baseTick").GetInt32());
        }

        var weapons = new Dictionary<string, WeaponProfile>(StringComparer.Ordinal);
        foreach (var w in root.GetProperty("weapons").EnumerateArray())
        {
            weapons[w.GetProperty("id").GetString()!] = new WeaponProfile(
                w.GetProperty("id").GetString()!,
                w.GetProperty("category").GetString()!,
                w.GetProperty("tickModifier").GetInt32(),
                ParseTargetMode(w.GetProperty("targetMode").GetString()!),
                w.GetProperty("hitCount").GetInt32(),
                w.GetProperty("damagePerHit").GetInt32(),
                w.GetProperty("range").GetInt32());
        }

        var skills = new Dictionary<string, SkillProfile>(StringComparer.Ordinal);
        foreach (var s in root.GetProperty("skills").EnumerateArray())
        {
            var category = s.GetProperty("category").GetString()!;
            skills[category] = new SkillProfile(
                category,
                s.GetProperty("targetSide").GetString() == "Enemy" ? TargetSide.Enemy : TargetSide.Ally,
                s.GetProperty("range").GetInt32(),
                ParseTargetMode(s.GetProperty("targetMode").GetString()!),
                s.GetProperty("effect").GetString() == "Damage" ? EffectKind.Damage : EffectKind.Heal,
                s.GetProperty("value").GetInt32(),
                s.GetProperty("maxTargets").GetInt32(),
                s.GetProperty("allowSelf").GetBoolean());
        }

        return new ContentData(characters, weapons, skills);
    }

    private static TargetMode ParseTargetMode(string raw) => raw switch
    {
        "Single" => TargetMode.Single,
        "Group" => TargetMode.Group,
        "Random" => TargetMode.Random,
        _ => throw new InvalidOperationException("Unknown target mode: " + raw),
    };

    private sealed record ContentData(
        IReadOnlyDictionary<string, CharacterDef> Characters,
        IReadOnlyDictionary<string, WeaponProfile> Weapons,
        IReadOnlyDictionary<string, SkillProfile> SkillsByCategory);

    private sealed record CharacterDef(int MaxHp, int BaseTick);

    private sealed record SetupUnit(
        string Name,
        KernelSide Side,
        int Cell,
        string CharId,
        string CurrentWeaponId,
        string ReserveWeaponId);

    private sealed record GoldenReady(string UnitName, string[] ReadyNames, bool Tie);

    private sealed record ReadyExpectation(UnitId Unit, string UnitName, string[] ReadyNames, bool Tie);

    private sealed record GoldenAction(string UnitName, string Order, string Prep, string Combat);

    private sealed class GoldenGroup(
        bool isTick,
        int round,
        int tick,
        (string UnitName, int Progress)[] progress,
        GoldenAction? action,
        List<string> following)
    {
        public bool IsTick { get; } = isTick;
        public int Round { get; } = round;
        public int Tick { get; } = tick;
        public (string UnitName, int Progress)[] Progress { get; } = progress;
        public GoldenAction? Action { get; } = action;
        public List<string> Following { get; } = following;
    }

    private sealed record GoldenRoundStarted(int Round, IReadOnlyList<(string UnitName, int Target)> Caps);

    private sealed record GoldenFinalUnit(
        string Name,
        KernelSide Side,
        int Cell,
        int Hp,
        int MaxHp,
        bool Dead,
        int Progress,
        int TickTarget,
        bool Acted,
        string? CurrentWeapon,
        bool CurrentRevealed,
        string? ReserveWeapon,
        bool ReserveRevealed);

    private sealed record GoldenFinal(
        int Round,
        int Tick,
        string Winner,
        IReadOnlyList<SetupUnit> InitialSetup,
        IReadOnlyList<GoldenFinalUnit> Units);

    private sealed record GoldenTrace(
        ulong Seed,
        IReadOnlyList<SetupUnit> InitialSetup,
        GoldenRoundStarted InitialRoundStarted,
        IReadOnlyList<GoldenReady> ReadyExpectations,
        IReadOnlyList<GoldenGroup> Groups,
        GoldenFinal Final);

    private sealed record GoldenDamage(string Source, string Target, int BeforeHp, int AfterHp, bool Died);

    private sealed record GoldenHeal(string Source, string Target, int BeforeHp, int AfterHp);

    private sealed record GoldenWeaponConsumed(string Unit, string ConsumedWeapon, string? PromotedWeapon);

    private sealed record GoldenSwap(string Unit, string Other, int UnitNewCell, int OtherNewCell);

    private sealed record GoldenAdvance(string Unit, int FromCell, int ToCell);

    private sealed class GoldenEffects
    {
        public List<GoldenDamage> Damage { get; } = [];
        public List<GoldenHeal> Heal { get; } = [];
        public List<GoldenWeaponConsumed> WeaponConsumed { get; } = [];
        public List<GoldenSwap> PositionSwapped { get; } = [];
        public List<string> UnitDied { get; } = [];
        public List<int> RoundEnded { get; } = [];
        public List<string> UnitRemoved { get; } = [];
        public List<GoldenAdvance> UnitAdvanced { get; } = [];
        public List<GoldenRoundStarted> RoundStarted { get; } = [];
        public List<string> GameEnded { get; } = [];
        public List<string> ActionEnded { get; } = [];
    }

    private sealed class GoldenReadyPolicy : IReadySelectionPolicy
    {
        private readonly Queue<ReadyExpectation> _expected;
        private readonly IReadOnlyDictionary<UnitId, string> _names;
        private readonly DefaultReadySelectionPolicy _default = new();

        public GoldenReadyPolicy(IEnumerable<ReadyExpectation> expected, IReadOnlyDictionary<UnitId, string> names)
        {
            _expected = new Queue<ReadyExpectation>(expected);
            _names = names;
        }

        public int Remaining => _expected.Count;

        public IReadOnlyList<UnitId> GetReady(TimingContext ctx) => _default.GetReady(ctx);

        public UnitId SelectPending(TimingContext ctx, IReadOnlyList<UnitId> ready)
        {
            if (_expected.Count == 0)
            {
                throw new InvalidOperationException("New kernel selected a pending unit but the golden trace has no remaining ReadySelected record.");
            }

            var expected = _expected.Dequeue();
            var actualNames = ready.Select(id => _names[id]).ToArray();
            Assert.Equal(expected.ReadyNames, actualNames);
            Assert.Equal(expected.Tie, ready.Count > 1);
            Assert.Contains(expected.Unit, ready);
            ctx.Emit(new ReadySelected(expected.Unit, ready.ToArray(), expected.Tie));
            return expected.Unit;
        }
    }
}

using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// Rule strategy concepts: victory, settlement and movement are compiled into kernel policies
/// and called at their stages. Replacing any strategy changes behaviour without changing
/// command or action flow, and replay verifies the strategy signature.
/// </summary>
public sealed class EnvironmentRuleStrategyTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);

    private static UnitSeed[] TwoVersusTwo() =>
    [
        UnitSeed.Battle(1, KernelSide.Player0, 3, 2, currentWeapon: Blade),
        UnitSeed.Battle(2, KernelSide.Player0, 2, 2, currentWeapon: Blade),
        UnitSeed.Battle(3, KernelSide.Player1, 4, 2, currentWeapon: Blade),
        UnitSeed.Battle(4, KernelSide.Player1, 5, 2, currentWeapon: Blade),
    ];

    private static RuleSetLayout WithVictory(string id, IRoundOutcomePolicy victory) => new(
        id, "armor-absorption", "compact-front-first", RuleSetLayout.Default.UnarmedId,
        victory,
        RuleSetLayout.Default.Settlement,
        RuleSetLayout.Default.Compaction,
        RuleSetLayout.Default.Unarmed);

    private static RuleSetLayout WithSettlement(string id, IDamageSettlementPolicy settlement) => new(
        "elimination", id, "compact-front-first", RuleSetLayout.Default.UnarmedId,
        RuleSetLayout.Default.Victory,
        settlement,
        RuleSetLayout.Default.Compaction,
        RuleSetLayout.Default.Unarmed);

    private static RuleSetLayout WithMovement(string id, ICompactionPolicy movement) => new(
        "elimination", "armor-absorption", id, RuleSetLayout.Default.UnarmedId,
        RuleSetLayout.Default.Victory,
        RuleSetLayout.Default.Settlement,
        movement,
        RuleSetLayout.Default.Unarmed);

    private static RuleSetLayout WithUnarmed(string id, WeaponProfile? unarmed) => new(
        "elimination", "armor-absorption", "compact-front-first", id,
        RuleSetLayout.Default.Victory,
        RuleSetLayout.Default.Settlement,
        RuleSetLayout.Default.Compaction,
        unarmed);

    [Fact]
    public void Unarmed_strategy_controls_weaponless_attack_legality_and_damage()
    {
        var units = new[]
        {
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
        };
        var attack = new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]);

        var none = KernelMatch.Create(17, units, rules: WithUnarmed("unarmed-none", null));
        var heavy = KernelMatch.Create(
            17,
            units,
            rules: WithUnarmed("unarmed-heavy", new WeaponProfile("unarmed-heavy", "", 0, TargetMode.Single, 2, 4, 3)));
        Assert.True(none.BeginBattle());
        Assert.True(heavy.BeginBattle());
        for (var i = 0; i < 10 && (none.State.Battle.PendingUnitId is null || heavy.State.Battle.PendingUnitId is null); i++)
        {
            if (none.State.Battle.PendingUnitId is null) Assert.True(none.AdvanceTick());
            if (heavy.State.Battle.PendingUnitId is null) Assert.True(heavy.AdvanceTick());
        }

        var rejected = none.SubmitPlan(attack);
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.NoCurrentWeapon, rejected.Reject!.Code);
        Assert.Equal(20, none.State.Battle.Find(Id(2))!.Hp);

        Assert.True(heavy.SubmitPlan(attack).Accepted);
        Assert.Equal(12, heavy.State.Battle.Find(Id(2))!.Hp);
    }

    /// <summary>Kill one unit, then let every survivor act until the round settles.</summary>
    private static void ForceSettlementAfterOneCasualty(KernelMatch match, int casualtyId = 3)
    {
        Assert.True(match.BeginBattle());
        Assert.True(match.Kill(Id(casualtyId)));
        for (var i = 0; i < 40 && match.State.Battle.Round == 1
             && match.State.Battle.PhaseAllows(KernelPhaseCapability.Combat); i++)
        {
            if (match.State.Battle.PendingUnitId is not null)
            {
                Assert.True(match.SubmitPlan(new KernelPlan([])).Accepted);
            }
            else
            {
                Assert.True(match.AdvanceTick());
            }
        }
    }

    [Fact]
    public void Elimination_continues_after_one_casualty_while_first_fall_ends_on_it()
    {
        var elimination = KernelMatch.Create(5, TwoVersusTwo(), rules: RuleSetLayout.Default);
        ForceSettlementAfterOneCasualty(elimination);
        Assert.Equal(KernelOutcome.Ongoing, elimination.State.Battle.Outcome);
        Assert.Equal(2, elimination.State.Battle.Round);
        Assert.True(elimination.State.Battle.PhaseAllows(KernelPhaseCapability.Combat));

        var firstFall = KernelMatch.Create(
            5,
            TwoVersusTwo(),
            rules: WithVictory("first-fall", new FirstFallOutcomePolicy()));
        ForceSettlementAfterOneCasualty(firstFall);
        Assert.Equal(KernelOutcome.Player0Win, firstFall.State.Battle.Outcome);
        Assert.Equal(1, firstFall.State.Battle.Round);
        Assert.False(firstFall.State.Battle.PhaseAllows(KernelPhaseCapability.Combat));
    }

    [Fact]
    public void Direct_hp_settlement_bypasses_armor_and_resistance()
    {
        var armored = UnitSeed.Battle(
            2, KernelSide.Player1, 4, 100,
            maxHp: 20,
            physicalArmor: 10,
            channelResistanceBasisPoints: [5000, 5000, 5000, 5000, 5000, 5000, 5000]);
        var units = new[]
        {
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade),
            armored,
        };

        var standard = KernelMatch.Create(7, units);
        var direct = KernelMatch.Create(7, units, rules: WithSettlement("direct-hp", new DirectHpSettlementPolicy()));

        foreach (var match in new[] { standard, direct })
        {
            Assert.True(match.BeginBattle());
            for (var i = 0; i < 10 && match.State.Battle.PendingUnitId is null; i++)
            {
                Assert.True(match.AdvanceTick());
            }

            Assert.True(match.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))])).Accepted);
        }

        var standardTarget = standard.State.Battle.Find(Id(2))!;
        var directTarget = direct.State.Battle.Find(Id(2))!;
        Assert.Equal(2, standardTarget.PhysicalArmor);
        Assert.Equal(20, standardTarget.Hp);
        Assert.Equal(10, directTarget.PhysicalArmor);
        Assert.Equal(16, directTarget.Hp);

        var directDamage = direct.Events.Select(entry => entry.Event).OfType<DamageDealt>().ToArray();
        Assert.Equal(2, directDamage.Length);
        Assert.All(directDamage, damage =>
        {
            Assert.NotNull(damage.Outcomes);
            Assert.NotEmpty(damage.Outcomes!);
            Assert.All(damage.Outcomes!, outcome =>
            {
                Assert.True(outcome.BypassedArmor);
                Assert.Equal(0, outcome.ArmorSpentFixed);
            });
        });

        var standardDamage = standard.Events.Select(entry => entry.Event).OfType<DamageDealt>().ToArray();
        Assert.Equal(2, standardDamage.Length);
        Assert.All(standardDamage, damage =>
        {
            Assert.NotNull(damage.Outcomes);
            Assert.All(damage.Outcomes!, outcome => Assert.False(outcome.BypassedArmor));
        });
    }

    [Fact]
    public void Hold_positions_keeps_survivor_cells_while_removing_the_dead()
    {
        var match = KernelMatch.Create(
            11,
            TwoVersusTwo(),
            rules: WithMovement("hold-positions", new HoldPositionsCompactionPolicy()));
        ForceSettlementAfterOneCasualty(match, casualtyId: 1);

        Assert.Null(match.State.Battle.Find(Id(1)));
        Assert.Equal(2, match.State.Battle.Find(Id(2))!.Cell);
        Assert.Equal(4, match.State.Battle.Find(Id(3))!.Cell);
        Assert.Equal(5, match.State.Battle.Find(Id(4))!.Cell);
    }

    [Fact]
    public void Replay_roundtrips_custom_rule_strategies_and_rejects_mismatched_ones()
    {
        var rules = WithVictory("first-fall", new FirstFallOutcomePolicy());
        var match = KernelMatch.Create(13, TwoVersusTwo(), rules: rules);
        ForceSettlementAfterOneCasualty(match);
        var log = match.ExportReplay();
        Assert.Equal("victory=first-fall;settlement=armor-absorption;movement=compact-front-first;unarmed=unarmed-basic", log.Rules.Signature);

        var same = KernelMatch.Replay(
            log,
            new KernelRuleset(KernelRuleset.BaselineId, TimingPolicySet.Default, ActionRegistry.Default, Rules: rules));
        Assert.True(same.Ok, same.Failure?.Code.ToString());
        Assert.Equal(KernelOutcome.Player0Win, same.Match!.State.Battle.Outcome);
        Assert.Equal(log.FinalDigest, same.Match.ExportReplay().FinalDigest);

        var mismatched = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.False(mismatched.Ok);
        Assert.Equal(ReplayFailureCode.ConfigurationMismatch, mismatched.Failure!.Code);
    }

    [Fact]
    public void Concept_strategies_do_not_override_an_explicit_kernel_policy()
    {
        var policies = new TimingPolicySet { Outcome = new FixedOutcomePolicy(KernelOutcome.Draw) };
        var match = KernelMatch.Create(17, TwoVersusTwo(), policies: policies, rules: RuleSetLayout.Default);
        ForceSettlementAfterOneCasualty(match);
        Assert.Equal(KernelOutcome.Draw, match.State.Battle.Outcome);
    }

    private sealed class FixedOutcomePolicy(KernelOutcome outcome) : IRoundOutcomePolicy
    {
        public KernelOutcome Resolve(TimingContext ctx) => outcome;
    }
}

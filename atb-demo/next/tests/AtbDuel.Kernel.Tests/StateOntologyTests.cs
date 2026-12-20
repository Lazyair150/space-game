using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>W1–W4 red tests: state facts, batch registry, pushed sources and derivation absence.</summary>
public sealed class StateOntologyTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 1, 2, 1);
    private static readonly WeaponProfile Reserve = new("dull", "dull", -1, TargetMode.Single, 1, 1, 1);

    private static readonly IReadOnlyDictionary<string, SkillProfile> Skills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 3, TargetMode.Single, EffectKind.Damage, 4, 1, false),
        };

    private static KernelMatch Start(
        WeaponProfile? reserve = null,
        bool registerOrder = false)
    {
        var match = KernelMatch.Create(
            3,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, 10, currentWeapon: Blade, reserveWeapon: reserve),
                UnitSeed.Battle(4, KernelSide.Player1, 4, 100, 20),
            ],
            skills: Skills);
        if (registerOrder)
        {
            Assert.True(match.RegisterOrderAbility(1, 77));
        }

        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return match;
    }

    [Fact]
    public void State_facts_are_first_class_and_compose_with_explicit_precedence()
    {
        var ledger = new StateFactLedger();
        const string subject = "unit:U1";
        Assert.False(ledger.Query(subject).Exists);

        ledger.SetTruth(StateFactKind.Exists, subject, true, "unit", "seeded", 0, StateFactVisibility.Public);
        ledger.SetTruth(StateFactKind.Frozen, subject, true, "test", "ice", 1, StateFactVisibility.Public);
        Assert.True(ledger.Query(subject).Exists);
        Assert.True(ledger.Query(subject).Frozen);
        Assert.True(ledger.Query(subject).CanAct);

        ledger.SetTruth(StateFactKind.Dead, subject, true, "test", "hp-zero", 2, StateFactVisibility.Public);
        ledger.SetTruth(StateFactKind.Lost, subject, true, "test", "source-consumed", 2, StateFactVisibility.OwnerPrivate);
        var dead = ledger.Query(subject);
        Assert.True(dead.Exists);
        Assert.True(dead.Dead);
        Assert.False(dead.Frozen);
        Assert.True(dead.Lost);
        Assert.False(dead.CanAct);

        ledger.SetTruth(StateFactKind.Exists, subject, false, "test", "unregistered", 3, StateFactVisibility.Public);
        var absent = ledger.Query(subject);
        Assert.False(absent.Exists);
        Assert.False(absent.Dead);
        Assert.False(absent.Frozen);
        Assert.False(absent.Lost);
        Assert.False(absent.CanAct);
    }

    [Fact]
    public void BeginBattle_batch_registers_the_entity_action_slots_and_source_slots()
    {
        var match = Start(registerOrder: true);
        var facts = match.State.Facts;

        Assert.True(facts.Query(StateSubjects.Unit(Id(1))).Exists);
        Assert.True(facts.Query(StateSubjects.ActionSlot(Id(1), ActionLockSlot.Combat)).Exists);
        Assert.True(facts.Query(StateSubjects.ActionSlot(Id(1), ActionLockSlot.Prep)).Exists);
        Assert.True(facts.Query(StateSubjects.Ability(Id(1), "weapon:1")).Exists);
        Assert.True(facts.Query(StateSubjects.Ability(Id(1), "order:77")).Exists);
        Assert.True(match.State.Registry.IsRegistered(StateSubjects.Ability(Id(1), "weapon:1")));

        Assert.False(match.RegisterOrderAbility(1, 77));
        Assert.False(match.RegisterOrderAbility(1, 78));
    }

    [Fact]
    public void Derive_reads_pushed_sources_and_omits_an_ability_after_its_weapon_is_consumed()
    {
        var match = Start();
        var pending = Id(1);
        Assert.Contains(match.DeriveActionSources(pending), source => source.ActionId == BaselineActions.CombatSkill);

        var skill = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.CombatSkill, Id(4)),
        ]));
        Assert.True(skill.Accepted, skill.Reject?.ToString());
        Assert.Equal(16, match.State.Battle.Find(Id(4))!.Hp);

        var source = StateSubjects.Ability(pending, "weapon:1");
        Assert.True(match.State.Facts.Query(source).Lost);
        Assert.DoesNotContain(match.DeriveActionSources(pending), candidate => candidate.ActionId == BaselineActions.CombatSkill);
    }

    [Fact]
    public void Switching_weapon_changes_the_registered_source_used_by_the_very_next_step()
    {
        var match = Start(reserve: Reserve);
        var pending = Id(1);
        var switchThenSkill = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.CombatSkill, Id(4)),
        ]));
        Assert.False(switchThenSkill.Accepted);
        Assert.Equal(ActionRejectCode.NoSkillAvailable, switchThenSkill.Reject?.Code);

        // No damage was committed by the rejected compound plan.
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
        Assert.Equal(pending, match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Frozen_is_a_guard_while_lost_weapon_skill_is_structural_absence()
    {
        var match = Start();
        var pending = Id(1);
        Assert.True(match.SetFrozen(pending, true));
        Assert.Empty(match.DeriveActionSources(pending));
        var frozen = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.CombatAttack, Id(4)),
        ]));
        Assert.False(frozen.Accepted);
        Assert.Equal(ActionRejectCode.ActorFrozen, frozen.Reject?.Code);

        Assert.True(match.SetFrozen(pending, false));
        Assert.Contains(match.DeriveActionSources(pending), candidate => candidate.ActionId == BaselineActions.CombatAttack);
        Assert.DoesNotContain(match.DeriveActionSources(pending), candidate => candidate.ActionId == BaselineActions.CombatOrder);
    }

    [Fact]
    public void Installed_order_is_a_pushed_source_and_absent_when_not_installed()
    {
        var plain = Start();
        Assert.DoesNotContain(plain.DeriveActionSources(Id(1)), candidate => candidate.ActionId == BaselineActions.CombatOrder);

        var installed = Start(registerOrder: true);
        Assert.Contains(installed.DeriveActionSources(Id(1)), candidate =>
            candidate.ActionId == BaselineActions.CombatOrder && candidate.OrderId == 77);
    }

    [Fact]
    public void Facts_and_registration_survive_replay_as_part_of_the_projected_digest()
    {
        var original = Start(registerOrder: true);
        Assert.True(original.SetFrozen(Id(4), true));
        var log = original.ExportReplay();
        var rebuilt = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(rebuilt.Ok, rebuilt.Failure?.ToString());
        Assert.True(rebuilt.Match!.State.Facts.Query(StateSubjects.Unit(Id(4))).Frozen);
        Assert.True(rebuilt.Match.State.Registry.IsRegistered(StateSubjects.Ability(Id(1), "order:77")));
        Assert.Equal(log.FinalDigest, rebuilt.Match.ExportReplay().FinalDigest);
    }

    [Fact]
    public void Absent_current_weapon_and_a_frozen_only_ally_are_not_derived_as_sources()
    {
        var match = KernelMatch.Create(
            3,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 10),
                UnitSeed.Battle(2, KernelSide.Player0, 2, 100, maxHp: 10, currentWeapon: Blade),
                UnitSeed.Battle(4, KernelSide.Player1, 4, 100, maxHp: 20),
            ],
            skills: Skills);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.DoesNotContain(match.DeriveActionSources(Id(1)), source => source.ActionId == BaselineActions.CombatAttack);
        Assert.Contains(match.DeriveActionSources(Id(1)), source => source.ActionId == BaselineActions.PrepSwap);

        Assert.True(match.SetFrozen(Id(2), true));
        Assert.DoesNotContain(match.DeriveActionSources(Id(1)), source => source.ActionId == BaselineActions.PrepSwap);
    }
}

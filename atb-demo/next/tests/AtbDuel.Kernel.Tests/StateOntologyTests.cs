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
        bool registerOrder = false,
        int actorCell = 1,
        int targetCell = 4,
        int targetHp = 20)
    {
        var match = KernelMatch.Create(
            3,
            [
                UnitSeed.Battle(1, KernelSide.Player0, actorCell, 1, 10, currentWeapon: Blade, reserveWeapon: reserve),
                UnitSeed.Battle(4, KernelSide.Player1, targetCell, 100, targetHp),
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
    public void Facts_are_authoritative_when_legacy_dead_mirror_is_stale()
    {
        var match = Start();
        var pending = Id(1);
        var subject = StateSubjects.Unit(pending);
        // G2 red contract: a fact is the authority, not the convenience Dead flag on UnitState.
        // Simulate a drifted mirror by writing only the ledger, the way an outer adapter could.
        match.State.Facts.SetTruth(
            StateFactKind.Dead, subject, true, "test", "drifted-legacy-mirror",
            match.State.Battle.WorldTick, StateFactVisibility.Public);
        Assert.False(match.State.Battle.Find(pending)!.Dead);
        Assert.True(match.State.Facts.Query(StateSubjects.ActionSlot(pending, ActionLockSlot.Combat)).Exists);

        var attack = match.SubmitPlan(new KernelPlan(
            [new PlanStep(BaselineActions.CombatAttack, Id(4))]));

        Assert.False(attack.Accepted);
        Assert.Equal(ActionRejectCode.ActorDead, attack.Reject?.Code);
    }

    [Fact]
    public void Dead_fact_rejects_freeze_and_keeps_legacy_mirror_private()
    {
        var match = Start();
        var pending = Id(1);
        var subject = StateSubjects.Unit(pending);
        match.State.Facts.SetTruth(
            StateFactKind.Dead, subject, true, "test", "dead-entity",
            match.State.Battle.WorldTick, StateFactVisibility.Public);

        Assert.False(match.SetFrozen(pending, true));
        Assert.Null(match.State.Facts.Find(subject, StateFactKind.Frozen));
        Assert.False(typeof(UnitState).GetProperty(nameof(UnitState.Dead))!.SetMethod!.IsPublic);
    }

    [Fact]
    public void BeginBattle_batch_registers_the_entity_action_slots_and_source_slots()
    {
        var match = Start(registerOrder: true);
        var facts = match.State.Facts;

        Assert.True(facts.Query(StateSubjects.Unit(Id(1))).Exists);
        Assert.True(facts.Query(StateSubjects.ActionSlot(Id(1), ActionLockSlot.Combat)).Exists);
        Assert.True(facts.Query(StateSubjects.ActionSlot(Id(1), ActionLockSlot.Prep)).Exists);
        var weaponSubject = StateSubjects.Weapon(Id(1), new WeaponInstanceId(Id(1), 1));
        Assert.True(facts.Query(weaponSubject).Exists);
        Assert.True(facts.Query(StateSubjects.Ability(Id(1), "order:77")).Exists);
        Assert.True(match.State.Registry.IsRegistered(weaponSubject));

        Assert.False(match.RegisterOrderAbility(1, 77));
        Assert.False(match.RegisterOrderAbility(1, 78));
    }

    [Fact]
    public void Weapon_category_alone_does_not_register_or_grant_a_skill_action()
    {
        var match = Start();
        var pending = Id(1);
        Assert.DoesNotContain(
            match.DeriveActionSources(pending),
            source => source.ActionId == BaselineActions.CombatUseSkill);

        var rejected = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.CombatUseSkill, Id(4)),
        ]));
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.NoSkillAvailable, rejected.Reject?.Code);
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
        var weaponSubject = StateSubjects.Weapon(pending, new WeaponInstanceId(pending, 1));
        Assert.False(match.State.Facts.Query(weaponSubject).Lost);
    }

    [Fact]
    public void Switching_weapon_changes_the_registered_source_used_by_the_very_next_step()
    {
        var match = Start(reserve: Reserve);
        var pending = Id(1);
        var switchThenSkill = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.CombatUseSkill, Id(4)),
        ]));
        Assert.False(switchThenSkill.Accepted);
        Assert.Equal(ActionRejectCode.NoSkillAvailable, switchThenSkill.Reject?.Code);

        // No damage was committed by the rejected compound plan.
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
        Assert.Equal(pending, match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Weapon_registry_records_carry_lifecycle_and_reveal_state()
    {
        var match = Start(reserve: Reserve);
        var pending = Id(1);
        var currentSubject = StateSubjects.Weapon(pending, new WeaponInstanceId(pending, 1));
        var reserveSubject = StateSubjects.Weapon(pending, new WeaponInstanceId(pending, 2));

        Assert.True(match.State.Registry.Find(currentSubject) is { Kind: RegistryRecordKind.Weapon, Revealed: true });
        Assert.True(match.State.Registry.Find(reserveSubject) is { Kind: RegistryRecordKind.Weapon, Revealed: false });
        Assert.True(match.State.Facts.Query(currentSubject).Exists);
        Assert.False(match.State.Facts.Query(currentSubject).Lost);

        Assert.True(match.State.Registry.Find(currentSubject) is { Kind: RegistryRecordKind.Weapon, Revealed: true });
        Assert.True(match.State.Registry.Find(reserveSubject) is { Kind: RegistryRecordKind.Weapon, Revealed: false });
        Assert.True(match.State.Facts.Query(currentSubject).Exists);
        Assert.False(match.State.Facts.Query(currentSubject).Lost);
        Assert.True(match.State.Facts.Query(reserveSubject).Exists);
        Assert.False(match.State.Facts.Query(reserveSubject).Lost);
    }

    [Fact]
    public void Unregistered_action_slot_is_absent_from_sources_and_rejects_its_actions()
    {
        var match = Start(reserve: Reserve);
        var pending = Id(1);
        Assert.Contains(match.DeriveActionSources(pending), source => source.ActionId == BaselineActions.CombatAttack);
        Assert.Contains(match.DeriveActionSources(pending), source => source.ActionId == BaselineActions.PrepSwitch);

        Assert.True(match.State.Registry.Unregister(
            StateSubjects.ActionSlot(pending, ActionLockSlot.Combat),
            match.State.Facts,
            "test.unregister",
            match.State.Battle.WorldTick));

        Assert.False(match.State.Facts.Query(StateSubjects.ActionSlot(pending, ActionLockSlot.Combat)).Exists);
        Assert.DoesNotContain(match.DeriveActionSources(pending), source => source.ActionId == BaselineActions.CombatAttack);
        Assert.Contains(match.DeriveActionSources(pending), source => source.ActionId == BaselineActions.PrepSwitch);

        var attack = match.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(4))]));
        Assert.False(attack.Accepted);
        Assert.Equal(ActionRejectCode.ModuleUnavailable, attack.Reject?.Code);
        Assert.False(match.State.Battle.Find(pending)!.Acted);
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
    public void Barehand_attack_remains_derived_without_a_current_weapon_while_a_frozen_ally_is_not_a_swap_source()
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
        var barehandAttack = Assert.Single(
            match.DeriveActionSources(Id(1)),
            source => source.ActionId == BaselineActions.CombatAttack);
        Assert.Equal("attack-barehand", barehandAttack.slot);
        Assert.Contains(match.DeriveActionSources(Id(1)), source => source.ActionId == BaselineActions.PrepSwap);
        // Barehand uses the fixed range-1 profile: the far enemy is out of range even though
        // the attack source itself is present.
        var barehandPlan = match.PreviewPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(4))]));
        Assert.False(barehandPlan.Accepted);
        Assert.Equal(ActionRejectCode.TargetOutOfRange, barehandPlan.Reject?.Code);

        Assert.True(match.SetFrozen(Id(2), true));
        Assert.DoesNotContain(match.DeriveActionSources(Id(1)), source => source.ActionId == BaselineActions.PrepSwap);
    }

    private sealed class StageReportingOrderPort : IOrderActionPort
    {
        private static readonly OrderSkillSpec Skill = new(
            "sk-stage", EffectKind.Damage, TargetSide.Enemy, TargetMode.Group, 5, 1, 1, false);

        public IReadOnlyList<OrderStageTransition> Stages { get; } =
        [
            new(0, OrderStageState.Created, 0, "prepare", true, 0, 0, 0, 2, 0),
            new(1, OrderStageState.Operating, 1, "operate", true, 1, 1, 1, 2, 1),
            new(2, OrderStageState.Gate, 2, "gate", true, 2, 2, 1, 2, 2),
        ];

        public OrderActionPreview PreviewOrder(OrderActionRequest request)
            => new(OrderActionReadiness.Feasible, 2, 3) { Skill = Skill };

        public OrderActionExecution ExecuteOrder(OrderActionRequest request)
            => new(OrderActionOutcome.Delivered, 2, 2, 3, 2) { Skill = Skill, Stages = Stages };
    }

    [Fact]
    public void Order_stage_transitions_accrue_on_the_registered_order_instance_subject()
    {
        var port = new StageReportingOrderPort();
        var match = KernelMatch.Create(
            3,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, 10),
                UnitSeed.Battle(4, KernelSide.Player1, 4, 100, 20),
            ],
            orderActions: port);
        Assert.True(match.RegisterOrderAbility(1, 77));
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        var orderSubject = StateSubjects.OrderRun(Id(1), 77);
        Assert.True(match.State.Registry.Find(orderSubject) is { Kind: RegistryRecordKind.OrderExecution, OrderId: 77, OrderStage: null });
        Assert.True(match.State.Facts.Query(orderSubject).Exists);
        Assert.Null(match.State.Facts.Find(orderSubject, StateFactKind.OrderStage));

        var submitted = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.CombatOrder, null, 77, "1.2.3"),
        ]));
        Assert.True(submitted.Accepted, submitted.Reject?.ToString());

        var record = match.State.Registry.Find(orderSubject);
        Assert.Equal(
            (OrderStageState.Gate, 2, "gate", 2),
            (record!.OrderStage!.State, record.OrderStage.StageIndex, record.OrderStage.StageName, record.OrderStage.SchedulerTick));
        var fact = match.State.Facts.Find(orderSubject, StateFactKind.OrderStage);
        Assert.NotNull(fact);
        Assert.Equal(StateFactVisibility.OwnerPrivate, fact!.Visibility);
        Assert.Equal("order-macro", fact.Source);
        Assert.Equal(OrderStageState.Gate, fact.OrderStage!.State);
        Assert.Equal(2, fact.OrderStage.StageIndex);

        var reachedEntries = match.Events.Where(e => e.Event is OrderStageReached).ToArray();
        var reached = reachedEntries.Select(e => (OrderStageReached)e.Event).ToArray();
        Assert.Equal(
            [OrderStageState.Created, OrderStageState.Operating, OrderStageState.Gate],
            reached.Select(e => e.Stage.State).ToArray());
        Assert.All(reached, e => Assert.Equal((Id(1), 77), (e.Actor, e.OrderId)));

        // Causal chain: action step -> stage events -> order-stage fact cites its own stage event.
        var orderStepEntry = match.Events.Last(e => e.Event is ActionStepExecuted { ActionId: BaselineActions.CombatOrder });
        Assert.Equal(orderStepEntry.Sequence, reachedEntries[0].CauseEventId);
        Assert.Equal(reachedEntries[0].Sequence, reachedEntries[1].CauseEventId);
        Assert.Equal(reachedEntries[1].Sequence, reachedEntries[2].CauseEventId);
        Assert.Equal(reachedEntries[^1].Sequence, fact.CauseEventId);

        // Owner-private audience; no public projection fields leak order id/progress.
        var description = reached[0].Describe();
        Assert.Equal((FactKind.OrderStageReached, FactAudience.Owner), (description.Kind, description.Audience));
        Assert.Equal(19, (int)description.Kind);
        Assert.Equal(77, description.OwnerExtra.OrderId);
        Assert.Null(description.Public.OrderId);
    }

    [Fact]
    public void Kernel_events_form_a_causal_chain_and_death_fact_cites_the_damage_event()
    {
        var match = KernelMatch.Create(
            3,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 10, currentWeapon: Blade with { Range = 3 }),
                UnitSeed.Battle(4, KernelSide.Player1, 4, 100, maxHp: 2),
            ],
            skills: Skills);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        var submitted = match.SubmitPlan(new KernelPlan([
            new PlanStep(BaselineActions.CombatAttack, Id(4)),
        ]));
        Assert.True(submitted.Accepted, submitted.Reject?.ToString());

        var logged = match.Events;
        var step = Assert.Single(logged, entry => entry.Event is ActionStepExecuted);
        var damage = Assert.Single(logged, entry => entry.Event is DamageDealt);
        var died = Assert.Single(logged, entry => entry.Event is UnitDied);
        Assert.Null(step.CauseEventId);
        Assert.Equal(step.Sequence, damage.CauseEventId);
        Assert.Equal(damage.Sequence, died.CauseEventId);
        Assert.True(step.Sequence < damage.Sequence && damage.Sequence < died.Sequence);
        Assert.Equal(logged.Count, logged.Select(entry => entry.Sequence).Distinct().Count());

        var deadFact = match.State.Facts.Find(StateSubjects.Unit(Id(4)), StateFactKind.Dead);
        Assert.NotNull(deadFact);
        Assert.Equal(damage.Sequence, deadFact!.CauseEventId);
    }
}

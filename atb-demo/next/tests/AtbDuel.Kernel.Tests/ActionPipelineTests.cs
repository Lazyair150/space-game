using System.Text;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class ActionPipelineTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);
    private static readonly WeaponProfile BladeBackup = new("blade-backup", "blade", 1, TargetMode.Single, 1, 1, 1);
    private static readonly WeaponProfile Ranged = new("ranged", "ranged", -1, TargetMode.Random, 2, 1, 3);
    private static readonly WeaponProfile GroupWeapon = new("group", "group", 0, TargetMode.Group, 2, 2, 2);

    private static readonly IReadOnlyDictionary<string, SkillProfile> Skills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 1, TargetMode.Single, EffectKind.Damage, 4, 1, false),
            ["ranged"] = new("ranged", TargetSide.Enemy, 3, TargetMode.Single, EffectKind.Damage, 5, 1, false),
            ["healer"] = new("healer", TargetSide.Ally, 2, TargetMode.Group, EffectKind.Heal, 3, 0, true),
        };

    private static (KernelMatch Match, UnitId Actor) StartPending(
        UnitSeed[] units,
        ActionRegistry? actions = null,
        IReadOnlyDictionary<string, SkillProfile>? skills = null,
        TimingPolicySet? policies = null,
        ulong seed = 1)
    {
        var match = KernelMatch.Create(seed, units, policies, actions, skills ?? Skills);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return (match, Id(1));
    }

    private static string DumpState(KernelMatch match)
    {
        var sb = new StringBuilder();
        var b = match.State.Battle;
        sb.Append($"rev={match.Revision};phase={b.Phase};round={b.Round};tick={b.WorldTick};stop={b.StopTick};pending={b.PendingUnitId};outcome={b.Outcome};events={match.Events.Count}");
        foreach (var u in b.Units.OrderBy(u => u.Id))
        {
            var cur = u.Current is null ? "-" : $"{u.Current.Profile.Id}:{u.Current.InstanceId.Ordinal}:{u.Current.Revealed}";
            var res = u.Reserve is null ? "-" : $"{u.Reserve.Profile.Id}:{u.Reserve.InstanceId.Ordinal}:{u.Reserve.Revealed}";
            sb.Append($"|u{u.Id}:s{u.Side};c{u.Cell};hp{u.Hp}/{u.MaxHp};dead{u.Dead};acted{u.Acted};p{u.Progress}/{u.TickTarget};mod{u.WeaponTickModifier};cur{cur};res{res}");
        }

        return sb.ToString();
    }

    private static string DescribeEvents(KernelMatch match)
    {
        var sb = new StringBuilder();
        foreach (var e in match.Events)
        {
            sb.Append($"{e.Revision}#{e.Sequence}:{e.Event.GetType().Name};");
            switch (e.Event)
            {
                case DamageDealt d:
                    sb.Append($"{d.Source}>{d.Target}:{d.Amount}:{d.BeforeHp}>{d.AfterHp};");
                    break;
                case Healed h:
                    sb.Append($"{h.Source}>{h.Target}:{h.Amount}:{h.BeforeHp}>{h.AfterHp};");
                    break;
                case RandomResolved r:
                    sb.Append($"{r.Purpose}:{r.CandidateCount}:{r.Index}:{r.Picked};");
                    break;
                case ActionSkipped s:
                    sb.Append($"{s.ActionId}:{s.Reason};");
                    break;
                case ActionStepExecuted a:
                    sb.Append($"{a.ActionId}:{a.LockSlot}:{a.Target};");
                    break;
                case WeaponConsumed w:
                    sb.Append($"{w.Unit}:{w.Consumed.Ordinal}:{w.Promoted?.Ordinal};");
                    break;
            }
        }

        return sb.ToString();
    }

    private static KernelPlan Plan(params PlanStep[] steps) => new(steps);

    private sealed class FocusAction : IActionDefinition
    {
        public string ActionId => "test.focus";
        public ActionLockSlot LockSlot => ActionLockSlot.Prep;

        public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
        {
            if (step.TargetUnitId is not null)
            {
                return ActionRejectCode.TargetNotAllowed;
            }

            return actor.Hp >= actor.MaxHp ? ActionRejectCode.NoLegalTarget : null;
        }

        public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
            => ctx.ApplyHeal(actor, actor, 5);
    }

    [Fact]
    public void Default_registry_lists_baseline_actions_and_unknown_actions_are_rejected()
    {
        Assert.Equal(
            ["prep.swap", "prep.switch", "combat.attack", "combat.skill", "combat.order"],
            ActionRegistry.Default.Definitions.Select(d => d.ActionId).ToArray());

        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        var rev = match.Revision;
        var eventCount = match.Events.Count;

        var unknown = Plan(new PlanStep("missing.action"));
        var preview = match.PreviewPlan(unknown);
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.UnknownAction, preview.Reject!.Code);
        Assert.Equal(0, preview.Reject.StepIndex);

        var submit = match.SubmitPlan(unknown);
        Assert.False(submit.Accepted);
        Assert.Equal(ActionRejectCode.UnknownAction, submit.Reject!.Code);
        Assert.Equal(rev, match.Revision);
        Assert.Equal(eventCount, match.Events.Count);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);

        var duplicateLock = Plan(
            new PlanStep(BaselineActions.PrepSwap, Id(2)),
            new PlanStep(BaselineActions.PrepSwitch));
        var dupPreview = match.PreviewPlan(duplicateLock);
        Assert.False(dupPreview.Accepted);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, dupPreview.Reject!.Code);
        Assert.Equal(1, dupPreview.Reject.StepIndex);
        Assert.False(match.SubmitPlan(duplicateLock).Accepted);
        Assert.Equal(rev, match.Revision);
    }

    [Fact]
    public void Deterministic_attack_preview_matches_resolution_and_has_no_side_effects()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 5),
        ]);
        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, Id(2)));
        var before = DumpState(match);

        var preview = match.PreviewPlan(plan);
        Assert.Equal(before, DumpState(match));
        Assert.True(preview.Accepted);
        Assert.Null(preview.Reject);
        var step = Assert.Single(preview.Steps);
        Assert.Null(step.Reject);
        Assert.Equal(ActionLockSlot.Combat, step.LockSlot);
        var predicted = step.Effects.Where(e => e.Kind == PreviewEffectKind.Damage).ToArray();
        Assert.Equal([2, 2], predicted.Select(e => e.Value!.Value).ToArray());
        Assert.All(predicted, e => Assert.Equal(Id(2), e.Unit));

        var submission = match.SubmitPlan(plan);
        Assert.True(submission.Accepted);
        Assert.Null(submission.Reject);

        var damages = match.Events.Select(e => e.Event).OfType<DamageDealt>().ToArray();
        Assert.Equal([(2, 2, 5, 3), (2, 2, 3, 1)], damages.Select(d => (d.Amount, d.Amount, d.BeforeHp, d.AfterHp)).ToArray());
        Assert.All(damages, d =>
        {
            Assert.Equal(Id(1), d.Source);
            Assert.Equal(Id(2), d.Target);
        });
        Assert.Equal(1, match.State.Battle.Find(Id(2))!.Hp);
        Assert.False(match.State.Battle.Find(Id(2))!.Dead);
        Assert.Null(match.State.Battle.PendingUnitId);
        Assert.Equal(1, match.State.Battle.Round);
    }

    [Fact]
    public void Random_attack_preview_is_candidate_only_and_repeated_preview_does_not_consume_rng()
    {
        (KernelMatch Match, UnitId Actor) Build(ulong seed) => StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 2, currentWeapon: Ranged),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 5),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, hp: 5),
        ], seed: seed);

        var (previewed, _) = Build(42);
        var plan = Plan(new PlanStep(BaselineActions.CombatAttack));
        var before = DumpState(previewed);
        for (var i = 0; i < 3; i++)
        {
            var p = previewed.PreviewPlan(plan);
            Assert.True(p.Accepted);
            var effects = p.Steps[0].Effects;
            var random = effects.Where(e => e.Kind == PreviewEffectKind.RandomChoice).ToArray();
            Assert.Equal([2, 2], random.Select(e => e.CandidateCount!.Value).ToArray());
            Assert.All(random, e => Assert.Equal(1, e.Value));
            Assert.DoesNotContain(effects, e => e.Kind == PreviewEffectKind.Damage);
        }

        Assert.Equal(before, DumpState(previewed));
        Assert.True(previewed.SubmitPlan(plan).Accepted);

        var (direct, _) = Build(42);
        Assert.True(direct.SubmitPlan(plan).Accepted);

        Assert.Equal(DumpState(direct), DumpState(previewed));
        Assert.Equal(DescribeEvents(direct), DescribeEvents(previewed));
        Assert.Equal(2, previewed.Events.Count(e => e.Event is RandomResolved { Purpose: "AttackTarget" }));
        Assert.Equal(2, previewed.Events.Count(e => e.Event is DamageDealt));
        Assert.Equal(8, previewed.State.Battle.Find(Id(2))!.Hp + previewed.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Skill_damages_consumes_current_weapon_and_promotes_reserve()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 3, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);
        var plan = Plan(new PlanStep(BaselineActions.CombatSkill, Id(2)));
        var before = DumpState(match);

        var preview = match.PreviewPlan(plan);
        Assert.Equal(before, DumpState(match));
        Assert.True(preview.Accepted);
        var effects = preview.Steps[0].Effects;
        var predicted = Assert.Single(effects, e => e.Kind == PreviewEffectKind.Damage);
        Assert.Equal(4, predicted.Value);
        Assert.Equal(Id(2), predicted.Unit);
        Assert.Contains(effects, e => e.Kind == PreviewEffectKind.WeaponConsumed && e.Unit == Id(1));

        Assert.True(match.SubmitPlan(plan).Accepted);
        var damage = Assert.Single(match.Events.Select(e => e.Event).OfType<DamageDealt>());
        Assert.Equal((4, 10, 6), (damage.Amount, damage.BeforeHp, damage.AfterHp));
        var consumed = Assert.Single(match.Events.Select(e => e.Event).OfType<WeaponConsumed>());
        Assert.Equal(Id(1), consumed.Unit);
        Assert.Equal(new WeaponInstanceId(Id(1), 1), consumed.Consumed);
        Assert.Equal(new WeaponInstanceId(Id(1), 2), consumed.Promoted);

        var actor = match.State.Battle.Find(Id(1))!;
        Assert.Equal("blade-backup", actor.Current!.Profile.Id);
        Assert.Null(actor.Reserve);
        Assert.True(actor.Current.Revealed);
        Assert.Equal(1, actor.WeaponTickModifier);
        Assert.Equal(3, actor.TickTarget);
        Assert.Equal(6, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(1, match.State.Battle.Round);
    }

    // ADR 16 / 决策 B (2026-12-18): old expectation "gate accepts, execution skips" was replaced
    // (not deleted) with "gate rejects via ordered simulation". The skill consumes the only
    // weapon, so the following switch is illegal; the whole plan is now refused at submission,
    // side-effect free. See 16 §2 decision two and supersession-register.
    [Fact]
    public void Combat_before_switch_is_rejected_at_submission_by_ordered_simulation()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);
        var plan = Plan(
            new PlanStep(BaselineActions.CombatSkill, Id(2)),
            new PlanStep(BaselineActions.PrepSwitch));
        var before = DumpState(match);

        // Preview and submission agree: the ordered simulation rejects step 1 (ReserveMissing).
        var preview = match.PreviewPlan(plan);
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.ReserveMissing, preview.Reject!.Code);
        Assert.Equal(1, preview.Reject.StepIndex);

        var submission = match.SubmitPlan(plan);
        Assert.False(submission.Accepted);
        Assert.Equal(ActionRejectCode.ReserveMissing, submission.Reject!.Code);
        Assert.Equal(1, submission.Reject.StepIndex);

        // Nothing was committed: no skill damage, no weapon consumed, no action consumed.
        Assert.Equal(before, DumpState(match));
        Assert.DoesNotContain(match.Events, e => e.Event is WeaponConsumed or DamageDealt or ActionSkipped or ActionConsumed);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId); // pending unchanged on rejection
    }

    [Fact]
    public void Prep_switch_first_changes_combat_view_and_resolves_with_new_weapon()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, currentWeapon: Blade, reserveWeapon: Ranged),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);

        var meleeAlone = Plan(new PlanStep(BaselineActions.CombatSkill, Id(2)));
        var before = DumpState(match);
        var meleePreview = match.PreviewPlan(meleeAlone);
        Assert.False(meleePreview.Accepted);
        Assert.Equal(ActionRejectCode.TargetOutOfRange, meleePreview.Reject!.Code);
        Assert.False(match.SubmitPlan(meleeAlone).Accepted);
        Assert.Equal(before, DumpState(match));

        var combo = Plan(
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.CombatSkill, Id(2)));
        var preview = match.PreviewPlan(combo);
        Assert.True(preview.Accepted);
        Assert.Equal(PreviewEffectKind.SwitchWeapon, preview.Steps[0].Effects[0].Kind);
        var predictedDamage = Assert.Single(preview.Steps[1].Effects, e => e.Kind == PreviewEffectKind.Damage);
        Assert.Equal(5, predictedDamage.Value);
        Assert.Equal(before, DumpState(match));

        Assert.True(match.SubmitPlan(combo).Accepted);
        var events = match.Events.Select(e => e.Event).ToList();
        Assert.IsType<ActionStepExecuted>(events.First(e => e is ActionStepExecuted));
        Assert.Contains(events, e => e is WeaponSwitched);
        Assert.Contains(events, e => e is DamageDealt { Amount: 5, BeforeHp: 10, AfterHp: 5 });
        var consumed = Assert.Single(events.OfType<WeaponConsumed>());
        Assert.Equal(new WeaponInstanceId(Id(1), 2), consumed.Consumed);
        Assert.Equal(new WeaponInstanceId(Id(1), 1), consumed.Promoted);
        var actor = match.State.Battle.Find(Id(1))!;
        Assert.Equal("blade", actor.Current!.Profile.Id);
        Assert.Null(actor.Reserve);
        Assert.True(actor.Current.Revealed);
        Assert.Equal(5, match.State.Battle.Find(Id(2))!.Hp);
    }

    [Fact]
    public void Prep_swap_then_attack_uses_post_swap_cell()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, currentWeapon: Blade),
            UnitSeed.Battle(3, KernelSide.Player0, 3, 50),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);

        var attackAlone = Plan(new PlanStep(BaselineActions.CombatAttack, Id(2)));
        Assert.Equal(ActionRejectCode.TargetOutOfRange, match.PreviewPlan(attackAlone).Reject!.Code);

        var combo = Plan(
            new PlanStep(BaselineActions.PrepSwap, Id(3)),
            new PlanStep(BaselineActions.CombatAttack, Id(2)));
        var preview = match.PreviewPlan(combo);
        Assert.True(preview.Accepted);
        Assert.Contains(preview.Steps[0].Effects, e => e.Kind == PreviewEffectKind.Swap);
        Assert.Equal([2, 2], preview.Steps[1].Effects.Where(e => e.Kind == PreviewEffectKind.Damage).Select(e => e.Value!.Value).ToArray());

        Assert.True(match.SubmitPlan(combo).Accepted);
        Assert.Equal(3, match.State.Battle.Find(Id(1))!.Cell);
        Assert.Equal(2, match.State.Battle.Find(Id(3))!.Cell);
        Assert.Equal(6, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Contains(match.Events, e => e.Event is UnitsSwapped { Actor.Value: 1, Target.Value: 3, ActorCell: 2, TargetCell: 3 });
        Assert.Equal(2, match.Events.Count(e => e.Event is DamageDealt));
        Assert.True(match.State.Battle.Find(Id(3))!.Acted == false);
        Assert.Null(match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Ally_group_heal_caps_at_max_hp_and_still_consumes_weapon()
    {
        var healerWeapon = new WeaponProfile("staff", "healer", 0, TargetMode.Single, 1, 1, 1);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 10, hp: 8, currentWeapon: healerWeapon, reserveWeapon: BladeBackup),
            UnitSeed.Battle(3, KernelSide.Player0, 2, 50, maxHp: 10, hp: 10),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);
        var plan = Plan(new PlanStep(BaselineActions.CombatSkill));

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted);
        var heals = preview.Steps[0].Effects.Where(e => e.Kind == PreviewEffectKind.Heal).ToArray();
        Assert.Equal([(Id(1), 2), (Id(3), 0)], heals.Select(h => (h.Unit!.Value, h.Value!.Value)).ToArray());
        Assert.Contains(preview.Steps[0].Effects, e => e.Kind == PreviewEffectKind.WeaponConsumed);

        Assert.True(match.SubmitPlan(plan).Accepted);
        var healed = match.Events.Select(e => e.Event).OfType<Healed>().ToArray();
        Assert.Equal([(Id(1), 2, 8, 10), (Id(3), 0, 10, 10)], healed.Select(h => (h.Target, h.Amount, h.BeforeHp, h.AfterHp)).ToArray());
        Assert.Contains(match.Events, e => e.Event is WeaponConsumed { Unit.Value: 1 });
        Assert.Equal("blade-backup", match.State.Battle.Find(Id(1))!.Current!.Profile.Id);
        Assert.Equal(10, match.State.Battle.Find(Id(1))!.Hp);
    }

    [Fact]
    public void Group_attack_hits_all_enemies_in_range_per_hit()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: GroupWeapon),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 5),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, hp: 5),
            UnitSeed.Battle(4, KernelSide.Player1, 6, 50, hp: 5),
        ]);
        var plan = Plan(new PlanStep(BaselineActions.CombatAttack));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted);
        var predicted = preview.Steps[0].Effects.Where(e => e.Kind == PreviewEffectKind.Damage).ToArray();
        Assert.Equal(4, predicted.Length);
        Assert.Equal([Id(2), Id(3), Id(2), Id(3)], predicted.Select(e => e.Unit!.Value).ToArray());
        Assert.All(predicted, e => Assert.Equal(2, e.Value));

        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(1, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(1, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(5, match.State.Battle.Find(Id(4))!.Hp);
        Assert.Equal(4, match.Events.Count(e => e.Event is DamageDealt));
    }

    [Fact]
    public void Random_skill_preview_lists_candidates_and_resolution_picks_distinct_targets()
    {
        var skills = new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 1, TargetMode.Single, EffectKind.Damage, 4, 1, false),
            ["ranged"] = new("ranged", TargetSide.Enemy, 4, TargetMode.Random, EffectKind.Damage, 2, 2, false),
        };
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 2, currentWeapon: Ranged),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, hp: 10),
            UnitSeed.Battle(4, KernelSide.Player1, 6, 50, hp: 10),
        ],
            skills: skills,
            seed: 9);
        var plan = Plan(new PlanStep(BaselineActions.CombatSkill));
        var before = DumpState(match);

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted);
        Assert.Equal(before, DumpState(match));
        var effects = preview.Steps[0].Effects;
        var random = Assert.Single(effects, e => e.Kind == PreviewEffectKind.RandomChoice);
        Assert.Equal(3, random.CandidateCount);
        Assert.Equal(2, random.Value);
        Assert.Contains(effects, e => e.Kind == PreviewEffectKind.WeaponConsumed);
        Assert.DoesNotContain(effects, e => e.Kind == PreviewEffectKind.Damage);

        Assert.True(match.SubmitPlan(plan).Accepted);
        var resolved = match.Events.Select(e => e.Event).OfType<RandomResolved>().ToArray();
        Assert.Equal(2, resolved.Length);
        Assert.All(resolved, r => Assert.Equal("SkillTarget", r.Purpose));
        Assert.Equal(2, resolved.Select(r => r.Picked).Distinct().Count());
        var damagedTargets = match.Events.Select(e => e.Event).OfType<DamageDealt>().Select(d => d.Target).ToArray();
        Assert.Equal(2, damagedTargets.Length);
        Assert.Equal(2, damagedTargets.Distinct().Count());
        Assert.All(damagedTargets, t => Assert.Equal(8, match.State.Battle.Find(t)!.Hp));
        Assert.Null(match.State.Battle.Find(Id(1))!.Current);
        Assert.Null(match.State.Battle.Find(Id(1))!.Reserve);
    }

    [Fact]
    public void Target_and_precondition_rejections_are_structured_without_commit()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, currentWeapon: Blade),
            UnitSeed.Battle(3, KernelSide.Player0, 2, 50),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        var rev = match.Revision;
        var eventCount = match.Events.Count;

        void AssertReject(KernelPlan plan, ActionRejectCode code, int stepIndex = 0)
        {
            var preview = match.PreviewPlan(plan);
            Assert.False(preview.Accepted);
            Assert.Equal(code, preview.Reject!.Code);
            Assert.Equal(stepIndex, preview.Reject.StepIndex);
            var submission = match.SubmitPlan(plan);
            Assert.False(submission.Accepted);
            Assert.Equal(code, submission.Reject!.Code);
            Assert.Equal(rev, match.Revision);
            Assert.Equal(eventCount, match.Events.Count);
        }

        AssertReject(Plan(new PlanStep(BaselineActions.CombatAttack)), ActionRejectCode.TargetRequired);
        AssertReject(Plan(new PlanStep(BaselineActions.CombatAttack, Id(3))), ActionRejectCode.TargetMustBeEnemy);
        AssertReject(Plan(new PlanStep(BaselineActions.CombatAttack, Id(2))), ActionRejectCode.TargetOutOfRange);
        AssertReject(Plan(new PlanStep(BaselineActions.CombatAttack, Id(99))), ActionRejectCode.TargetNotFound);
        AssertReject(Plan(new PlanStep(BaselineActions.PrepSwap)), ActionRejectCode.TargetRequired);
        AssertReject(Plan(new PlanStep(BaselineActions.PrepSwap, Id(1))), ActionRejectCode.TargetSelfNotAllowed);
        AssertReject(Plan(new PlanStep(BaselineActions.PrepSwap, Id(2))), ActionRejectCode.TargetMustBeAlly);
        AssertReject(Plan(new PlanStep(BaselineActions.PrepSwap, Id(99))), ActionRejectCode.TargetNotFound);
        AssertReject(Plan(new PlanStep(BaselineActions.PrepSwitch)), ActionRejectCode.ReserveMissing);
        AssertReject(Plan(new PlanStep(BaselineActions.PrepSwitch, Id(2))), ActionRejectCode.TargetNotAllowed);
        AssertReject(Plan(new PlanStep(BaselineActions.CombatSkill, Id(2))), ActionRejectCode.TargetOutOfRange);

        var (noWeapon, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        Assert.Equal(ActionRejectCode.NoCurrentWeapon, noWeapon.PreviewPlan(Plan(new PlanStep(BaselineActions.CombatSkill))).Reject!.Code);

        var unknownCategoryWeapon = new WeaponProfile("odd", "unknown-category", 0, TargetMode.Single, 1, 1, 1);
        var (noSkill, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: unknownCategoryWeapon),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        Assert.Equal(ActionRejectCode.NoSkillAvailable, noSkill.PreviewPlan(Plan(new PlanStep(BaselineActions.CombatSkill, Id(2)))).Reject!.Code);

        var shortRandomSkills = new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 1, TargetMode.Random, EffectKind.Damage, 2, 1, false),
        };
        var (noLegal, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ],
            skills: shortRandomSkills);
        Assert.Equal(ActionRejectCode.NoLegalTarget, noLegal.PreviewPlan(Plan(new PlanStep(BaselineActions.CombatSkill))).Reject!.Code);

        var nonAdjacentSwap = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(3, KernelSide.Player0, 3, 50),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        var swapPreview = nonAdjacentSwap.Match.PreviewPlan(Plan(new PlanStep(BaselineActions.PrepSwap, Id(3))));
        Assert.False(swapPreview.Accepted);
        Assert.Equal(ActionRejectCode.TargetNotAdjacent, swapPreview.Reject!.Code);
    }

    [Theory]
    [InlineData("Random")]
    [InlineData("Group")]
    public void Targetless_area_attack_is_rejected_when_no_enemy_is_in_range(string areaMode)
    {
        var mode = areaMode == "Random" ? TargetMode.Random : TargetMode.Group;
        var weapon = new WeaponProfile("short-area", "short-area", 0, mode, 2, 1, 1);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, currentWeapon: weapon),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        var plan = Plan(new PlanStep(BaselineActions.CombatAttack));

        var preview = match.PreviewPlan(plan);
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.NoLegalTarget, preview.Reject!.Code);

        var submission = match.SubmitPlan(plan);
        Assert.False(submission.Accepted);
        Assert.Equal(ActionRejectCode.NoLegalTarget, submission.Reject!.Code);
    }

    [Fact]
    public void Barehand_attack_uses_the_fixed_fallback_profile_when_no_current_weapon_exists()
    {
        var (match, actor) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 10),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 10),
        ]);
        Assert.NotNull(match.DeriveActionSources(actor).Single(source => source.ActionId == BaselineActions.CombatAttack));

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, Id(2)));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.Equal(PreviewEffectKind.Damage, Assert.Single(preview.Steps[0].Effects).Kind);
        Assert.Equal(1, Assert.Single(preview.Steps[0].Effects).Value);

        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(9, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Null(match.State.Battle.Find(actor)!.Current);
    }

    [Fact]
    public void Custom_registered_action_extends_pipeline_without_core_changes()
    {
        var registry = ActionRegistry.Default.With(new FocusAction());
        Assert.False(ActionRegistry.Default.TryGet("test.focus", out _));
        Assert.True(registry.TryGet("test.focus", out _));

        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 10, hp: 5),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ],
            actions: registry);
        var plan = Plan(new PlanStep("test.focus"));
        var before = DumpState(match);

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted);
        Assert.Equal(before, DumpState(match));
        var heal = Assert.Single(preview.Steps[0].Effects);
        Assert.Equal(PreviewEffectKind.Heal, heal.Kind);
        Assert.Equal(5, heal.Value);
        Assert.Equal(Id(1), heal.Unit);

        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(10, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Contains(match.Events, e => e.Event is ActionStepExecuted { ActionId: "test.focus", LockSlot: ActionLockSlot.Prep });
        Assert.Contains(match.Events, e => e.Event is Healed { Amount: 5, BeforeHp: 5, AfterHp: 10 });
    }
}

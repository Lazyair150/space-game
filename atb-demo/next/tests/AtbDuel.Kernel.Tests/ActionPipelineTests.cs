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
        sb.Append($"rev={match.Revision};phase={b.PhaseId};round={b.Round};tick={b.WorldTick};stop={b.StopTick};pending={b.PendingUnitId};outcome={b.Outcome};events={match.Events.Count}");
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
        private readonly int _amount;

        public FocusAction(int amount = 5) => _amount = amount;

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
            => ctx.ApplyHeal(actor, actor, _amount);
    }

    private sealed class MixedSettlementAction(int damage, int healing, bool healSource = false) : IActionDefinition
    {
        public string ActionId => "test.mixed-settlement";
        public ActionLockSlot LockSlot => ActionLockSlot.Prep;

        public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
        {
            if (step.TargetUnitId is not UnitId targetId)
            {
                return ActionRejectCode.TargetRequired;
            }

            return ctx.Find(targetId) is null ? ActionRejectCode.TargetNotFound : null;
        }

        public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
        {
            var target = ctx.Find(step.TargetUnitId!.Value)!;
            var packet = DamagePacketComposer.ComposeEffects(
            [
                new SkillEffectSpec(CombatChannel.Strike, damage),
                new SkillEffectSpec(null, -healing),
            ]);
            ctx.ApplyDamagePacket(actor, target, packet, healSource ? actor : null);
        }
    }
    
    private sealed class RepeatedPacketAction(DamagePacket packet) : IActionDefinition
    {
        public string ActionId => "test.repeated-packet";
        public ActionLockSlot LockSlot => ActionLockSlot.Prep;

        public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
        {
            if (step.TargetUnitId is not UnitId targetId)
                return ActionRejectCode.TargetRequired;
            var target = ctx.Find(targetId);
            if (target is null)
                return ActionRejectCode.TargetNotFound;
            return ctx.IsDead(targetId) ? ActionRejectCode.TargetDead : null;
        }

        public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
        {
            var target = ctx.Find(step.TargetUnitId!.Value)!;
            ctx.ApplyDamagePacket(actor, target, packet);
            ctx.ApplyDamagePacket(actor, target, packet);
        }
    }

    private sealed class PacketSettlementAction(DamagePacket packet) : IActionDefinition
    {
        public string ActionId => "test.packet-settlement";
        public ActionLockSlot LockSlot => ActionLockSlot.Prep;

        public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
        {
            if (step.TargetUnitId is not UnitId targetId)
            {
                return ActionRejectCode.TargetRequired;
            }

            return ctx.Find(targetId) is null ? ActionRejectCode.TargetNotFound : null;
        }

        public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
            => ctx.ApplyDamagePacket(actor, ctx.Find(step.TargetUnitId!.Value)!, packet);
    }

    [Fact]
    public void Default_registry_lists_baseline_actions_and_unknown_actions_are_rejected()
    {
        Assert.Equal(
            ["prep.swap", "prep.switch", "combat.attack", "combat.use_skill"],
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
    public void Prep_switch_first_changes_combat_view_and_attacks_with_new_weapon()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, currentWeapon: Blade, reserveWeapon: Ranged),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);

        var meleeAlone = Plan(new PlanStep(BaselineActions.CombatAttack, Id(2)));
        var before = DumpState(match);
        var meleePreview = match.PreviewPlan(meleeAlone);
        Assert.False(meleePreview.Accepted);
        Assert.Equal(ActionRejectCode.TargetOutOfRange, meleePreview.Reject!.Code);
        Assert.False(match.SubmitPlan(meleeAlone).Accepted);
        Assert.Equal(before, DumpState(match));

        var combo = Plan(
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.CombatAttack));
        var preview = match.PreviewPlan(combo);
        Assert.True(preview.Accepted);
        Assert.Equal(PreviewEffectKind.SwitchWeapon, preview.Steps[0].Effects[0].Kind);
        Assert.Contains(preview.Steps[1].Effects, e => e.Kind == PreviewEffectKind.RandomChoice);
        Assert.Equal(before, DumpState(match));

        Assert.True(match.SubmitPlan(combo).Accepted);
        var events = match.Events.Select(e => e.Event).ToList();
        Assert.IsType<ActionStepExecuted>(events.First(e => e is ActionStepExecuted));
        Assert.Contains(events, e => e is WeaponSwitched);
        Assert.Contains(events, e => e is DamageDealt);
        Assert.DoesNotContain(events, e => e is WeaponConsumed);
        var actor = match.State.Battle.Find(Id(1))!;
        Assert.Equal("ranged", actor.Current!.Profile.Id);
        Assert.Equal("blade", actor.Reserve!.Profile.Id);
        Assert.True(actor.Current.Revealed);
        Assert.True(match.State.Battle.Find(Id(2))!.Hp < 10);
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
        Assert.Equal("P0-3", match.State.Battle.Find(Id(1))!.PositionId);
        Assert.Equal("P0-2", match.State.Battle.Find(Id(3))!.PositionId);
        Assert.Equal(Id(3), match.State.Battle.FindPosition("P0-2")!.OccupantUnitId);
        Assert.Equal(Id(1), match.State.Battle.FindPosition("P0-3")!.OccupantUnitId);
        Assert.Equal(6, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Contains(match.Events, e => e.Event is UnitsSwapped { Actor.Value: 1, Target.Value: 3, ActorCell: 2, TargetCell: 3 });
        Assert.Equal(2, match.Events.Count(e => e.Event is DamageDealt));
        Assert.True(match.State.Battle.Find(Id(3))!.Acted == false);
        Assert.Null(match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Prep_swap_moves_actor_into_adjacent_empty_position_and_updates_position_occupancy()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);

        var actor = match.State.Battle.Find(Id(1))!;
        Assert.Equal("P0-1", actor.PositionId);
        Assert.Equal(Id(1), match.State.Battle.FindPosition("P0-1")!.OccupantUnitId);
        Assert.Null(match.State.Battle.FindPosition("P0-2")!.OccupantUnitId);

        var plan = Plan(new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "P0-2"));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.Equal(PreviewEffectKind.Move, Assert.Single(preview.Steps[0].Effects).Kind);
        Assert.Equal("P0-1", actor.PositionId);
        Assert.Null(match.State.Battle.FindPosition("P0-2")!.OccupantUnitId);

        Assert.True(match.SubmitPlan(plan).Accepted);
        actor = match.State.Battle.Find(Id(1))!;
        Assert.Equal(2, actor.Cell);
        Assert.Equal("P0-2", actor.PositionId);
        Assert.Null(match.State.Battle.FindPosition("P0-1")!.OccupantUnitId);
        Assert.Equal(Id(1), match.State.Battle.FindPosition("P0-2")!.OccupantUnitId);
        Assert.Contains(match.Events, entry => entry.Event is UnitMoved
        {
            Unit.Value: 1, FromCell: 1, ToCell: 2, PositionId: "P0-2"
        });
        Assert.DoesNotContain(match.Events, entry => entry.Event is UnitsSwapped);
    }

    [Fact]
    public void Position_exchange_uses_explicit_adjacency_and_rejects_other_areas()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ]);
        var before = DumpState(match);
        var revision = match.Revision;
        var eventCount = match.Events.Count;

        var nonAdjacent = Plan(new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "P0-3"));
        Assert.Equal(ActionRejectCode.TargetNotAdjacent, match.PreviewPlan(nonAdjacent).Reject!.Code);
        Assert.False(match.SubmitPlan(nonAdjacent).Accepted);

        var otherSide = Plan(new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "P1-1"));
        Assert.Equal(ActionRejectCode.TargetMustBeAlly, match.PreviewPlan(otherSide).Reject!.Code);
        Assert.False(match.SubmitPlan(otherSide).Accepted);

        Assert.Equal(before, DumpState(match));
        Assert.Equal(revision, match.Revision);
        Assert.Equal(eventCount, match.Events.Count);
        Assert.Equal(Id(1), match.State.Battle.FindPosition("P0-1")!.OccupantUnitId);
        Assert.Equal(Id(2), match.State.Battle.FindPosition("P1-1")!.OccupantUnitId);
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

    [Fact]
    public void Healing_at_int_max_value_caps_hp_without_integer_wraparound()
    {
        var registry = ActionRegistry.Default.With(new FocusAction(int.MaxValue));
        var (match, actor) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: int.MaxValue, hp: int.MaxValue - 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50),
        ],
            actions: registry);

        var plan = Plan(new PlanStep("test.focus"));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.Equal(1, Assert.Single(preview.Steps[0].Effects).Value);

        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(int.MaxValue, match.State.Battle.Find(actor)!.Hp);
        Assert.Contains(match.Events, e => e.Event is Healed
        {
            Amount: 1,
            BeforeHp: int.MaxValue - 1,
            AfterHp: int.MaxValue,
        });
    }

    [Fact]
    public void Reapplying_damage_after_target_death_does_not_duplicate_damage_or_death_events()
    {
        var packet = new DamagePacket(
            [new DamagePacketComponent(CombatChannel.Strike, 10L * CombatChannelRules.Scale)],
            healing: 0);
        var registry = ActionRegistry.Default.With(new RepeatedPacketAction(packet));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 5, hp: 5, physicalArmor: 2),
        ],
            actions: registry);

        var plan = Plan(new PlanStep("test.repeated-packet", Id(2)));
        Assert.True(match.SubmitPlan(plan).Accepted);

        var damage = Assert.Single(match.Events.Select(entry => entry.Event).OfType<DamageDealt>());
        Assert.Equal(5, damage.Amount);
        Assert.Equal(5, damage.BeforeHp);
        Assert.Equal(0, damage.AfterHp);
        Assert.Equal(2L * CombatChannelRules.Scale, Assert.Single(damage.Outcomes!).ArmorSpentFixed);
        Assert.Single(match.Events.Select(entry => entry.Event).OfType<UnitDied>());
        Assert.DoesNotContain(match.State.Battle.Units, unit => unit.Id == Id(2));
    }

    [Fact]
    public void Mixed_damage_and_healing_commits_damage_first_then_heals_surviving_target()
    {
        var registry = ActionRegistry.Default.With(new MixedSettlementAction(damage: 4, healing: 5));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20, hp: 10, physicalArmor: 2),
        ],
            actions: registry);
        var plan = Plan(new PlanStep("test.mixed-settlement", Id(2)));

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.Equal(
            [(PreviewEffectKind.Damage, 2), (PreviewEffectKind.Heal, 5)],
            preview.Steps[0].Effects.Select(effect => (effect.Kind, effect.Value!.Value)).ToArray());

        Assert.True(match.SubmitPlan(plan).Accepted);
        var target = match.State.Battle.Find(Id(2))!;
        Assert.Equal(0, target.PhysicalArmor);
        Assert.Equal(13, target.Hp);
        Assert.False(target.Dead);

        var effects = match.Events.Select(entry => entry.Event)
            .Where(kernelEvent => kernelEvent is DamageDealt or Healed or UnitDied)
            .ToArray();
        Assert.Collection(
            effects,
            damage =>
            {
                var item = Assert.IsType<DamageDealt>(damage);
                Assert.Equal(2, item.Amount);
                Assert.Equal(10, item.BeforeHp);
                Assert.Equal(8, item.AfterHp);
            },
            heal =>
            {
                var item = Assert.IsType<Healed>(heal);
                Assert.Equal(5, item.Amount);
                Assert.Equal(8, item.BeforeHp);
                Assert.Equal(13, item.AfterHp);
            });
    }

    [Fact]
    public void Mixed_packet_can_explicitly_heal_a_distinct_source_like_lifesteal()
    {
        var registry = ActionRegistry.Default.With(
            new MixedSettlementAction(damage: 4, healing: 3, healSource: true));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 20, hp: 10),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20, hp: 15),
        ],
            actions: registry);
        var plan = Plan(new PlanStep("test.mixed-settlement", Id(2)));

        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(11, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(13, match.State.Battle.Find(Id(1))!.Hp);

        var effects = match.Events.Select(entry => entry.Event)
            .Where(kernelEvent => kernelEvent is DamageDealt or Healed)
            .ToArray();
        Assert.Collection(
            effects,
            damage => Assert.Equal(Id(2), Assert.IsType<DamageDealt>(damage).Target),
            heal => Assert.Equal(Id(1), Assert.IsType<Healed>(heal).Target));
    }

    [Fact]
    public void Lethal_damage_in_mixed_packet_prevents_following_healing_and_emits_death_after_damage()
    {
        var registry = ActionRegistry.Default.With(new MixedSettlementAction(damage: 10, healing: 5));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 5, hp: 5),
        ],
            actions: registry);
        var plan = Plan(new PlanStep("test.mixed-settlement", Id(2)));

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        var predicted = Assert.Single(preview.Steps[0].Effects);
        Assert.Equal(PreviewEffectKind.Damage, predicted.Kind);
        Assert.Equal(5, predicted.Value);

        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.DoesNotContain(match.State.Battle.Units, unit => unit.Id == Id(2));

        var effects = match.Events.Select(entry => entry.Event)
            .Where(kernelEvent => kernelEvent is DamageDealt or Healed or UnitDied)
            .ToArray();
        Assert.Collection(
            effects,
            damage =>
            {
                var item = Assert.IsType<DamageDealt>(damage);
                Assert.Equal(5, item.Amount);
                Assert.Equal(5, item.BeforeHp);
                Assert.Equal(0, item.AfterHp);
            },
            death => Assert.Equal(Id(2), Assert.IsType<UnitDied>(death).Unit));
        Assert.DoesNotContain(effects, kernelEvent => kernelEvent is Healed);
    }

    [Fact]
    public void Fractional_damage_rounded_to_zero_remains_visible_in_preview_and_resolution()
    {
        var packet = new DamagePacket(
            [new DamagePacketComponent(CombatChannel.Strike, CombatChannelRules.Scale * 49 / 100)],
            healing: 0);
        var registry = ActionRegistry.Default.With(new PacketSettlementAction(packet));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 5, hp: 5),
        ],
            actions: registry);

        var plan = Plan(new PlanStep("test.packet-settlement", Id(2)));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        var predicted = Assert.Single(
            preview.Steps[0].Effects,
            effect => effect.Kind == PreviewEffectKind.Damage);
        Assert.Equal(0, predicted.Value);

        Assert.True(match.SubmitPlan(plan).Accepted);
        var target = match.State.Battle.Find(Id(2))!;
        Assert.Equal(5, target.Hp);
        Assert.False(target.Dead);

        var damage = Assert.Single(match.Events.Select(entry => entry.Event).OfType<DamageDealt>());
        Assert.Equal(0, damage.Amount);
        Assert.Equal(5, damage.BeforeHp);
        Assert.Equal(5, damage.AfterHp);
        var outcome = Assert.Single(damage.Outcomes!);
        Assert.Equal(CombatChannel.Strike, outcome.Channel);
        Assert.Equal(CombatChannelRules.Scale * 49 / 100, outcome.OverflowFixed);
        Assert.Equal(0, outcome.ArmorSpentFixed);
        Assert.True(outcome.BrokeArmor);
        Assert.DoesNotContain(match.Events, entry => entry.Event is UnitDied);
    }

    [Fact]
    public void Multi_channel_fractional_overflow_is_rounded_once_after_aggregation()
    {
        var packet = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, CombatChannelRules.Scale / 2),
            new DamagePacketComponent(CombatChannel.Fire, CombatChannelRules.Scale / 2),
        ],
        healing: 0);
        var registry = ActionRegistry.Default.With(new PacketSettlementAction(packet));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 5, hp: 5),
        ],
            actions: registry);

        var plan = Plan(new PlanStep("test.packet-settlement", Id(2)));
        Assert.True(match.SubmitPlan(plan).Accepted);

        var target = match.State.Battle.Find(Id(2))!;
        Assert.Equal(4, target.Hp);
        var damage = Assert.Single(match.Events.Select(entry => entry.Event).OfType<DamageDealt>());
        Assert.Equal(1, damage.Amount);
        Assert.Equal(5, damage.BeforeHp);
        Assert.Equal(4, damage.AfterHp);
        Assert.Equal(
            CombatChannelRules.Scale,
            damage.Outcomes!.Sum(outcome => outcome.OverflowFixed));
        Assert.Equal(
            [CombatChannel.Strike, CombatChannel.Fire],
            damage.Outcomes!.Select(outcome => outcome.Channel!.Value).ToArray());
        Assert.All(damage.Outcomes!, outcome => Assert.Equal(CombatChannelRules.Scale / 2, outcome.OverflowFixed));
    }

    [Fact]
    public void Multi_channel_overflow_reports_pre_hp_cap_damage_while_event_amount_reports_actual_hp_loss()
    {
        var packet = new DamagePacket(
        [
            new DamagePacketComponent(CombatChannel.Strike, 4L * CombatChannelRules.Scale),
            new DamagePacketComponent(CombatChannel.Fire, 4L * CombatChannelRules.Scale),
        ],
        healing: 0);
        var registry = ActionRegistry.Default.With(new PacketSettlementAction(packet));
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 10, hp: 3, physicalArmor: 1, magicArmor: 1),
        ],
            actions: registry);

        var plan = Plan(new PlanStep("test.packet-settlement", Id(2)));
        Assert.True(match.SubmitPlan(plan).Accepted);

        Assert.DoesNotContain(match.State.Battle.Units, unit => unit.Id == Id(2));

        var effects = match.Events.Select(entry => entry.Event)
            .Where(kernelEvent => kernelEvent is DamageDealt or UnitDied)
            .ToArray();
        Assert.Collection(
            effects,
            damage =>
            {
                var item = Assert.IsType<DamageDealt>(damage);
                Assert.Equal(3, item.Amount);
                Assert.Equal(3, item.BeforeHp);
                Assert.Equal(0, item.AfterHp);
                Assert.Equal(2L * CombatChannelRules.Scale,
                    item.Outcomes!.Sum(outcome => outcome.ArmorSpentFixed));
                Assert.Equal(6L * CombatChannelRules.Scale,
                    item.Outcomes!.Sum(outcome => outcome.OverflowFixed));
            },
            death => Assert.Equal(Id(2), Assert.IsType<UnitDied>(death).Unit));
    }

    [Fact]
    public void Multi_hit_weapon_captures_fresh_defense_after_each_segment_submission()
    {
        var twoHit = new WeaponProfile("two-hit", "blade", 0, TargetMode.Single, 2, 5, 1);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: twoHit),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20, physicalArmor: 7),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, Id(2)));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.Equal(2, Assert.Single(preview.Steps).Effects.Count);

        Assert.True(match.SubmitPlan(plan).Accepted);
        var target = match.State.Battle.Find(Id(2))!;
        Assert.Equal(0, target.PhysicalArmor);
        Assert.Equal(17, target.Hp);

        var damages = match.Events.Select(entry => entry.Event).OfType<DamageDealt>().ToArray();
        Assert.Equal(2, damages.Length);
        Assert.Equal([0, 3], damages.Select(damage => damage.Amount).ToArray());
        Assert.Equal([20, 20], damages.Select(damage => damage.BeforeHp).ToArray());
        Assert.Equal([20, 17], damages.Select(damage => damage.AfterHp).ToArray());
    }

    [Fact]
    public void Multi_hit_random_attack_repeats_living_target_then_reassigns_after_death()
    {
        var randomMulti = new WeaponProfile(
            "fan-knife", "dagger", 0, TargetMode.Random, 3, 1, 3);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, currentWeapon: randomMulti),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 2),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, hp: 2),
        ], seed: 1);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack));
        Assert.True(match.PreviewPlan(plan).Accepted);
        Assert.True(match.SubmitPlan(plan).Accepted);

        var picks = match.Events.Select(entry => entry.Event)
            .OfType<RandomResolved>()
            .Where(entry => entry.Purpose == "AttackTarget")
            .ToArray();
        Assert.Equal([2, 2, 1], picks.Select(entry => entry.CandidateCount).ToArray());
        Assert.Equal(Id(3), picks[0].Picked);
        Assert.Equal(picks[0].Picked, picks[1].Picked);
        Assert.Equal(Id(2), picks[2].Picked);

        var damages = match.Events.Select(entry => entry.Event).OfType<DamageDealt>().ToArray();
        Assert.Equal([Id(3), Id(3), Id(2)], damages.Select(entry => entry.Target).ToArray());
        Assert.True(match.State.Battle.Find(Id(3))!.Dead);
        Assert.Equal(1, match.State.Battle.Find(Id(2))!.Hp);
    }


    [Fact]
    public void Weapon_cannot_select_enemy_behind_first_eligible_enemy_when_occlusion_is_disabled()
    {
        var frontLineWeapon = new WeaponProfile(
            "frontline", "spear", 0, TargetMode.Single, 1, 5, 3,
            CanSelectTargetsBehindUnits: false);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, currentWeapon: frontLineWeapon),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var blocked = Plan(new PlanStep(BaselineActions.CombatAttack, Id(3)));
        var rejected = match.PreviewPlan(blocked);
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.TargetNotAllowed, rejected.Reject!.Code);
        Assert.False(match.SubmitPlan(blocked).Accepted);

        var front = Plan(new PlanStep(BaselineActions.CombatAttack, Id(2)));
        Assert.True(match.PreviewPlan(front).Accepted);
        Assert.True(match.SubmitPlan(front).Accepted);
        Assert.Equal(15, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Weapon_can_select_enemy_behind_front_line_when_occlusion_is_enabled()
    {
        var rangedWeapon = new WeaponProfile("ranged-open", "bow", 0, TargetMode.Single, 1, 5, 3);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, currentWeapon: rangedWeapon),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, Id(3)));
        Assert.True(match.PreviewPlan(plan).Accepted);
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(20, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(15, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Group_attack_with_occlusion_disabled_only_hits_frontmost_eligible_enemy()
    {
        var group = new WeaponProfile(
            "line-group", "bow", 0, TargetMode.Group, 1, 5, 3,
            CanSelectTargetsBehindUnits: false);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, currentWeapon: group),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack));
        Assert.True(match.PreviewPlan(plan).Accepted);
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(15, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Multi_hit_random_attack_reopens_rear_target_after_front_target_dies()
    {
        var lineRandom = new WeaponProfile(
            "line-random", "hidden_weapon", 0, TargetMode.Random, 2, 5, 3,
            CanSelectTargetsBehindUnits: false);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, currentWeapon: lineRandom),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 5),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ], seed: 7);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack));
        Assert.True(match.PreviewPlan(plan).Accepted);
        Assert.True(match.SubmitPlan(plan).Accepted);

        var picks = match.Events.Select(entry => entry.Event)
            .OfType<RandomResolved>()
            .Where(entry => entry.Purpose == "AttackTarget")
            .ToArray();
        Assert.Equal([Id(2), Id(3)], picks.Select(pick => pick.Picked).ToArray());
        Assert.True(match.State.Battle.Find(Id(2))!.Dead);
        Assert.Equal(15, match.State.Battle.Find(Id(3))!.Hp);
    }

}

using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class OrderSkillKernelTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);

    private static readonly OrderSkillSpec SingleDamage = new(
        "sk-test-damage", EffectKind.Damage, TargetSide.Enemy, TargetMode.Single, 3, 4, 1, false);

    private sealed class ScriptedOrderPort : IOrderActionPort
    {
        public OrderActionPreview Preview { get; set; } = new(OrderActionReadiness.Feasible, 2, 3) { Skill = SingleDamage };

        public OrderActionExecution Execution { get; set; } = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = SingleDamage };

        public int PreviewCalls { get; private set; }

        public int ExecuteCalls { get; private set; }

        public Action? BeforeExecute { get; set; }

        public OrderActionPreview PreviewOrder(OrderActionRequest request)
        {
            PreviewCalls++;
            return Preview;
        }

        public OrderActionExecution ExecuteOrder(OrderActionRequest request)
        {
            ExecuteCalls++;
            BeforeExecute?.Invoke();
            return Execution;
        }
    }

    private static PlanStep OrderStep(UnitId? target = null)
        => new(BaselineActions.CombatUseSkill, target, 1, "1.2.3", "skill-1", "order-1");

    private static KernelPlan Plan(params PlanStep[] steps) => new(steps);

    private static KernelMatch StartPending(
        ScriptedOrderPort? port = null,
        UnitSeed[]? units = null,
        CapabilityRegistry? capabilities = null)
    {
        port ??= new ScriptedOrderPort();
        var selectedUnits = (units ?? [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
        ]).Select(unit => unit with
        {
            CharacterSkillIds = (unit.CharacterSkillIds ?? []).Concat(["skill-1"]).Distinct(StringComparer.Ordinal).ToArray(),
        }).ToArray();
        var skillProfile = new SkillProfile(
            "test",
            TargetSide.Enemy,
            Range: 3,
            TargetMode.Single,
            EffectKind.Damage,
            Value: 4,
            MaxTargets: 1,
            AllowSelf: false,
            SourceSkillId: "sk-test-damage",
            DisplayName: "Test skill",
            SkillInstanceId: "skill-1");
        var match = KernelMatch.Create(
            7,
            selectedUnits,
            skills: new Dictionary<string, SkillProfile>(StringComparer.Ordinal) { ["skill-1"] = skillProfile },
            capabilities: capabilities,
            orderActions: port);
        Assert.True(match.RegisterOrderAbility(1, 1));
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 80 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return match;
    }

    private static string DescribeState(KernelMatch match)
    {
        var b = match.State.Battle;
        var units = string.Join("|", b.Units.OrderBy(u => u.Id).Select(u =>
            $"{u.Id}:{u.Cell}:{u.Hp}:{u.Dead}:{u.Acted}:{u.Progress}/{u.TickTarget}:{u.Current?.InstanceId.Ordinal}:{u.Reserve?.InstanceId.Ordinal}"));
        return $"rev={match.Revision};phase={b.PhaseId};round={b.Round};tick={b.WorldTick};pending={b.PendingUnitId};events={match.Events.Count};units={units}";
    }

    [Fact]
    public void Order_ability_registration_batch_rejects_atomically_when_any_unit_is_missing()
    {
        var match = KernelMatch.Create(
            17,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            ]);

        Assert.False(match.RegisterOrderAbilities([(Id(1), 1), (Id(99), 2)]));
        Assert.Empty(match.ExportReplay().Commands);

        // The valid first entry was not partially installed by the rejected batch.
        Assert.True(match.RegisterOrderAbility(Id(1), 1));
        Assert.True(match.RegisterOrderAbility(Id(2), 2));
        Assert.Equal(2, match.ExportReplay().Commands.Count(command =>
            command.CommandId == KernelCommandIds.RegisterOrderAbility));
    }

    [Fact]
    public void Delivered_single_order_damages_only_the_chosen_enemy_after_resolution_without_consuming_a_weapon()
    {
        var port = new ScriptedOrderPort();
        var match = StartPending(port);
        var actorBefore = match.State.Battle.Find(Id(1))!;
        var currentBefore = actorBefore.Current!.InstanceId;
        var reserveBefore = actorBefore.Reserve;

        var preview = match.PreviewPlan(Plan(OrderStep(Id(2))));
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        var effects = Assert.Single(preview.Steps).Effects;
        Assert.Collection(
            effects,
            e => Assert.Equal((PreviewEffectKind.OrderAction, Id(1), 2, 3), (e.Kind, e.Unit, e.Value, e.CandidateCount)),
            e => Assert.Equal((PreviewEffectKind.Damage, Id(2), Id(1), 4), (e.Kind, e.Unit, e.OtherUnit, e.Value)));
        Assert.Equal(0, port.ExecuteCalls);
        Assert.Equal(10, match.State.Battle.Find(Id(2))!.Hp);

        var submitted = match.SubmitPlan(Plan(OrderStep(Id(2))));
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        var actor = match.State.Battle.Find(Id(1))!;
        Assert.Equal(6, match.State.Battle.Find(Id(2))!.Hp);
        Assert.True(actor.Acted);
        Assert.Equal(currentBefore, actor.Current!.InstanceId);
        Assert.Same(reserveBefore, actor.Reserve);
        var events = match.Events.Select(e => e.Event).ToArray();
        Assert.True(
            Array.FindIndex(events, e => e is OrderActionResolved) < Array.FindIndex(events, e => e is DamageDealt),
            "The order terminal fact must precede its skill effect.");
        Assert.DoesNotContain(events, e => e is WeaponConsumed or WeaponSwitched);
    }

    [Fact]
    public void Non_delivered_terminal_outcomes_commit_without_any_skill_effect()
    {
        var outcomes = new[]
        {
            OrderActionOutcome.Failed,
            OrderActionOutcome.Aborted,
            OrderActionOutcome.Faulted,
            OrderActionOutcome.NotStarted,
            OrderActionOutcome.Blocked,
            OrderActionOutcome.LimitReached,
            OrderActionOutcome.Cancelled,
        };
        foreach (var outcome in outcomes)
        {
            var port = new ScriptedOrderPort
            {
                Execution = new OrderActionExecution(outcome, 0, 2, 1, 5)
                {
                    Skill = null,
                    FailureReason = outcome == OrderActionOutcome.NotStarted ? "NotFeasible" : null,
                },
            };
            var match = StartPending(port);
            Assert.True(match.PreviewPlan(Plan(OrderStep(Id(2)))).Accepted);
            var before = DescribeState(match);
            var submitted = match.SubmitPlan(Plan(OrderStep(Id(2))));
            Assert.True(submitted.Accepted, $"{outcome}: {submitted.Reject?.Code}");
            Assert.Equal(10, match.State.Battle.Find(Id(2))!.Hp);
            Assert.True(match.State.Battle.Find(Id(1))!.Acted);
            var events = match.Events.Select(e => e.Event).ToArray();
            var resolved = Assert.Single(events.OfType<OrderActionResolved>());
            Assert.Equal(outcome, resolved.Outcome);
            if (outcome == OrderActionOutcome.NotStarted)
            {
                Assert.Equal("NotFeasible", resolved.FailureReason);
                Assert.Equal("NotFeasible", resolved.Describe().OwnerExtra.Detail);
                Assert.Null(resolved.Describe().Public.Detail);
            }
            Assert.DoesNotContain(events, e => e is DamageDealt or Healed or RandomResolved);
            Assert.NotEqual(before, DescribeState(match));
        }
    }

    [Fact]
    public void Feasible_order_without_a_binding_is_unavailable_and_has_no_side_effects()
    {
        var port = new ScriptedOrderPort { Preview = new(OrderActionReadiness.Feasible, 2, 3) };
        var match = StartPending(port);
        var before = DescribeState(match);
        var preview = match.PreviewPlan(Plan(OrderStep(Id(2))));
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.OrderUnavailable, preview.Reject!.Code);
        var submitted = match.SubmitPlan(Plan(OrderStep(Id(2))));
        Assert.False(submitted.Accepted);
        Assert.Equal(ActionRejectCode.OrderUnavailable, submitted.Reject!.Code);
        Assert.Equal(before, DescribeState(match));
        Assert.Equal(0, port.ExecuteCalls);
    }

    [Fact]
    public void Order_skill_target_rules_follow_the_bound_skill_and_reject_before_execution()
    {
        var port = new ScriptedOrderPort();
        var match = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 6, 3, maxHp: 10),
        ]);
        var before = DescribeState(match);
        Assert.Equal(ActionRejectCode.TargetRequired, match.PreviewPlan(Plan(OrderStep())).Reject!.Code);
        Assert.Equal(ActionRejectCode.TargetMustBeEnemy, match.PreviewPlan(Plan(OrderStep(Id(1)))).Reject!.Code);
        Assert.Equal(ActionRejectCode.TargetOutOfRange, match.PreviewPlan(Plan(OrderStep(Id(3)))).Reject!.Code);
        Assert.Equal(before, DescribeState(match));
        Assert.Equal(0, port.ExecuteCalls);

        var group = new OrderSkillSpec("sk-group", EffectKind.Damage, TargetSide.Enemy, TargetMode.Group, 5, 2, 1, false);
        var groupPort = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = group },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = group },
        };
        var groupMatch = StartPending(groupPort);
        var groupBefore = DescribeState(groupMatch);
        Assert.Equal(ActionRejectCode.TargetNotAllowed, groupMatch.PreviewPlan(Plan(OrderStep(Id(2)))).Reject!.Code);
        Assert.Equal(groupBefore, DescribeState(groupMatch));
    }

    [Fact]
    public void Heal_order_may_target_a_wounded_ally_or_self_and_reports_the_heal_preview_and_event()
    {
        var heal = new OrderSkillSpec("sk-heal", EffectKind.Heal, TargetSide.Ally, TargetMode.Single, 0, 5, 1, true);
        var port = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = heal },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = heal },
        };
        var match = StartPending(
            port,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, hp: 3, currentWeapon: Blade),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            ]);
        var preview = match.PreviewPlan(Plan(OrderStep(Id(1))));
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.Collection(
            Assert.Single(preview.Steps).Effects,
            e => Assert.Equal(PreviewEffectKind.OrderAction, e.Kind),
            e => Assert.Equal((PreviewEffectKind.Heal, Id(1), 5), (e.Kind, e.Unit, e.Value)));

        var submitted = match.SubmitPlan(Plan(OrderStep(Id(1))));
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        Assert.Equal(8, match.State.Battle.Find(Id(1))!.Hp);
        var healed = Assert.Single(match.Events.Select(e => e.Event).OfType<Healed>());
        Assert.Equal((Id(1), Id(1), 5), (healed.Source, healed.Target, healed.Amount));
        Assert.DoesNotContain(match.Events.Select(e => e.Event), e => e is DamageDealt or WeaponConsumed);

        var wrongSide = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, hp: 3, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
        ]);
        Assert.Equal(ActionRejectCode.TargetMustBeAlly, wrongSide.PreviewPlan(Plan(OrderStep(Id(2)))).Reject!.Code);
    }

    [Fact]
    public void Group_order_applies_the_same_effect_to_every_legal_target_and_never_uses_a_weapon()
    {
        var group = new OrderSkillSpec("sk-group", EffectKind.Damage, TargetSide.Enemy, TargetMode.Group, 5, 2, 1, false);
        var port = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = group },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = group },
        };
        var match = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 5, maxHp: 10),
        ]);
        var preview = match.PreviewPlan(Plan(OrderStep()));
        Assert.True(preview.Accepted);
        Assert.Equal(
            [PreviewEffectKind.OrderAction, PreviewEffectKind.Damage, PreviewEffectKind.Damage],
            Assert.Single(preview.Steps).Effects.Select(e => e.Kind).ToArray());
        var submitted = match.SubmitPlan(Plan(OrderStep()));
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        Assert.Equal(8, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(8, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(2, match.Events.Select(e => e.Event).OfType<DamageDealt>().Count());
        Assert.NotNull(match.State.Battle.Find(Id(1))!.Current);
        Assert.DoesNotContain(match.Events.Select(e => e.Event), e => e is WeaponConsumed or WeaponSwitched);
    }

    [Fact]
    public void Random_order_previews_only_uncertainty_then_uses_the_existing_rng_and_replays_identically()
    {
        var random = new OrderSkillSpec("sk-random", EffectKind.Damage, TargetSide.Enemy, TargetMode.Random, 5, 3, 2, false);
        OrderActionPreview Preview() => new(OrderActionReadiness.Feasible, 2, 3) { Skill = random };
        OrderActionExecution Execution() => new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = random };

        var match = StartPending(new ScriptedOrderPort { Preview = Preview(), Execution = Execution() }, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 5, maxHp: 10),
            UnitSeed.Battle(4, KernelSide.Player1, 6, 7, maxHp: 10),
        ]);
        var preview = match.PreviewPlan(Plan(OrderStep()));
        Assert.True(preview.Accepted);
        Assert.Collection(
            Assert.Single(preview.Steps).Effects,
            e => Assert.Equal(PreviewEffectKind.OrderAction, e.Kind),
            e => Assert.Equal((PreviewEffectKind.RandomChoice, 3, 3), (e.Kind, e.CandidateCount, e.Value)),
            e => Assert.Equal((PreviewEffectKind.RandomChoice, 3, 3), (e.Kind, e.CandidateCount, e.Value)));
        Assert.All(match.State.Battle.Units.Where(u => u.Side == KernelSide.Player1), u => Assert.Equal(10, u.Hp));

        var submitted = match.SubmitPlan(Plan(OrderStep()));
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        var events = match.Events.Select(e => e.Event).ToArray();
        var picks = events.OfType<RandomResolved>().ToArray();
        Assert.Equal(2, picks.Length);
        Assert.All(picks, p => Assert.Equal("SkillTarget", p.Purpose));
        // 随机抽取按段允许重复命中同一合法目标；这里只验证两次抽取都落在合法敌方集合内。
        Assert.All(picks, pick => Assert.InRange(pick.Picked.Value, 2, 4));
        Assert.Equal(2, events.OfType<DamageDealt>().Count());
        Assert.Equal(6, match.State.Battle.Units.Where(u => u.Side == KernelSide.Player1).Sum(u => 10 - u.Hp));
        Assert.NotNull(match.State.Battle.Find(Id(1))!.Current);

        var log = match.ExportReplay();
        var replayPort = new ScriptedOrderPort { Preview = Preview(), Execution = Execution() };
        var rebuilt = KernelMatch.Replay(log, KernelRuleset.Baseline with { OrderActions = replayPort });
        Assert.True(rebuilt.Ok, rebuilt.Failure?.Code.ToString());
        Assert.Equal(log.FinalDigest, rebuilt.Match!.ExportReplay().FinalDigest);
        Assert.Equal(picks, rebuilt.Match.Events.Select(e => e.Event).OfType<RandomResolved>().ToArray());
    }

    [Fact]
    public void Delivered_result_must_carry_the_same_non_null_binding_or_submission_rolls_back()
    {
        var different = new OrderSkillSpec("sk-other", EffectKind.Damage, TargetSide.Enemy, TargetMode.Single, 3, 9, 1, false);
        foreach (var skill in new OrderSkillSpec?[] { null, different })
        {
            var port = new ScriptedOrderPort
            {
                Execution = new OrderActionExecution(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = skill },
            };
            var match = StartPending(port);
            var before = DescribeState(match);
            Assert.True(match.PreviewPlan(Plan(OrderStep(Id(2)))).Accepted);
            Assert.Throws<InvalidOperationException>(() => match.SubmitPlan(Plan(OrderStep(Id(2)))));
            Assert.Equal(before, DescribeState(match));
            Assert.Equal(10, match.State.Battle.Find(Id(2))!.Hp);
        }
    }


    [Fact]
    public void Frozen_skill_instance_is_removed_from_candidates_and_rejected_before_order_preview()
    {
        const string skillInstanceId = "character:1/skill:sealed";
        const string planId = "sealed-plan";
        var skill = new SkillProfile(
            "test",
            TargetSide.Enemy,
            Range: 1,
            TargetMode.Single,
            EffectKind.Damage,
            Value: 4,
            MaxTargets: 1,
            AllowSelf: false,
            SourceSkillId: "sk-sealed",
            DisplayName: "Sealed skill",
            SkillInstanceId: skillInstanceId);
        var spec = new OrderSkillSpec(
            "sk-sealed",
            EffectKind.Damage,
            TargetSide.Enemy,
            TargetMode.Single,
            Range: 1,
            Value: 4,
            MaxTargets: 1,
            AllowSelf: false,
            SkillInstanceId: skillInstanceId,
            SkillOrderInstanceId: planId);
        var port = new ScriptedOrderPort
        {
            Preview = new OrderActionPreview(OrderActionReadiness.Feasible, 1, 1) { Skill = spec },
            Execution = new OrderActionExecution(OrderActionOutcome.Delivered, 1, 1, 1, 1) { Skill = spec },
        };
        var match = KernelMatch.Create(
            91,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 1, maxHp: 10, currentWeapon: Blade,
                    characterSkillIds: [skillInstanceId]),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 10),
            ],
            skills: new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
            {
                [skillInstanceId] = skill,
            },
            orderActions: port);
        Assert.True(match.RegisterOrderAbility(1, 1));
        Assert.True(match.BeginBattle());
        for (var tick = 0; tick < 20 && match.State.Battle.PendingUnitId is null; tick++)
            Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);

        var source = StateSubjects.CharacterSkillSource(Id(1), skillInstanceId);
        match.State.Facts.SetTruth(
            StateFactKind.Frozen,
            source,
            true,
            "test",
            "skill-disabled",
            match.State.Battle.WorldTick,
            StateFactVisibility.OwnerPrivate);

        var simulation = match.BeginSimulation();
        Assert.DoesNotContain(
            simulation!.Sources,
            candidate => candidate.ActionId == BaselineActions.CombatUseSkill
                && candidate.Skill?.SkillInstanceId == skillInstanceId);

        var step = new PlanStep(
            BaselineActions.CombatUseSkill,
            Id(2),
            1,
            "1.2.3",
            skillInstanceId,
            planId);
        var preview = match.PreviewPlan(Plan(step));
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.NoSkillAvailable, preview.Reject!.Code);
        Assert.Equal(0, port.PreviewCalls);
        Assert.Equal(0, port.ExecuteCalls);
    }
    [Fact]
    public void Skill_single_target_selection_obeys_its_own_front_line_occlusion_setting()
    {
        var skill = SingleDamage with { Range = 5, CanSelectTargetsBehindUnits = false };
        var port = new ScriptedOrderPort
        {
            Preview = new OrderActionPreview(OrderActionReadiness.Feasible, 2, 3) { Skill = skill },
            Execution = new OrderActionExecution(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = skill },
        };
        var match = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 3, maxHp: 10),
        ]);

        var blocked = match.PreviewPlan(Plan(OrderStep(Id(3))));
        Assert.False(blocked.Accepted);
        Assert.Equal(ActionRejectCode.TargetNotAllowed, blocked.Reject!.Code);
        Assert.Equal(0, port.ExecuteCalls);

        var front = Plan(OrderStep(Id(2)));
        Assert.True(match.PreviewPlan(front).Accepted);
        Assert.True(match.SubmitPlan(front).Accepted);
        Assert.Equal(6, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(10, match.State.Battle.Find(Id(3))!.Hp);
    }


    [Fact]
    public void Skill_group_and_random_modes_apply_front_line_occlusion_to_their_candidate_sets()
    {
        var units = new[]
        {
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 5, maxHp: 10),
        };

        var group = new OrderSkillSpec("sk-group-frontline", EffectKind.Damage, TargetSide.Enemy, TargetMode.Group, 5, 2, 1, false)
        {
            CanSelectTargetsBehindUnits = false,
        };
        var groupPort = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = group },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = group },
        };
        var groupMatch = StartPending(groupPort, units);
        var groupPreview = groupMatch.PreviewPlan(Plan(OrderStep()));
        Assert.True(groupPreview.Accepted);
        Assert.Equal(
            [PreviewEffectKind.OrderAction, PreviewEffectKind.Damage],
            Assert.Single(groupPreview.Steps).Effects.Select(effect => effect.Kind).ToArray());
        Assert.True(groupMatch.SubmitPlan(Plan(OrderStep())).Accepted);
        Assert.Equal(8, groupMatch.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(10, groupMatch.State.Battle.Find(Id(3))!.Hp);
        Assert.Single(groupMatch.Events.Select(entry => entry.Event).OfType<DamageDealt>());

        var random = new OrderSkillSpec("sk-random-frontline", EffectKind.Damage, TargetSide.Enemy, TargetMode.Random, 5, 2, 1, false)
        {
            CanSelectTargetsBehindUnits = false,
        };
        var randomPort = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = random },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = random },
        };
        var randomMatch = StartPending(randomPort, units);
        var randomPreview = randomMatch.PreviewPlan(Plan(OrderStep()));
        Assert.True(randomPreview.Accepted);
        Assert.Equal(1, Assert.Single(randomPreview.Steps).Effects.Single(effect => effect.Kind == PreviewEffectKind.RandomChoice).CandidateCount);
        Assert.True(randomMatch.SubmitPlan(Plan(OrderStep())).Accepted);
        var pick = Assert.Single(randomMatch.Events.Select(entry => entry.Event).OfType<RandomResolved>());
        Assert.Equal(1, pick.CandidateCount);
        Assert.Equal(Id(2), pick.Picked);
        Assert.Equal(8, randomMatch.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(10, randomMatch.State.Battle.Find(Id(3))!.Hp);
    }
    [Fact]
    public void Multi_hit_group_skill_rebuilds_front_line_candidates_between_segments()
    {
        var group = new OrderSkillSpec(
            "sk-group-multi-hit", EffectKind.Damage, TargetSide.Enemy, TargetMode.Group, 5, 2, 1, false)
        {
            HitCount = 2,
            SegmentMultipliersBasisPoints = [10000, 10000],
            CanSelectTargetsBehindUnits = false,
        };
        var port = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = group },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = group },
        };
        var match = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 1),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 3, maxHp: 10),
        ]);

        var plan = Plan(OrderStep());
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        var effects = Assert.Single(preview.Steps).Effects
            .Where(effect => effect.Kind == PreviewEffectKind.Damage)
            .ToArray();
        Assert.Collection(
            effects,
            effect =>
            {
                Assert.Equal(Id(2), effect.Unit);
                Assert.Equal(1, effect.Value);
            },
            effect =>
            {
                Assert.Equal(Id(3), effect.Unit);
                Assert.Equal(2, effect.Value);
            });
        Assert.Equal(1, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(10, match.State.Battle.Find(Id(3))!.Hp);

        var submitted = match.SubmitPlan(plan);
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        Assert.Equal(0, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(8, match.State.Battle.Find(Id(3))!.Hp);
        var damage = match.Events.Select(entry => entry.Event).OfType<DamageDealt>().ToArray();
        Assert.Equal(2, damage.Length);
        Assert.Equal([Id(2), Id(3)], damage.Select(item => item.Target).ToArray());
    }

    [Fact]
    public void Random_skill_rebuilds_candidates_between_target_slots_and_allows_repeated_draws()
    {
        var random = new OrderSkillSpec(
            "sk-random-multi-target", EffectKind.Damage, TargetSide.Enemy, TargetMode.Random, 5, 2, 2, false)
        {
            HitCount = 1,
            CanSelectTargetsBehindUnits = false,
        };
        var port = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = random },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = random },
        };
        var match = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 1),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 3, maxHp: 10),
        ]);
        var plan = Plan(OrderStep());

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        var choices = Assert.Single(preview.Steps).Effects
            .Where(effect => effect.Kind == PreviewEffectKind.RandomChoice)
            .ToArray();
        Assert.Equal(2, choices.Length);
        Assert.All(choices, choice => Assert.Equal(1, choice.CandidateCount));
        Assert.Equal(1, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(10, match.State.Battle.Find(Id(3))!.Hp);

        var submitted = match.SubmitPlan(plan);
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        var draws = match.Events.Select(entry => entry.Event).OfType<RandomResolved>().ToArray();
        Assert.Equal(2, draws.Length);
        Assert.Equal([Id(2), Id(3)], draws.Select(draw => draw.Picked).ToArray());
        Assert.Equal(0, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(8, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Random_skill_reselects_a_target_for_each_hit_segment_and_exposes_rear_line()
    {
        var random = new OrderSkillSpec(
            "sk-random-segment-refresh", EffectKind.Damage, TargetSide.Enemy, TargetMode.Random, 5, 5, 1, false)
        {
            HitCount = 2,
            CanSelectTargetsBehindUnits = false,
        };
        var port = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = random },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = random },
        };
        var match = StartPending(port, [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 1),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 3, maxHp: 10),
        ]);
        var plan = Plan(OrderStep());

        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        var previewChoices = Assert.Single(preview.Steps).Effects
            .Where(effect => effect.Kind == PreviewEffectKind.RandomChoice)
            .ToArray();
        Assert.Equal(2, previewChoices.Length);
        Assert.All(previewChoices, choice => Assert.Equal(1, choice.CandidateCount));

        var submitted = match.SubmitPlan(plan);
        Assert.True(submitted.Accepted, submitted.Reject?.Code.ToString());
        var draws = match.Events.Select(entry => entry.Event).OfType<RandomResolved>().ToArray();
        Assert.Equal([Id(2), Id(3)], draws.Select(draw => draw.Picked).ToArray());
        Assert.Equal(0, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(5, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Kernel_freezes_weapon_and_registered_skill_profile_collections_at_creation()
    {
        var skillEffects = new[] { new SkillEffectSpec(CombatChannel.Fire, 7) };
        var skillMultipliers = new[] { 10000, 5000 };
        var skill = new SkillProfile(
            "test", TargetSide.Enemy, 3, TargetMode.Single, EffectKind.Damage, 7, 1, false)
        {
            Effects = skillEffects,
            SegmentMultipliersBasisPoints = skillMultipliers,
        };
        var weaponSkills = new[] { "skill-1" };
        var weaponPanel = new[] { new WeaponPanelComponent(CombatChannel.Water, 9) };
        var weaponMultipliers = new[] { 10000, 7500 };
        var resistances = Enumerable.Repeat(10000, CombatChannelRules.ChannelCount).ToArray();
        var weapon = new WeaponProfile(
            "mutable-weapon", "test", 0, TargetMode.Single, 2, 9, 3,
            SkillIds: weaponSkills,
            DamagePanel: weaponPanel,
            SegmentMultipliersBasisPoints: weaponMultipliers);
        var match = KernelMatch.Create(
            11,
            [UnitSeed.Battle(
                1, KernelSide.Player0, 1, 2,
                currentWeapon: weapon,
                characterSkillIds: ["skill-1"],
                channelResistanceBasisPoints: resistances)],
            skills: new Dictionary<string, SkillProfile>(StringComparer.Ordinal) { ["skill-1"] = skill });

        skillEffects[0] = new SkillEffectSpec(CombatChannel.Fire, 99);
        skillMultipliers[0] = 20000;
        weaponSkills[0] = "mutated-skill";
        weaponPanel[0] = new WeaponPanelComponent(CombatChannel.Strike, 99);
        weaponMultipliers[0] = 30000;
        resistances[0] = 25000;

        var frozenUnit = match.State.Battle.Find(Id(1))!;
        Assert.Equal(10000, frozenUnit.ChannelResistanceBasisPoints[0]);
        var replay = match.ExportReplay();
        Assert.Equal(10000, replay.Units.Single().ChannelResistanceBasisPoints![0]);
        Assert.Equal(replay.ConfigurationDigest, match.ExportReplay().ConfigurationDigest);

        var frozenWeapon = frozenUnit.Current!.Profile;
        Assert.Equal("skill-1", Assert.Single(frozenWeapon.SkillIds!));
        Assert.Equal(new WeaponPanelComponent(CombatChannel.Water, 9), Assert.Single(frozenWeapon.DamagePanel!));
        Assert.Equal(10000, frozenWeapon.SegmentMultipliersBasisPoints![0]);

        var frozenSkill = match.ExportReplay().Skills["skill-1"];
        Assert.Equal(new SkillEffectSpec(CombatChannel.Fire, 7), Assert.Single(frozenSkill.Effects!));
        Assert.Equal(10000, frozenSkill.SegmentMultipliersBasisPoints![0]);
    }

    [Fact]
    public void Verified_skill_binding_is_frozen_before_order_execution_can_mutate_source_arrays()
    {
        var effects = new[] { new SkillEffectSpec(null, 4) };
        var multipliers = new[] { 10000 };
        var mutable = new OrderSkillSpec(
            "sk-mutable-binding", EffectKind.Damage, TargetSide.Enemy, TargetMode.Single, 3, 4, 1, false)
        {
            Effects = effects,
            SegmentMultipliersBasisPoints = multipliers,
        };
        var port = new ScriptedOrderPort
        {
            Preview = new(OrderActionReadiness.Feasible, 2, 3) { Skill = mutable },
            Execution = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = mutable },
            BeforeExecute = () =>
            {
                effects[0] = new SkillEffectSpec(null, 99);
                multipliers[0] = 20000;
            },
        };
        var match = StartPending(port);
        var plan = Plan(OrderStep(Id(2)));
        Assert.True(match.PreviewPlan(plan).Accepted);
        var hpBefore = match.State.Battle.Find(Id(2))!.Hp;

        Assert.Throws<InvalidOperationException>(() => match.SubmitPlan(plan));
        Assert.Equal(hpBefore, match.State.Battle.Find(Id(2))!.Hp);
        Assert.DoesNotContain(match.Events.Select(entry => entry.Event), item => item is DamageDealt);
    }

}

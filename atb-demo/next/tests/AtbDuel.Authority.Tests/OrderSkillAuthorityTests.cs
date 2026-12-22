using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Authority-level contract of ADR-0023: a readout describes the skill bound to the acting
/// unit's own installed order, only the owner sees that readout, and the resolved description
/// reaches the kernel action pipeline through the real CharacterDomain order bridge.
/// </summary>
public sealed class OrderSkillAuthorityTests
{
    private static AuthoritySession CreateOrderSession(ulong seed = 71, bool withBinding = true, bool withInstancePlan = false)
    {
        var firstUnit = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6);
        if (withInstancePlan)
        {
            firstUnit = firstUnit with
            {
                CharacterSkills =
                [
                    new SkillInstance(
                        new SkillInstanceId("character-1-test-skill"),
                        AuthorityFixtures.CharacterTestSkillId,
                        SkillOwnerRef.Character("1"),
                        [new SkillOrderPlanDefinition("plan-skill-order", "skill-order", 0)]),
                ],
            };
        }
        var session = AuthorityFixtures.NewSession(
            seed,
            firstUnit,
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        AuthorityFixtures.InstallProducer(session, 1, "skill-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "skill-workbench");
        var definition = AuthorityFixtures.OrderDef("skill-order") with
        {
            SkillId = withInstancePlan
                ? AuthorityFixtures.CharacterTestSkillId
                : AuthorityFixtures.TestSkillId,
        };
        if (!withBinding)
        {
            definition = definition with { SkillId = null };
        }

        var order = session.CreateOrder(1, definition);
        Assert.True(session.InstallModule(1, order.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    private static ReadoutProjection ReachFeasibleOrder(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "skill-drive-start");
        for (var step = 0; step < 80; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
                var readout = own.Domain.Readouts.FirstOrDefault(r => r.Feasible);
                if (readout is not null)
                {
                    return readout;
                }
            }

            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                var pass = session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, [], id: $"skill-pass-{step}"));
                Assert.True(pass.Accepted, $"{seat} pass: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                var advance = session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: $"skill-tick-{step}"));
                Assert.True(advance.Accepted, $"advance: {advance.Reject}");
            }
        }

        Assert.Fail("Player0 never reached a feasible order readout.");
        return null!;
    }

    private static ActionPlanStep OrderStep(ReadoutProjection readout, int? target = 2)
        => new()
        {
            ActionId = "combat.order",
            TargetUnitId = target,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };

    [Fact]
    public void Owner_readout_describes_the_bound_skill_and_delivery_resolves_that_skill_without_consuming_a_weapon()
    {
        using var session = CreateOrderSession();
        var readout = ReachFeasibleOrder(session);
        var skill = Assert.IsType<ProjectedOrderSkill>(readout.Skill);
        Assert.Equal(AuthorityFixtures.TestSkillId, skill.SkillId);
        Assert.Equal(AuthorityFixtures.TestSkill.Name, skill.Name);
        Assert.Equal(ProjectedSkillEffect.Damage, skill.Effect);
        Assert.Equal(ProjectedSkillTargetSide.Enemy, skill.TargetSide);
        Assert.Equal(ProjectedSkillTargetMode.Single, skill.TargetMode);
        Assert.Equal((1, 2, 1), (skill.Range, skill.Value, skill.MaxTargets));
        Assert.False(skill.AllowSelf);

        // The opponent's own view exposes only their own readouts (none here); the public view
        // has no private domain at all. Neither serialized view may reveal the owner's skill.
        var opponent = session.GetView(ViewerScope.Player1);
        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.All(opponent.OwnUnits ?? [], u => Assert.All(u.Domain.Readouts, r => Assert.Null(r.Skill)));
        Assert.Null(spectator.OwnUnits);
        Assert.DoesNotContain(AuthorityFixtures.TestSkillId, AuthorityFixtures.Json(opponent));
        Assert.DoesNotContain(AuthorityFixtures.TestSkillId, AuthorityFixtures.Json(spectator));

        var ownerBefore = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var weaponBefore = ownerBefore.CurrentWeaponId;
        var hpBefore = spectator.Battle.Units.Single(u => u.UnitId == 2).Hp;
        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [OrderStep(readout)], id: "skill-deliver"));
        Assert.True(submitted.Accepted, submitted.Reject?.ToString() ?? submitted.ActionReject?.Code.ToString());

        var after = session.GetView(ViewerScope.Spectator);
        Assert.Equal(hpBefore - skill.Value, after.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(weaponBefore, session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId);
        Assert.True(ownerBefore.Domain.JarCount > 0);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        var resolved = events.ToList().FindIndex(e => e.Kind == ProjectedEventKind.OrderActionResolved);
        var damaged = events.ToList().FindIndex(e => e.Kind == ProjectedEventKind.DamageDealt);
        Assert.True(resolved >= 0 && damaged > resolved);
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.OrderActionResolved
                                    && e.UnitId == 1
                                    && e.Outcome == "Delivered");
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.DamageDealt
                                    && e.UnitId == 1
                                    && e.TargetUnitId == 2
                                    && e.Amount == skill.Value);
    }


    [Fact]
    public void Use_skill_selects_owned_instance_and_its_order_plan_then_applies_effect_only_after_delivery()
    {
        using var session = CreateOrderSession(seed: 79, withInstancePlan: true);
        var readout = ReachFeasibleOrder(session);
        var candidate = Assert.Single(
            session.GetActionCandidates(PlayerSide.Player0),
            item => item.ActionId == "combat.use_skill"
                && item.SkillInstanceId == "character-1-test-skill"
                && item.SkillOrderPlanId == "plan-skill-order");

        Assert.Equal(readout.ModuleId, candidate.OptionId);
        Assert.Equal(readout.Token, candidate.OptionVersion);
        Assert.Equal(2, candidate.Skill!.Value);
        var ownSkillLibrary = session.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Equal("character-1-test-skill", Assert.Single(ownSkillLibrary.CharacterSkills).Id);
        Assert.Empty(ownSkillLibrary.CurrentWeaponSkills);

        var beforeHp = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp;
        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [
                    new ActionPlanStep
                    {
                        ActionId = candidate.ActionId,
                        TargetUnitId = candidate.TargetUnitId,
                        OptionId = candidate.OptionId,
                        OptionVersion = candidate.OptionVersion,
                        SkillInstanceId = candidate.SkillInstanceId,
                        SkillOrderPlanId = candidate.SkillOrderPlanId,
                    },
                ],
                id: "use-skill-instance"));

        Assert.True(submitted.Accepted, submitted.Reject?.ToString() ?? submitted.ActionReject?.Code.ToString());
        var after = session.GetView(ViewerScope.Spectator);
        Assert.Equal(beforeHp - candidate.Skill.Value, after.Battle.Units.Single(unit => unit.UnitId == 2).Hp);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            item => item.Kind == ProjectedEventKind.OrderActionResolved && item.Outcome == "Delivered");
        Assert.DoesNotContain(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            item => item.Kind == ProjectedEventKind.WeaponConsumed);
        var resolved = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player0, 0),
            item => item.Kind == ProjectedEventKind.OrderActionResolved && item.SkillOrderPlanId == "plan-skill-order");
        Assert.Equal("character-1-test-skill", resolved.SkillInstanceId);
        Assert.Equal("plan-skill-order", resolved.SkillOrderPlanId);
    }



    [Fact]
    public void Role_default_skill_is_materialized_projected_and_registered_without_prebuilt_instance_setup()
    {
        const string instanceId = "unit:1/character/skill:sk_character_test";
        var baseRole = AuthorityFixtures.Role();
        var role = baseRole with
        {
            DefaultSkillIds = [AuthorityFixtures.CharacterTestSkillId],
            DefaultSkillOrderPlans =
            [
                new SkillOrderPlanGrantDefinition(
                    AuthorityFixtures.CharacterTestSkillId,
                    "role-plan",
                    "role-skill-order",
                    0),
            ],
            World = baseRole.World with
            {
                Order = new OrderModuleDefinition(
                    "role-skill-order",
                    OrderType.A,
                    [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 1)],
                    Difficulty: 0),
            },
        };
        var domain = AuthorityFixtures.Domain(1) with { Role = role };
        var player0 = AuthorityFixtures.Unit(
            1,
            PlayerSide.Player0,
            cell: 3,
            baseTick: 1,
            maxHp: 10,
            domain: domain);

        using var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 20261222,
            Units =
            [
                player0,
                AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10),
            ],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal)
            {
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
        });

        var owner = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        var projectedSkill = Assert.Single(owner.CharacterSkills);
        Assert.Equal(instanceId, projectedSkill.Id);
        Assert.Equal("role-plan", Assert.Single(projectedSkill.OrderPlans).Id);
        Assert.Empty(owner.CurrentWeaponSkills);

        AuthorityFixtures.InstallProducer(session, 1, "role-skill-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "role-skill-workbench");
        var order = session.CreateOrder(1, new OrderModuleDefinition(
            "role-skill-order",
            OrderType.A,
            [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 1)],
            Difficulty: 0));
        Assert.True(session.InstallModule(1, order.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);

        var readout = ReachFeasibleOrder(session);
        var candidate = Assert.Single(
            session.GetActionCandidates(PlayerSide.Player0),
            item => item.ActionId == "combat.use_skill"
                && item.SkillInstanceId == instanceId
                && item.SkillOrderPlanId == "role-plan");
        Assert.Equal(readout.ModuleId, candidate.OptionId);
        Assert.Equal(readout.Token, candidate.OptionVersion);
    }

    [Fact]
    public void One_skill_instance_can_bind_multiple_power_tiers_and_a_cheap_order_cannot_unlock_the_high_tier()
    {
        const string skillId = "sk-tiered-instance";
        const string instanceId = "character-1-tiered";
        const string lightPlan = "plan-light";
        const string heavyPlan = "plan-heavy";
        const string cheapPlan = "plan-cheap";
        var skill = new SkillDefinition(
            skillId,
            "蓄力斩",
            "blade",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            Range: 1,
            Value: 2,
            MaxTargets: 1,
            AllowSelf: false,
            PowerTiers:
            [
                new SkillPowerTierDefinition(0, 2, 1, MinimumTotalJars: 1),
                new SkillPowerTierDefinition(3, 7, 1, MinimumTotalJars: 3),
            ],
            Kind: SkillKind.Character);
        var instance = new SkillInstance(
            new SkillInstanceId(instanceId),
            skillId,
            SkillOwnerRef.Character("1"),
            [
                new SkillOrderPlanDefinition(lightPlan, "order-light", 0),
                new SkillOrderPlanDefinition(
                    heavyPlan,
                    "order-heavy",
                    3,
                    new SkillEffectProfileDefinition(
                        Value: 9,
                        Range: 3,
                        MaxTargets: 2,
                        TargetMode: WeaponTargetMode.Group)),
                new SkillOrderPlanDefinition(cheapPlan, "order-cheap", 3),
            ],
            SkillType: SkillKind.Character);
        var player0 = AuthorityFixtures.Unit(
            1,
            PlayerSide.Player0,
            cell: 3,
            baseTick: 1,
            maxHp: 10,
            domain: AuthorityFixtures.Domain(1, capacity: 6, initialLiquidCount: 6)) with
        {
            CharacterSkills = [instance],
        };
        using var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 20261221,
            Units =
            [
                player0,
                AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10),
            ],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal) { [skillId] = skill },
        });

        var producer = session.CreateProducer(1, new ProducerModuleDefinition(
            "tier-producer", 1, ProducerOutputKind.Jar, 3, 6, AuthorityFixtures.Wood, LiquidKind.Yin));
        Assert.True(session.InstallModule(1, producer.Id.Value).Accepted);
        AuthorityFixtures.InstallWorkbench(session, 1, "tier-workbench");
        var light = session.CreateOrder(1, new OrderModuleDefinition(
            "order-light", OrderType.A, [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 1)], Difficulty: 0));
        var heavy = session.CreateOrder(1, new OrderModuleDefinition(
            "order-heavy", OrderType.A, [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 3)], Difficulty: 5));
        var cheap = session.CreateOrder(1, new OrderModuleDefinition(
            "order-cheap", OrderType.A, [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 1)], Difficulty: 3));
        Assert.True(session.InstallModule(1, light.Id.Value).Accepted);
        Assert.True(session.InstallModule(1, heavy.Id.Value).Accepted);
        Assert.True(session.InstallModule(1, cheap.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "tiered-skill-start");

        AuthorityActionCandidate[] candidates = [];
        for (var step = 0; step < 120; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var side = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                if (side == PlayerSide.Player0)
                {
                    candidates = session.GetActionCandidates(PlayerSide.Player0)
                        .Where(candidate => candidate.ActionId == "combat.use_skill"
                            && candidate.SkillInstanceId == instanceId)
                        .ToArray();
                    if (candidates.Any(candidate => candidate.SkillOrderPlanId == lightPlan)
                        && candidates.Any(candidate => candidate.SkillOrderPlanId == heavyPlan))
                        break;
                }

                var pass = session.SubmitIntent(
                    side,
                    AuthorityFixtures.PlanIntent(session, side, [], id: "tiered-pass-" + step));
                Assert.True(pass.Accepted, $"{side}: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                var advance = session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: "tiered-tick-" + step));
                Assert.True(advance.Accepted, advance.Reject?.ToString());
            }
        }

        var lightCandidate = Assert.Single(candidates, candidate => candidate.SkillOrderPlanId == lightPlan);
        var heavyCandidate = Assert.Single(candidates, candidate => candidate.SkillOrderPlanId == heavyPlan);
        Assert.Equal(2, lightCandidate.Skill!.Value);
        Assert.Equal(9, heavyCandidate.Skill!.Value);
        Assert.Equal(3, heavyCandidate.Skill.Range);
        Assert.Equal(2, heavyCandidate.Skill.MaxTargets);
        Assert.Equal(ProjectedSkillTargetMode.Group, heavyCandidate.Skill.TargetMode);
        Assert.DoesNotContain(candidates, candidate => candidate.SkillOrderPlanId == cheapPlan);

        var cheapReadout = session.GetView(ViewerScope.Player0).OwnUnits!.Single().Domain.Readouts
            .Single(readout => readout.ModuleId == cheap.Id.Value);
        var beforeCheapAttempt = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp;
        var cheapAttempt = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [
                    new ActionPlanStep
                    {
                        ActionId = "combat.use_skill",
                        TargetUnitId = 2,
                        OptionId = cheap.Id.Value,
                        OptionVersion = cheapReadout.Token,
                        SkillInstanceId = instanceId,
                        SkillOrderPlanId = cheapPlan,
                    },
                ],
                id: "reject-cheap-tier"));
        Assert.False(cheapAttempt.Accepted);
        Assert.Equal(beforeCheapAttempt, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp);

        var beforeHeavy = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp;
        var heavyResult = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [
                    new ActionPlanStep
                    {
                        ActionId = heavyCandidate.ActionId,
                        TargetUnitId = heavyCandidate.TargetUnitId,
                        OptionId = heavyCandidate.OptionId,
                        OptionVersion = heavyCandidate.OptionVersion,
                        SkillInstanceId = heavyCandidate.SkillInstanceId,
                        SkillOrderPlanId = heavyCandidate.SkillOrderPlanId,
                    },
                ],
                id: "deliver-heavy-tier"));
        Assert.True(heavyResult.Accepted, $"{heavyResult.Reject}/{heavyResult.ActionReject?.Code}");
        Assert.Equal(beforeHeavy - 9, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp);

        var ownerEvent = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player0, 0),
            item => item.Kind == ProjectedEventKind.OrderActionResolved && item.SkillOrderPlanId == heavyPlan);
        Assert.Equal(instanceId, ownerEvent.SkillInstanceId);
        Assert.Equal(heavyPlan, ownerEvent.SkillOrderPlanId);
        Assert.DoesNotContain(
            session.GetEventsAfter(ViewerScope.Player1, 0),
            item => item.SkillInstanceId == instanceId || item.SkillOrderPlanId == heavyPlan);
    }

    [Fact]
    public void Action_candidates_include_feasible_orders_with_owner_token_skill_and_authoritative_targets()
    {
        using var session = CreateOrderSession();
        var readout = ReachFeasibleOrder(session);
        var skill = Assert.IsType<ProjectedOrderSkill>(readout.Skill);

        var candidates = session.GetActionCandidates(PlayerSide.Player0);
        var order = Assert.Single(candidates, c => c.ActionId == "combat.order");
        Assert.Equal(2, order.TargetUnitId);
        Assert.Equal(readout.ModuleId, order.OptionId);
        Assert.Equal(readout.Token, order.OptionVersion);
        Assert.NotNull(order.Skill);
        Assert.Equal(skill.SkillId, order.Skill!.SkillId);
        Assert.Equal(skill.Effect, order.Skill.Effect);
        Assert.Equal(skill.Range, order.Skill.Range);

        // The same candidate fields can be submitted directly and are accepted through the
        // ordinary draft/preview pipeline; no second target rule lives in the page.
        var step = new ActionPlanStep
        {
            ActionId = order.ActionId,
            TargetUnitId = order.TargetUnitId,
            OptionId = order.OptionId,
            OptionVersion = order.OptionVersion,
        };
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var appended = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft!.DraftId,
            step);
        Assert.True(appended.Accepted, $"{appended.Reject}/{appended.ActionReject?.Code}");
        var preview = session.PreviewActionPlan(PlayerSide.Player0, new ActionPlan { Steps = [step] });
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
    }

    [Fact]
    public void Feasible_order_without_a_binding_reports_no_skill_and_is_rejected_without_side_effects()
    {
        using var session = CreateOrderSession(seed: 72, withBinding: false);
        var readout = ReachFeasibleOrder(session);
        Assert.True(readout.Feasible);
        Assert.Null(readout.Skill);
        var before = AuthorityFixtures.Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });
        var revision = session.Revision;

        var rejected = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [OrderStep(readout)], id: "skill-missing-binding"));
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.OrderUnavailable, rejected.ActionReject?.Code);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(before, AuthorityFixtures.Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        }));
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
    }

    [Fact]
    public void Order_stage_transitions_are_recorded_as_owner_only_facts_events_and_replay_projection()
    {
        using var session = CreateOrderSession(seed: 73);
        var readout = ReachFeasibleOrder(session);
        var orderId = readout.ModuleId;
        var orderSubject = $"unit:1/order/{orderId}";

        var beforeOwner = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Contains(beforeOwner.Domain.StateFacts, f =>
            f.Subject == orderSubject && f.Kind == ProjectedStateFactKind.Exists);
        Assert.Contains(beforeOwner.Domain.RegisteredSlots, slot =>
            slot.Subject == orderSubject
            && slot.Kind == ProjectedRegistryRecordKind.OrderExecution
            && slot.OrderId == orderId
            && slot.OwnerSubject == "unit:1"
            && slot.Visibility == ProjectedStateFactVisibility.OwnerPrivate);
        Assert.DoesNotContain(beforeOwner.Domain.StateFacts, f => f.Kind == ProjectedStateFactKind.OrderStage);

        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [OrderStep(readout)], id: "stage-deliver"));
        Assert.True(submitted.Accepted, submitted.Reject?.ToString() ?? submitted.ActionReject?.Code.ToString());

        var owner = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var stageFact = Assert.Single(owner.Domain.StateFacts, f =>
            f.Subject == orderSubject && f.Kind == ProjectedStateFactKind.OrderStage);
        Assert.Equal("order-macro", stageFact.Source);
        Assert.Equal(ProjectedStateFactVisibility.OwnerPrivate, stageFact.Visibility);
        Assert.Equal("Delivered", stageFact.Stage);
        Assert.NotNull(stageFact.StageName);
        Assert.True(stageFact.StageOk);
        Assert.NotNull(stageFact.StageIndex);
        Assert.NotNull(stageFact.SchedulerTick);

        var ownerEvents = session.GetEventsAfter(ViewerScope.Player0, 0);
        var stageEvents = ownerEvents.Where(e => e.Kind == ProjectedEventKind.OrderStageReached).ToArray();
        Assert.NotEmpty(stageEvents);
        Assert.All(stageEvents, e =>
        {
            Assert.Equal(1, e.UnitId);
            Assert.Equal(orderId, e.OrderId);
            Assert.NotNull(e.StageName);
            Assert.NotNull(e.StageIndex);
            Assert.NotNull(e.SchedulerTick);
        });
        Assert.Equal("Locked", stageEvents[0].Outcome);
        Assert.Equal("Delivered", stageEvents[^1].Outcome);
        var orderedOwnerEvents = ownerEvents.ToList();
        var resolvedIndex = orderedOwnerEvents.FindIndex(e => e.Kind == ProjectedEventKind.OrderActionResolved);
        var lastStageIndex = orderedOwnerEvents.FindIndex(e =>
            e.Kind == ProjectedEventKind.OrderStageReached && e.Outcome == "Delivered");
        Assert.True(lastStageIndex >= 0 && lastStageIndex < resolvedIndex);

        // Unified causal graph inside the owner stream: each causal link is a Sequence in
        // that same contiguous stream (never a global kernel counter).
        var stepEvent = Assert.Single(ownerEvents, e =>
            e.Kind == ProjectedEventKind.ActionStepExecuted && e.ActionId == "combat.order");
        Assert.Equal(stepEvent.Sequence, stageEvents[0].CauseSequence);
        Assert.Equal(stageEvents[0].Sequence, stageEvents[1].CauseSequence);
        Assert.Equal(stageEvents[^1].Sequence, stageFact.CauseSequence);
        Assert.Null(stepEvent.CauseSequence);

        // Domain events are owner-visible with causal anchors into the same owner stream.
        var ownerSequences = ownerEvents.Select(e => e.Sequence).ToHashSet();
        var domainEvents = owner.Domain.DomainEvents;
        Assert.All(domainEvents, e => Assert.Equal(1, e.DomainId));
        Assert.Equal(domainEvents.Count, domainEvents.Select(e => e.Sequence).Distinct().Count());
        Assert.All(domainEvents, e =>
        {
            if (e.CauseSequence is long cause)
            {
                Assert.Contains(cause, ownerSequences);
            }
        });
        Assert.Contains(domainEvents, e =>
            e.Kind == ProjectedDomainEventKind.OrderStageTransitioned
            && e.CauseSequence == stepEvent.Sequence
            && e.State is not null);
        Assert.Contains(domainEvents, e =>
            e.Kind == ProjectedDomainEventKind.OrderMacroCompleted
            && e.CauseSequence == stepEvent.Sequence
            && e.Detail == "Delivered");
        Assert.Contains(domainEvents, e =>
            e.Kind == ProjectedDomainEventKind.OrderMonitorRefreshed
            && e.CauseSequence is long cause
            && ownerSequences.Contains(cause));
        Assert.Contains(domainEvents, e =>
            e.Kind == ProjectedDomainEventKind.ProducerProduced
            && e.CauseSequence is long cause
            && ownerEvents.Any(kernelEvent =>
                kernelEvent.Kind == ProjectedEventKind.TickAdvanced && kernelEvent.Sequence == cause));

        // Owner-only: stage facts, stage events and order subjects never reach other viewers.
        var p1 = session.GetView(ViewerScope.Player1);
        var spectatorView = session.GetView(ViewerScope.Spectator);
        Assert.All(p1.OwnUnits ?? [], u =>
        {
            Assert.DoesNotContain(u.Domain.StateFacts, f => f.Subject.StartsWith("unit:1/", StringComparison.Ordinal));
            Assert.DoesNotContain(u.Domain.RegisteredSlots, s => s.Subject.StartsWith("unit:1/", StringComparison.Ordinal));
        });
        Assert.Null(spectatorView.OwnUnits);
        Assert.DoesNotContain(session.GetEventsAfter(ViewerScope.Spectator, 0), e => e.Kind == ProjectedEventKind.OrderStageReached);
        Assert.DoesNotContain(session.GetEventsAfter(ViewerScope.Player1, 0), e => e.Kind == ProjectedEventKind.OrderStageReached);
        Assert.All(session.GetEventsAfter(ViewerScope.Spectator, 0), e =>
        {
            if (e.CauseSequence is long cause)
            {
                Assert.True(cause < e.Sequence);
            }
        });
        var p1Events = session.GetEventsAfter(ViewerScope.Player1, 0);
        Assert.All(p1Events, e =>
        {
            if (e.CauseSequence is long cause)
            {
                Assert.True(cause < e.Sequence);
                Assert.Contains(p1Events, previous => previous.Sequence == cause);
            }
        });
        Assert.All(p1.OwnUnits ?? [], u => Assert.All(u.Domain.DomainEvents, e => Assert.NotEqual(1, e.DomainId)));
        Assert.All(spectatorView.OwnUnits ?? [], u => Assert.Empty(u.Domain.DomainEvents));
        var leaked = AuthorityFixtures.Json(new
        {
            p1,
            spectator = spectatorView,
            spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0),
        });
        Assert.DoesNotContain(orderSubject, leaked, StringComparison.Ordinal);

        // Projected replay through the same filter preserves the owner stage facts and events.
        var replay = session.ExportProjectedReplay(ViewerScope.Player0);
        Assert.Contains(replay.Events, e => e.Kind == ProjectedEventKind.OrderStageReached && e.OrderId == orderId);
        var replayOwner = replay.FinalView.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Contains(replayOwner.Domain.StateFacts, f =>
            f.Kind == ProjectedStateFactKind.OrderStage && f.Subject == orderSubject);
        Assert.Contains(replay.FinalView.OwnUnits!.Single(u => u.UnitId == 1).Domain.DomainEvents, e =>
            e.Kind == ProjectedDomainEventKind.OrderMacroCompleted && e.CauseSequence == stepEvent.Sequence);
        Assert.DoesNotContain(
            session.ExportProjectedReplay(ViewerScope.Spectator).Events,
            e => e.Kind == ProjectedEventKind.OrderStageReached);
    }
}

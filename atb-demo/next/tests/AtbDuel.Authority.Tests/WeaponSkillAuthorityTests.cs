using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Weapon skills are per-weapon SkillInstances. They are usable only through the unified
/// resource-backed combat.use_skill action, and only the currently equipped weapon contributes
/// candidates. Every plan is resolved and delivered through the CharacterDomain order port.
/// </summary>
public sealed class WeaponSkillAuthorityTests
{
    private const string Category = "axe_hammer";
    private const string Current = "w-active-current";
    private const string Reserve = "w-active-reserve";

    private static readonly SkillDefinition AxeStrike = new(
        "sk_axe_cleave", "开山一击", Category,
        SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single,
        Range: 1, Value: 4, MaxTargets: 1, AllowSelf: false);

    private static DuelWeaponDefinition Weapon(string id, string category, params string[] skillIds)
        => new(
            id, category, TickModifier: 0, DamagePerHit: 1, HitCount: 1, Range: 1,
            DuelAttackMode.Single, DefaultSkillIds: skillIds);

    private static AuthoritySession CreateSession(
        IReadOnlyList<SkillDefinition> skills,
        AuthorityUnitSetup player0,
        AuthorityUnitSetup? player1 = null)
    {
        var grants = skills.Select(skill => new SkillOrderPlanGrantDefinition(
            skill.Id,
            "plan:" + skill.Id,
            "order:" + skill.Id,
            skill.Value)).ToArray();
        DuelWeaponDefinition? AddPlans(DuelWeaponDefinition? weapon)
            => weapon is null
                ? null
                : weapon with
                {
                    DefaultSkillOrderPlans = grants
                        .Where(grant => (weapon.DefaultSkillIds ?? []).Contains(grant.SkillDefinitionId, StringComparer.Ordinal))
                        .ToArray(),
                };
        player0 = player0 with
        {
            CurrentWeapon = AddPlans(player0.CurrentWeapon),
            ReserveWeapon = AddPlans(player0.ReserveWeapon),
        };

        var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 20261220,
            Units =
            [
                player0,
                player1 ?? AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10),
            ],
            Skills = skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal),
        });

        AuthorityFixtures.InstallProducer(session, 1, "weapon-skill-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "weapon-skill-workbench");
        foreach (var skill in skills)
        {
            var order = session.CreateOrder(1, new OrderModuleDefinition(
                "order:" + skill.Id,
                OrderType.A,
                [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 1)],
                Difficulty: skill.Value));
            Assert.True(session.InstallModule(1, order.Id.Value).Accepted);
        }

        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "weapon-skill-start");
        return session;
    }

    private static AuthorityUnitSetup Striker(
        DuelWeaponDefinition? current = null,
        DuelWeaponDefinition? reserve = null,
        int cell = 3)
        => AuthorityFixtures.Unit(
            1,
            PlayerSide.Player0,
            cell: cell,
            baseTick: 1,
            maxHp: 10,
            current: current ?? Weapon(Current, Category, AxeStrike.Id),
            reserve: reserve ?? Weapon(Reserve, Category, AxeStrike.Id));

    private static AuthorityActionCandidate ReachCandidate(
        AuthoritySession session,
        string skillInstanceSuffix,
        int targetId)
    {
        for (var step = 0; step < 100; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var side = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                if (side == PlayerSide.Player0)
                {
                    var candidate = session.GetActionCandidates(PlayerSide.Player0).FirstOrDefault(item =>
                        item.ActionId == "combat.use_skill"
                        && item.SkillInstanceId is not null
                        && item.SkillInstanceId.EndsWith(skillInstanceSuffix, StringComparison.Ordinal)
                        && item.TargetUnitId == targetId);
                    if (candidate is not null) return candidate;
                }

                var pass = session.SubmitIntent(
                    side,
                    AuthorityFixtures.PlanIntent(session, side, [], id: "weapon-skill-pass-" + step));
                Assert.True(pass.Accepted, $"{side}: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        Assert.Fail("No feasible skill/order candidate appeared.");
        return null!;
    }

    private static IntentAck Submit(AuthoritySession session, AuthorityActionCandidate candidate, string id)
        => session.SubmitIntent(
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
                id: id));

    [Fact]
    public void Weapon_skill_is_a_per_instance_resource_backed_action_and_never_consumes_the_weapon()
    {
        using var session = CreateSession([AxeStrike], Striker());
        var candidate = ReachCandidate(session, "/weapon:1/skill:" + AxeStrike.Id, 2);
        var before = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp;

        var result = Submit(session, candidate, "weapon-skill-delivery");
        Assert.True(result.Accepted, $"{result.Reject}/{result.ActionReject?.Code}");

        var after = session.GetView(ViewerScope.Spectator);
        Assert.Equal(before - AxeStrike.Value, after.Battle.Units.Single(unit => unit.UnitId == 2).Hp);
        Assert.Equal(Current, session.GetView(ViewerScope.Player0).OwnUnits!.Single().CurrentWeaponId);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Contains(events, item => item.Kind == ProjectedEventKind.OrderActionResolved && item.Outcome == "Delivered");
        Assert.DoesNotContain(events, item => item.Kind is ProjectedEventKind.WeaponConsumed or ProjectedEventKind.WeaponSwitched);
    }

    [Fact]
    public void One_weapon_can_grant_multiple_skill_instances_and_candidates_select_each_instance_plan()
    {
        var guard = AxeStrike with
        {
            Id = "sk_axe_guard",
            Name = "护身架势",
            Effect = SkillEffect.Heal,
            TargetSide = SkillTargetSide.Ally,
            Value = 2,
            AllowSelf = true,
        };
        var current = Weapon(Current, Category, AxeStrike.Id, guard.Id);
        using var session = CreateSession([AxeStrike, guard], Striker(current, Weapon(Reserve, Category)));
        _ = ReachCandidate(session, "/weapon:1/skill:" + AxeStrike.Id, 2);

        var candidates = session.GetActionCandidates(PlayerSide.Player0)
            .Where(item => item.ActionId == "combat.use_skill")
            .ToArray();
        Assert.Equal(2, candidates.Length);
        Assert.Equal(
            new[] { AxeStrike.Id, guard.Id }.OrderBy(id => id, StringComparer.Ordinal),
            candidates.Select(item => item.Skill!.SkillId).OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(2, candidates.Select(item => item.SkillInstanceId).Distinct(StringComparer.Ordinal).Count());
        Assert.All(candidates, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.SkillOrderPlanId));
            Assert.NotNull(item.OptionId);
            Assert.False(string.IsNullOrWhiteSpace(item.OptionVersion));
        });
    }

    [Fact]
    public void Reserve_weapon_skill_is_not_available_until_the_weapon_is_switched_into_current_slot()
    {
        var sword = AxeStrike with { Id = "sk_sword_jab", Name = "刺击", Category = "sword", Value = 2 };
        using var session = CreateSession(
            [AxeStrike, sword],
            Striker(
                Weapon(Current, "sword", sword.Id),
                Weapon(Reserve, Category, AxeStrike.Id)));
        _ = ReachCandidate(session, "/weapon:1/skill:" + sword.Id, 2);

        var before = session.GetActionCandidates(PlayerSide.Player0)
            .Where(item => item.ActionId == "combat.use_skill")
            .ToArray();
        Assert.Contains(before, item => item.Skill!.SkillId == sword.Id);
        Assert.DoesNotContain(before, item => item.Skill!.SkillId == AxeStrike.Id);
        var beforeLibrary = session.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Equal(sword.Id, Assert.Single(beforeLibrary.CurrentWeaponSkills).DefinitionId);
        Assert.Empty(beforeLibrary.CharacterSkills);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var switched = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft!.DraftId,
            new ActionPlanStep { ActionId = "prep.switch" });
        Assert.True(switched.Accepted, $"{switched.Reject}/{switched.ActionReject?.Code}");

        var after = session.GetActionCandidates(PlayerSide.Player0)
            .Where(item => item.ActionId == "combat.use_skill")
            .ToArray();
        Assert.Contains(after, item => item.Skill!.SkillId == AxeStrike.Id);
        Assert.DoesNotContain(after, item => item.Skill!.SkillId == sword.Id);
        var afterLibrary = session.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Equal(AxeStrike.Id, Assert.Single(afterLibrary.CurrentWeaponSkills).DefinitionId);
        Assert.Empty(afterLibrary.CharacterSkills);
    }


    [Fact]
    public void Same_skill_definition_keeps_distinct_order_plans_on_each_weapon_instance()
    {
        var current = Weapon(Current, Category, AxeStrike.Id) with
        {
            DefaultSkillOrderPlans =
            [
                new SkillOrderPlanGrantDefinition(AxeStrike.Id, "current-plan", "order-current", AxeStrike.Value),
            ],
        };
        var reserve = Weapon(Reserve, Category, AxeStrike.Id) with
        {
            DefaultSkillOrderPlans =
            [
                new SkillOrderPlanGrantDefinition(AxeStrike.Id, "reserve-plan", "order-reserve", AxeStrike.Value),
            ],
        };
        var player0 = Striker(current, reserve);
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
                [AxeStrike.Id] = AxeStrike,
            },
        });
        AuthorityFixtures.InstallProducer(session, 1, "weapon-instance-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "weapon-instance-workbench");
        foreach (var orderId in new[] { "order-current", "order-reserve" })
        {
            var order = session.CreateOrder(1, new OrderModuleDefinition(
                orderId,
                OrderType.A,
                [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 1)],
                Difficulty: AxeStrike.Value));
            Assert.True(session.InstallModule(1, order.Id.Value).Accepted);
        }
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "weapon-instance-plan-start");

        var currentCandidate = ReachCandidate(session, "/weapon:1/skill:" + AxeStrike.Id, 2);
        Assert.Equal("current-plan", currentCandidate.SkillOrderPlanId);
        Assert.DoesNotContain(
            session.GetActionCandidates(PlayerSide.Player0),
            item => item.SkillOrderPlanId == "reserve-plan");

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var switched = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft!.DraftId,
            new ActionPlanStep { ActionId = "prep.switch" });
        Assert.True(switched.Accepted, $"{switched.Reject}/{switched.ActionReject?.Code}");

        var afterSwitch = session.GetActionCandidates(PlayerSide.Player0)
            .Where(item => item.ActionId == "combat.use_skill")
            .ToArray();
        var reserveCandidate = Assert.Single(afterSwitch);
        Assert.Equal("reserve-plan", reserveCandidate.SkillOrderPlanId);
        Assert.Equal("unit:1/weapon:2/skill:" + AxeStrike.Id, reserveCandidate.SkillInstanceId);
        Assert.DoesNotContain(afterSwitch, item => item.SkillOrderPlanId == "current-plan");
    }

    [Fact]
    public void Direct_combat_skill_action_is_not_registered_any_more()
    {
        using var session = CreateSession([AxeStrike], Striker());
        _ = ReachCandidate(session, "/weapon:1/skill:" + AxeStrike.Id, 2);
        var result = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "combat.skill", TargetUnitId = 2 }],
                id: "reject-direct-skill"));

        Assert.False(result.Accepted);
        Assert.Equal(ActionRejectCode.UnknownAction, result.ActionReject?.Code);
        Assert.DoesNotContain(session.GetActionCandidates(PlayerSide.Player0), item => item.ActionId == "combat.skill");
    }
}

using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// End-to-end authority coverage of the new skill/order model: each SkillInstance owns its order
/// instances, delivery of a feasible order triggers the highest Lv.1/2/3 whose threshold is met
/// by that order's total Jar count, and unavailable sources (reserve weapon, insufficient jars)
/// never produce candidates.
/// </summary>
public sealed class OrderSkillAuthorityTests
{
    private static readonly ShapeId Wood = new("wood");

    private static SkillDefinition Definition(
        string id,
        SkillKind kind,
        IReadOnlyList<SkillPowerTierDefinition>? tiers = null) => new(
        id, id + "-name", "test", kind, null,
        tiers ??
        [
            new SkillPowerTierDefinition(1, 1, 2, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(2, 2, 4, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(3, 3, 6, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
        ]);

    private static AuthoritySession CreateSession(
        ulong seed = 71,
        bool includeReserveSkill = true,
        List<SkillPowerTierDefinition>? mutableWeaponTiers = null,
        List<OrderRequirement>? mutableCapTwoRequirements = null)
    {
        var charSkill = new SkillInstance(new SkillInstanceId("seat:p0/skill:char"), "sk-char", SkillKind.Character,
            [new SkillOrderInstance("cap-char", [new OrderRequirement(Wood, LiquidKind.Yin, 2)])]);
        var weaponSkill = new SkillInstance(new SkillInstanceId("seat:p0/skill:wpn"), "sk-wpn", SkillKind.Weapon,
            [
                new SkillOrderInstance("cap-one", [new OrderRequirement(Wood, LiquidKind.Yin, 1)]),
                new SkillOrderInstance("cap-two", mutableCapTwoRequirements ?? [new OrderRequirement(Wood, LiquidKind.Yin, 2)]),
                new SkillOrderInstance("cap-three", [new OrderRequirement(Wood, LiquidKind.Yin, 3)]),
            ]);
        var duplicateWeaponSkill = new SkillInstance(new SkillInstanceId("seat:p0/skill:wpn-copy"), "sk-wpn", SkillKind.Weapon,
            [new SkillOrderInstance("cap-two", [new OrderRequirement(Wood, LiquidKind.Yin, 3)])]);
        var reserveSkill = new SkillInstance(new SkillInstanceId("seat:p0/skill:res"), "sk-wpn", SkillKind.Weapon,
            [new SkillOrderInstance("cap-reserve", [new OrderRequirement(Wood, LiquidKind.Yin, 1)])]);
        var inventory = includeReserveSkill
            ? new SkillLibrary([charSkill, weaponSkill, duplicateWeaponSkill, reserveSkill])
            : new SkillLibrary([charSkill, weaponSkill, duplicateWeaponSkill]);
        var unit = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10) with
        {
            CharacterSkillInstanceIds = [charSkill.Id],
            CurrentWeaponSkillInstanceIds = [weaponSkill.Id, duplicateWeaponSkill.Id],
            ReserveWeaponSkillInstanceIds = includeReserveSkill ? [reserveSkill.Id] : [],
        };
        var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = seed,
            Units = [unit, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 20)],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal)
            {
                ["sk-char"] = Definition("sk-char", SkillKind.Character),
                ["sk-wpn"] = Definition("sk-wpn", SkillKind.Weapon, mutableWeaponTiers),
            },
            SkillInventory = inventory,
        });
        AuthorityFixtures.InstallProducer(session, 1, "skill-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "skill-workbench");

        // One order module per installed skill order instance. Module definition ids are the
        // skill-instance/order-instance keys resolved by the authority catalog.
        foreach (var order in new[]
                 {
                     (Skill: charSkill, OrderId: "cap-char"),
                     (Skill: weaponSkill, OrderId: "cap-one"),
                     (Skill: weaponSkill, OrderId: "cap-two"),
                     (Skill: weaponSkill, OrderId: "cap-three"),
                     (Skill: duplicateWeaponSkill, OrderId: "cap-two"),
                 })
        {
            var module = session.CreateOrder(1, new OrderModuleDefinition(
                $"{order.Skill.Id.Value}/order:{order.OrderId}",
                OrderType.A,
                [new OrderRequirement(Wood, LiquidKind.Yin, order.Skill.FindOrder(order.OrderId)!.Requirements[0].Count)]));
            Assert.True(session.InstallModule(1, module.Id.Value).Accepted);
        }
        if (includeReserveSkill)
        {
            var module = session.CreateOrder(1, new OrderModuleDefinition(
                $"{reserveSkill.Id.Value}/order:cap-reserve",
                OrderType.A,
                [new OrderRequirement(Wood, LiquidKind.Yin, 2)]));
            Assert.True(session.InstallModule(1, module.Id.Value).Accepted);
        }

        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "skill-drive-start");
        return session;
    }

    private static AuthorityActionCandidate ReachCandidate(AuthoritySession session, string skillInstanceId, string orderId)
    {
        for (var step = 0; step < 300; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                var candidate = session.GetActionCandidates(PlayerSide.Player0).FirstOrDefault(item =>
                    item.ActionId == "combat.use_skill"
                    && item.SkillInstanceId == skillInstanceId
                    && item.TargetUnitId == 2
                    && item.SkillOrderInstanceId == orderId);
                if (candidate is not null) return candidate;
            }

            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                var pass = session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, [], id: $"skill-pass-{step}"));
                Assert.True(pass.Accepted, $"{seat} pass: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        Assert.Fail("Player0 never reached the requested feasible skill-order candidate.");
        return null!;
    }

    [Fact]
    public void Order_delivery_triggers_the_highest_met_level_and_preserves_the_weapon()
    {
        using var session = CreateSession();
        var candidate = ReachCandidate(session, "seat:p0/skill:wpn", "cap-two");
        Assert.Equal(2, candidate.Skill!.Level);
        Assert.Equal(4, candidate.Skill.Value);

        var before = session.GetView(ViewerScope.Spectator);
        var targetHp = before.Battle.Units.Single(unit => unit.UnitId == 2).Hp;
        var weaponBefore = session.GetView(ViewerScope.Player0).OwnUnits!.Single().CurrentWeaponId;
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
                        SkillOrderInstanceId = candidate.SkillOrderInstanceId,
                    },
                ],
                id: "skill-two"));
        Assert.True(submitted.Accepted, $"{submitted.Reject}/{submitted.ActionReject?.Code}");

        var after = session.GetView(ViewerScope.Spectator);
        Assert.Equal(targetHp - 4, after.Battle.Units.Single(unit => unit.UnitId == 2).Hp);
        Assert.Equal(weaponBefore, session.GetView(ViewerScope.Player0).OwnUnits!.Single().CurrentWeaponId);
        Assert.Contains(session.GetEventsAfter(ViewerScope.Spectator, 0), item =>
            item.Kind == ProjectedEventKind.OrderActionResolved && item.Outcome == "Delivered");
    }

    [Fact]
    public void Authority_freezes_skill_tiers_and_order_requirements_at_creation()
    {
        var tiers = new List<SkillPowerTierDefinition>
        {
            new(1, 1, 2, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new(2, 2, 4, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new(3, 3, 6, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
        };
        var requirements = new List<OrderRequirement>
        {
            new(Wood, LiquidKind.Yin, 2),
        };

        using var session = CreateSession(
            mutableWeaponTiers: tiers,
            mutableCapTwoRequirements: requirements);

        // Mutate caller-owned inputs after kernel compilation and inventory registration.
        tiers[1] = tiers[1] with { MinimumTotalJars = 200, Value = 40 };
        requirements[0] = new OrderRequirement(Wood, LiquidKind.Yin, 3);

        var candidate = ReachCandidate(session, "seat:p0/skill:wpn", "cap-two");
        Assert.Equal(2, candidate.Skill!.Level);
        Assert.Equal(4, candidate.Skill.Value);
    }

    [Fact]
    public void Same_definition_and_local_order_id_remain_isolated_by_skill_instance_at_runtime()
    {
        using var session = CreateSession();
        var original = ReachCandidate(session, "seat:p0/skill:wpn", "cap-two");
        var duplicate = ReachCandidate(session, "seat:p0/skill:wpn-copy", "cap-two");

        Assert.Equal(original.SkillOrderInstanceId, duplicate.SkillOrderInstanceId);
        Assert.NotEqual(original.SkillInstanceId, duplicate.SkillInstanceId);
        Assert.NotEqual(original.OptionId, duplicate.OptionId);

        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [
                    new ActionPlanStep
                    {
                        ActionId = duplicate.ActionId,
                        TargetUnitId = duplicate.TargetUnitId,
                        OptionId = duplicate.OptionId,
                        OptionVersion = duplicate.OptionVersion,
                        SkillInstanceId = duplicate.SkillInstanceId,
                        SkillOrderInstanceId = duplicate.SkillOrderInstanceId,
                    },
                ],
                id: "same-definition-instance-isolation"));
        Assert.True(submitted.Accepted, $"{submitted.Reject}/{submitted.ActionReject?.Code}");

        var resolved = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player0, 0),
            item => item.Kind == ProjectedEventKind.OrderActionResolved);
        Assert.Equal(duplicate.SkillInstanceId, resolved.SkillInstanceId);
        Assert.Equal("cap-two", resolved.SkillOrderInstanceId);

        // Skill-scroll identity is owner-only metadata; public observers see the action result,
        // not the private inventory identity that selected it.
        var spectatorResolved = Assert.Single(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            item => item.Kind == ProjectedEventKind.OrderActionResolved);
        Assert.Null(spectatorResolved.SkillInstanceId);
        Assert.Null(spectatorResolved.SkillOrderInstanceId);

        // The original scroll still owns its own module/candidate after the other scroll ran.
        var originalAgain = ReachCandidate(session, "seat:p0/skill:wpn", "cap-two");
        Assert.Equal(original.SkillInstanceId, originalAgain.SkillInstanceId);
        Assert.Equal(original.SkillOrderInstanceId, originalAgain.SkillOrderInstanceId);
    }

    [Fact]
    public void Current_weapon_and_character_sources_are_available_but_reserve_weapon_skill_is_not()
    {
        using var session = CreateSession();
        for (var step = 0; step < 300; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                var candidates = session.GetActionCandidates(PlayerSide.Player0);
                Assert.DoesNotContain(candidates, item => item.SkillInstanceId == "seat:p0/skill:res");
                if (candidates.Any(item => item.SkillInstanceId == "seat:p0/skill:wpn" && item.SkillOrderInstanceId == "cap-one")
                    && candidates.Any(item => item.SkillInstanceId == "seat:p0/skill:char" && item.SkillOrderInstanceId == "cap-char"))
                {
                    return;
                }
            }
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                var pass = session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, [], id: $"source-pass-{step}"));
                Assert.True(pass.Accepted);
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }
        Assert.Fail("Expected character and current-weapon skill candidates.");
    }
}

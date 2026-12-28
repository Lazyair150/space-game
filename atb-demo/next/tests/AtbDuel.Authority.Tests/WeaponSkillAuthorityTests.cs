using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class WeaponSkillAuthorityTests
{
    private static readonly ShapeId Wood = new("wood");

    private static SkillDefinition AxeStrike => new(
        "sk_axe_cleave", "开山一击", "axe_hammer", SkillKind.Weapon, null,
        [
            new SkillPowerTierDefinition(1, 1, 3, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(2, 2, 5, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(3, 3, 8, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
        ]);

    private static WeaponComposition CreateWeaponComposition()
        => WeaponComposition.Of(
            AuthorityFixtures.Weapon("weapon-current", "w-p0-1-current"),
            AuthorityFixtures.Weapon("weapon-reserve", "w-p0-1-reserve"));

    private static (AuthoritySession Session, SkillInstance Skill) CreateSession()
    {
        var skill = new SkillInstance(new SkillInstanceId("seat:p0/skill:axe"), "sk_axe_cleave", SkillKind.Weapon,
            [new SkillOrderInstance("o3", [new OrderRequirement(Wood, LiquidKind.Yin, 3)])]);
        var unit = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 1, maxHp: 10) with
        {
            Weapons = CreateWeaponComposition(),
            CurrentWeaponSkillInstanceIds = [skill.Id],
            ReserveWeaponSkillInstanceIds = [],
        };
        var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 20261220,
            Units = [unit, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 50, maxHp: 20)],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal) { [skill.DefinitionId] = AxeStrike },
            SkillInventory = new SkillLibrary([skill]),
        });
        AuthorityFixtures.InstallProducer(session, 1, "weapon-skill-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "weapon-skill-workbench");
        var module = session.CreateOrder(1, new OrderModuleDefinition(
            $"{skill.Id.Value}/order:o3", OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 3)]));
        Assert.True(session.InstallModule(1, module.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "weapon-skill-start");
        return (session, skill);
    }

    [Fact]
    public void Current_weapon_skill_order_delivers_lv3_effect_without_consuming_or_switching_the_weapon()
    {
        var (session, skill) = CreateSession();
        using var _ = session;
        AuthorityActionCandidate? candidate = null;
        for (var step = 0; step < 300 && candidate is null; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                candidate = session.GetActionCandidates(PlayerSide.Player0).FirstOrDefault(item =>
                    item.ActionId == "combat.use_skill"
                    && item.SkillInstanceId == skill.Id.Value
                    && item.SkillOrderInstanceId == "o3"
                    && item.TargetUnitId == 2);
                if (candidate is not null) break;
            }
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, [], id: $"wpn-pass-{step}")).Accepted);
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }
        Assert.NotNull(candidate);
        Assert.Equal(3, candidate!.Skill!.Level);
        Assert.Equal(8, candidate.Skill.Value);
        var hpBefore = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp;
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
                id: "weapon-skill-delivery"));
        Assert.True(submitted.Accepted, $"{submitted.Reject}/{submitted.ActionReject?.Code}");
        Assert.Equal(hpBefore - 8, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp);
        Assert.Equal("w-p0-1-current", session.GetView(ViewerScope.Player0).OwnUnits!.Single().CurrentWeaponId);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Contains(events, item => item.Kind == ProjectedEventKind.OrderActionResolved && item.Outcome == "Delivered");
        Assert.DoesNotContain(events, item => item.Kind is ProjectedEventKind.WeaponConsumed or ProjectedEventKind.WeaponSwitched);
    }

    [Fact]
    public void A_skill_instance_installed_in_reserve_weapon_has_no_candidates_until_switched()
    {
        var skill = new SkillInstance(new SkillInstanceId("seat:p0/skill:reserve"), "sk_axe_cleave", SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(Wood, LiquidKind.Yin, 1)])]);
        var unit = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 1, maxHp: 10) with
        {
            Weapons = CreateWeaponComposition(),
            CurrentWeaponSkillInstanceIds = [],
            ReserveWeaponSkillInstanceIds = [skill.Id],
        };
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 12,
            Units = [unit, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 50, maxHp: 10)],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal) { [skill.DefinitionId] = AxeStrike },
            SkillInventory = new SkillLibrary([skill]),
        });
        AuthorityFixtures.InstallProducer(session, 1, "p");
        AuthorityFixtures.InstallWorkbench(session, 1, "w");
        var module = session.CreateOrder(1, new OrderModuleDefinition(
            $"{skill.Id.Value}/order:o1", OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 1)]));
        Assert.True(session.InstallModule(1, module.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "reserve-start");
        for (var step = 0; step < 80; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                Assert.DoesNotContain(session.GetActionCandidates(PlayerSide.Player0), item => item.SkillInstanceId == skill.Id.Value);
                return;
            }
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(item => item.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, [], id: $"reserve-pass-{step}")).Accepted);
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }
        Assert.Fail("Player0 never became pending.");
    }
}

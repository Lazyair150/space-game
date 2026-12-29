using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Rule strategy concepts: Authority compiles the injected victory, settlement and movement
/// strategies into the kernel and verifies them through the public projection.
/// </summary>
public sealed class RuleStrategyAuthorityTests
{
    private static AuthoritySession CreateSession(
        RuleSetDefinition rules,
        int p0FrontBaseTick = 1,
        int p1FrontBaseTick = 50,
        int p1FrontMaxHp = 2,
        int p0FrontMaxHp = 10,
        ArmorEquipment? defenderArmor = null,
        WeaponComposition? p0Weapons = null)
    {
        var p0Front = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: p0FrontBaseTick, maxHp: p0FrontMaxHp);
        if (p0Weapons is not null)
        {
            p0Front = p0Front with { Weapons = p0Weapons };
        }
        var p0Back = AuthorityFixtures.Unit(2, PlayerSide.Player0, 2, baseTick: 50, maxHp: 10);
        var p1Front = AuthorityFixtures.Unit(3, PlayerSide.Player1, 4, baseTick: p1FrontBaseTick, maxHp: p1FrontMaxHp);
        if (defenderArmor is not null)
        {
            p1Front = p1Front with { EquippedArmors = [defenderArmor] };
        }

        var p1Back = AuthorityFixtures.Unit(4, PlayerSide.Player1, 5, baseTick: 50, maxHp: 10);
        var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 77,
            Units = [p0Front, p0Back, p1Front, p1Back],
            RuleSet = rules,
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal),
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "rules-start");
        return session;
    }

    private static void ReachPending(AuthoritySession session, int unitId)
    {
        for (var i = 0; i < 60; i++)
        {
            var view = session.GetView(ViewerScope.Spectator);
            if (view.Battle.PendingUnitId == unitId)
            {
                return;
            }

            if (view.Battle.PendingUnitId is int pending)
            {
                var side = view.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(side, AuthorityFixtures.PlanIntent(session, side, [], id: $"rules-pass-{i}")).Accepted);
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        Assert.Fail($"Unit {unitId} never became pending.");
    }

    private static void SubmitAttack(AuthoritySession session, PlayerSide side, int targetId)
    {
        var ack = session.SubmitIntent(
            side,
            AuthorityFixtures.PlanIntent(
                session,
                side,
                [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = targetId }],
                id: $"rules-attack-{targetId}"));
        Assert.True(ack.Accepted, $"{ack.Reject}/{ack.ActionReject?.Code}");
    }

    private static void DriveUntilSettlement(AuthoritySession session)
    {
        for (var i = 0; i < 80; i++)
        {
            var view = session.GetView(ViewerScope.Spectator);
            if (view.Battle.Round > 1 || view.Battle.Outcome != MatchOutcome.Ongoing)
            {
                return;
            }

            if (view.Battle.PendingUnitId is int pending)
            {
                var side = view.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(side, AuthorityFixtures.PlanIntent(session, side, [], id: $"rules-settle-{i}")).Accepted);
            }
            else if (!session.SubmitIntent(PlayerSide.Player0, AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick)).Accepted)
            {
                return;
            }
        }

        Assert.Fail("Round settlement never occurred.");
    }

    [Fact]
    public void First_fall_ruleset_ends_the_match_on_one_casualty_while_elimination_continues()
    {
        using var standard = CreateSession(RuleSetDefinition.Standard);
        ReachPending(standard, 1);
        SubmitAttack(standard, PlayerSide.Player0, 3);
        DriveUntilSettlement(standard);
        var standardView = standard.GetView(ViewerScope.Spectator);
        Assert.Equal(MatchOutcome.Ongoing, standardView.Battle.Outcome);
        Assert.Equal(2, standardView.Battle.Round);
        Assert.Equal("Battle", standardView.Battle.Phase);

        using var firstFall = CreateSession(new RuleSetDefinition(victory: VictoryDefinition.FirstFall));
        ReachPending(firstFall, 1);
        SubmitAttack(firstFall, PlayerSide.Player0, 3);
        DriveUntilSettlement(firstFall);
        var firstFallView = firstFall.GetView(ViewerScope.Spectator);
        Assert.Equal(MatchOutcome.Player0Win, firstFallView.Battle.Outcome);
        Assert.Equal(1, firstFallView.Battle.Round);
        Assert.Equal("GameOver", firstFallView.Battle.Phase);
    }

    [Fact]
    public void Direct_hp_ruleset_bypasses_armor_through_the_authority_projection()
    {
        var armor = new ArmorEquipment(
            "armor-slot:1",
            new ArmorInstance(
                new ArmorInstanceId("rules/armor"),
                new ArmorDefinition("rules-armor", "rules-armor", PhysicalArmor: 10, MagicArmor: 0)));

        using var standard = CreateSession(RuleSetDefinition.Standard, p1FrontMaxHp: 20, defenderArmor: armor);
        ReachPending(standard, 1);
        SubmitAttack(standard, PlayerSide.Player0, 3);
        var standardTarget = standard.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 3);
        Assert.Equal(20, standardTarget.Hp);
        Assert.Equal(8, standardTarget.PhysicalArmor);

        using var direct = CreateSession(
            new RuleSetDefinition(settlement: SettlementDefinition.DirectHp),
            p1FrontMaxHp: 20,
            defenderArmor: armor);
        ReachPending(direct, 1);
        SubmitAttack(direct, PlayerSide.Player0, 3);
        var directTarget = direct.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 3);
        Assert.Equal(18, directTarget.Hp);
        Assert.Equal(10, directTarget.PhysicalArmor);
    }

    [Fact]
    public void Movement_concept_governs_whether_survivors_keep_their_cells_after_round_settlement()
    {
        using var standard = CreateSession(
            RuleSetDefinition.Standard,
            p0FrontBaseTick: 50,
            p1FrontBaseTick: 1,
            p0FrontMaxHp: 2);
        ReachPending(standard, 3);
        SubmitAttack(standard, PlayerSide.Player1, 1);
        DriveUntilSettlement(standard);
        Assert.Equal(2, standard.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Cell);

        using var compact = CreateSession(
            new RuleSetDefinition(movement: MovementDefinition.CompactFrontFirst),
            p0FrontBaseTick: 50,
            p1FrontBaseTick: 1,
            p0FrontMaxHp: 2);
        ReachPending(compact, 3);
        SubmitAttack(compact, PlayerSide.Player1, 1);
        DriveUntilSettlement(compact);
        Assert.Equal(3, compact.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Cell);
    }

    [Fact]
    public void Standard_ruleset_preserves_arbitrary_one_vs_one_deployment_and_prep_movement()
    {
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 91,
            Units =
            [
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 1, baseTick: 2, maxHp: 20),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 6, baseTick: 5, maxHp: 20),
            ],
            RuleSet = RuleSetDefinition.Standard,
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal),
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "movement-deploy-start");

        ReachPending(session, 1);
        var move = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "prep.swap", TargetPositionId = "P0-2" }],
                id: "movement-swap"));
        Assert.True(move.Accepted, $"{move.Reject}/{move.ActionReject?.Code}");
        Assert.Equal(2, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).Cell);

        DriveUntilSettlement(session);
        var settled = session.GetView(ViewerScope.Spectator);
        Assert.Equal(2, settled.Battle.Units.Single(u => u.UnitId == 1).Cell);
        Assert.Equal(6, settled.Battle.Units.Single(u => u.UnitId == 2).Cell);
    }

    [Fact]
    public void Unarmed_concept_governs_weaponless_attacks_end_to_end()
    {
        using var none = CreateSession(
            new RuleSetDefinition(unarmed: UnarmedDefinition.None),
            p0Weapons: WeaponComposition.Empty);
        ReachPending(none, 1);
        var rejected = none.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                none,
                PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 3 }],
                id: "rules-unarmed-none"));
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.NoCurrentWeapon, rejected.ActionReject?.Code);
        Assert.Equal(2, none.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 3).Hp);

        var heavy = new UnarmedDefinition("unarmed-heavy", UnarmedMode.BasicStrike, damagePerHit: 2, range: 3, hitCount: 1);
        using var custom = CreateSession(
            new RuleSetDefinition(unarmed: heavy),
            p1FrontMaxHp: 20,
            p0Weapons: WeaponComposition.Empty);
        ReachPending(custom, 1);
        SubmitAttack(custom, PlayerSide.Player0, 3);
        Assert.Equal(18, custom.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 3).Hp);
    }
}

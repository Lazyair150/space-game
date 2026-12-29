using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Environment-independent concept: weapon individual and composition across the authority
/// boundary. Setup stays a pure declaration of typed handles and templates; Authority compiles
/// fresh weapon individuals per session and hands only compiled profiles to the kernel.
/// </summary>
public sealed class WeaponCompositionAuthorityTests
{
    private static WeaponDefinition Blade(string id, int damage)
        => new(id, id, "blade", 1, 2, WeaponTargetMode.Single, 0,
            [new WeaponDamageComponent(DamageChannel.Strike, damage)], SkillSlotCapacity: 2);

    private static AuthoritySetup Setup(WeaponComposition composition, SkillLibrary? skills = null)
        => new()
        {
            Seed = 31,
            Units =
            [
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 10, maxHp: 10) with
                {
                    Weapons = composition,
                    CharacterSkillInstanceIds = [],
                    CurrentWeaponSkillInstanceIds = [],
                    ReserveWeaponSkillInstanceIds = [],
                },
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 100, maxHp: 10) with
                {
                    Weapons = WeaponComposition.Empty,
                    CharacterSkillInstanceIds = [],
                    CurrentWeaponSkillInstanceIds = [],
                    ReserveWeaponSkillInstanceIds = [],
                },
            ],
            Skills = new Dictionary<string, SkillDefinition>
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
            SkillInventory = skills,
        };

    private static void ReachPendingPlayer0(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session);
        for (var i = 0; i < 20; i++)
        {
            if (session.GetView(ViewerScope.Spectator).Battle.PendingUnitId == 1)
                return;
            Assert.Null(session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
            AuthorityFixtures.Advance(session);
        }
        Assert.Fail("Player0 never became pending.");
    }

    [Fact]
    public void Distinct_weapon_individuals_survive_a_switch_and_keep_their_own_identities()
    {
        var composition = WeaponComposition.Of(
            WeaponComposition.Slot(new WeaponInstanceId("weapon:a"), Blade("w-a", 2), 1),
            WeaponComposition.Slot(new WeaponInstanceId("weapon:b"), Blade("w-b", 3), 2));
        using var session = AuthorityFixtures.CreateSession(Setup(composition));
        AuthorityFixtures.BindBoth(session);

        var initial = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Equal("weapon:a", initial.CurrentWeaponInstanceId);
        Assert.Equal("weapon:b", initial.ReserveWeaponInstanceId);
        Assert.Equal("w-a", initial.CurrentWeapon?.Id);
        Assert.Equal("w-b", initial.ReserveWeapon?.Id);

        ReachPendingPlayer0(session);
        var ack = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "prep.switch" }]));
        Assert.True(ack.Accepted, ack.Reject?.ToString() ?? ack.ActionReject?.Code.ToString());

        var switched = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Equal("weapon:b", switched.CurrentWeaponInstanceId);
        Assert.Equal("weapon:a", switched.ReserveWeaponInstanceId);
        Assert.Equal("w-b", switched.CurrentWeapon?.Id);
        Assert.Equal("w-a", switched.ReserveWeapon?.Id);
        Assert.Equal(
            ["w-a", "w-b"],
            session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).RevealedWeaponIds);
    }


    [Fact]
    public void Weapon_individual_profile_is_the_compiled_combat_profile_not_the_shared_template()
    {
        var template = Blade("w-profile", 4);
        var profile = WeaponInstanceProfile.FromDefinition(template) with
        {
            Name = "Forged individual",
            Range = 7,
            TickModifier = -3,
        };
        var composition = WeaponComposition.Of(
            WeaponComposition.Slot(new WeaponInstanceId("weapon:profile"), template, 1, profile),
            null);
        using var session = AuthorityFixtures.CreateSession(Setup(composition));
        AuthorityFixtures.BindBoth(session);

        var current = Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!).CurrentWeapon;
        Assert.NotNull(current);
        Assert.Equal(7, current.Range);
        Assert.Equal(-3, current.TickModifier);
        Assert.Equal(4, current.BaseDamage);
        Assert.Equal(2, template.Range);
        Assert.Equal(0, template.TickModifier);
    }

    [Fact]
    public void Weapon_instance_profile_collections_are_frozen_and_read_only()
    {
        var template = Blade("w-frozen-profile", 4);
        var panel = new List<WeaponDamageComponent>
        {
            new(DamageChannel.Strike, 4),
        };
        var multipliers = new List<int> { 8_000 };
        var supplied = new WeaponInstanceProfile(
            "Frozen profile", 1, 2, WeaponTargetMode.Single, 0, panel,
            WeaponAttackKind.Physical, 500, 0, multipliers);
        var weapon = new WeaponInstance(
            new WeaponInstanceId("weapon:frozen-profile"),
            template,
            new SkillInstallationRegistry(),
            supplied);

        // The source collections are detached at validation time.
        panel[0] = new WeaponDamageComponent(DamageChannel.Strike, 99);
        multipliers[0] = 99_000;
        Assert.Equal(4, Assert.Single(weapon.Profile.DamagePanel).Amount);
        Assert.Equal(8_000, Assert.Single(weapon.Profile.SegmentMultipliersBasisPoints!));

        // The detached collections are also read-only when exposed by the profile.
        Assert.IsNotType<WeaponDamageComponent[]>(weapon.Profile.DamagePanel);
        Assert.IsNotType<int[]>(weapon.Profile.SegmentMultipliersBasisPoints);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<WeaponDamageComponent>)weapon.Profile.DamagePanel)[0] = new(DamageChannel.Strike, 7));
        Assert.Throws<NotSupportedException>(() =>
            ((IList<int>)weapon.Profile.SegmentMultipliersBasisPoints!)[0] = 7_000);
    }

    [Fact]
    public void Empty_weapon_composition_compiles_to_unarmed_and_survives_draft_rebuild()
    {
        using var session = AuthorityFixtures.CreateSession(Setup(WeaponComposition.Empty));
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);

        var own = Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!);
        Assert.Null(own.CurrentWeaponInstanceId);
        Assert.Null(own.ReserveWeaponInstanceId);
        Assert.Null(own.CurrentWeapon);

        // Rebuilding confirmed state recompiles the same pure setup into fresh individuals.
        var draft = session.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(draft);
        Assert.Null(Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!).CurrentWeaponInstanceId);
    }

    [Fact]
    public void Recompiling_the_same_setup_never_reuses_skill_installation_state()
    {
        var skill = new SkillInstance(
            new SkillInstanceId("character:c1/skill:axe"),
            AuthorityFixtures.TestSkillId,
            SkillKind.Weapon,
            []);
        var composition = WeaponComposition.Of(
            WeaponComposition.Slot(new WeaponInstanceId("weapon:a"), Blade("w-a", 2), 1),
            null);
        var setup = Setup(composition, new SkillLibrary([skill])) with
        {
            Units =
            [
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 10, maxHp: 10) with
                {
                    Weapons = composition,
                    CharacterSkillInstanceIds = [],
                    CurrentWeaponSkillInstanceIds = [skill.Id],
                    ReserveWeaponSkillInstanceIds = [],
                },
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 100, maxHp: 10) with
                {
                    Weapons = WeaponComposition.Empty,
                    CharacterSkillInstanceIds = [],
                    CurrentWeaponSkillInstanceIds = [],
                    ReserveWeaponSkillInstanceIds = [],
                },
            ],
        };
        using var session = AuthorityFixtures.CreateSession(setup);
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);

        var draft = session.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(draft);
        var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Equal("weapon:a", own.CurrentWeaponInstanceId);
        Assert.Contains(skill.Id.Value, own.CurrentWeaponSkillSlots.Select(slot => slot.InstalledSkillId));
    }
}

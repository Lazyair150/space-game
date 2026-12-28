using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Environment concept: visibility. Authority compiles the injected visibility concept into
/// the kernel and projects its reveal state: unrevealed weapon identities are absent from the
/// public snapshot and from non-owner event payloads, while the owning player always sees its
/// own equipment.
/// </summary>
public sealed class VisibilityAuthorityTests
{
    private static AuthoritySession CreateSession(VisibilityDefinition visibility, int p1BaseTick = 100)
    {
        var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 31,
            Units =
            [
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: p1BaseTick, maxHp: 10),
            ],
            Visibility = visibility,
            Skills = new Dictionary<string, SkillDefinition>
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
        });
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    private static void ReachPendingPlayer0(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session);
        for (var i = 0; i < 20; i++)
        {
            var pending = session.GetView(ViewerScope.Spectator).Battle.PendingUnitId;
            if (pending == 1)
            {
                return;
            }

            Assert.Null(pending);
            AuthorityFixtures.Advance(session);
        }

        Assert.Fail("Player0 never became the pending actor.");
    }

    private static void Submit(AuthoritySession session, params ActionPlanStep[] steps)
    {
        var ack = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, steps));
        Assert.True(ack.Accepted, ack.Reject?.ToString() ?? ack.ActionReject?.Code.ToString());
    }

    [Fact]
    public void Hidden_initial_weapons_do_not_leak_to_public_views_until_the_weapon_is_used()
    {
        using var session = CreateSession(new VisibilityDefinition(
            "hidden-use",
            InitialWeaponVisibility.None,
            revealOnSwitch: true,
            revealOnUse: true));

        var initial = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Null(initial.CurrentWeaponId);
        Assert.True(initial.HasHiddenReserve);
        Assert.Empty(initial.RevealedWeaponIds);

        // The owning player still sees its own complete loadout.
        var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Equal("w-p0-1-current", own.CurrentWeaponId);
        Assert.Equal("w-p0-1-reserve", own.ReserveWeaponId);
        Assert.NotNull(own.CurrentWeapon);

        ReachPendingPlayer0(session);
        var before = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Null(before.CurrentWeaponId);
        Assert.Empty(before.RevealedWeaponIds);

        Submit(session, new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 });

        var after = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Equal("w-p0-1-current", after.CurrentWeaponId);
        Assert.True(after.HasHiddenReserve);
        Assert.Equal(["w-p0-1-current"], after.RevealedWeaponIds);
        Assert.Equal(
            session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).RevealedWeaponIds,
            session.GetView(ViewerScope.Player1).Battle.Units.Single(unit => unit.UnitId == 1).RevealedWeaponIds);
    }

    [Fact]
    public void Opening_all_weapon_identities_reveals_the_reserve_without_leaking_anything_hidden()
    {
        using var session = CreateSession(new VisibilityDefinition(
            "open",
            InitialWeaponVisibility.All,
            revealOnSwitch: false,
            revealOnUse: false));

        var unit = session.GetView(ViewerScope.Spectator).Battle.Units.Single(item => item.UnitId == 1);
        Assert.Equal("w-p0-1-current", unit.CurrentWeaponId);
        Assert.False(unit.HasHiddenReserve);
        Assert.Equal(["w-p0-1-current", "w-p0-1-reserve"], unit.RevealedWeaponIds);
    }

    [Fact]
    public void Silent_switch_redacts_weapon_ids_from_non_owner_event_streams_but_not_from_the_owner()
    {
        using var session = CreateSession(new VisibilityDefinition(
            "silent-switch",
            InitialWeaponVisibility.None,
            revealOnSwitch: false,
            revealOnUse: false));
        ReachPendingPlayer0(session);

        Submit(session, new ActionPlanStep { ActionId = "prep.switch" });

        var spectator = session.GetView(ViewerScope.Spectator);
        var unit = spectator.Battle.Units.Single(item => item.UnitId == 1);
        Assert.Null(unit.CurrentWeaponId);
        Assert.True(unit.HasHiddenReserve);
        Assert.Empty(unit.RevealedWeaponIds);

        var publicSwitch = Assert.Single(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            item => item.Kind == ProjectedEventKind.WeaponSwitched && item.UnitId == 1);
        Assert.Null(publicSwitch.WeaponId);
        Assert.Null(publicSwitch.OtherWeaponId);

        var opponentSwitch = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player1, 0),
            item => item.Kind == ProjectedEventKind.WeaponSwitched && item.UnitId == 1);
        Assert.Null(opponentSwitch.WeaponId);
        Assert.Null(opponentSwitch.OtherWeaponId);

        var ownerSwitch = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player0, 0),
            item => item.Kind == ProjectedEventKind.WeaponSwitched && item.UnitId == 1);
        Assert.Equal("w-p0-1-reserve", ownerSwitch.WeaponId);
        Assert.Equal("w-p0-1-current", ownerSwitch.OtherWeaponId);

        var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(item => item.UnitId == 1);
        Assert.Equal("w-p0-1-reserve", own.CurrentWeaponId);
        Assert.Equal("w-p0-1-current", own.ReserveWeaponId);
    }

    [Fact]
    public void Default_standard_visibility_keeps_current_weapons_public_and_reveals_switched_weapons_to_everyone()
    {
        using var session = CreateSession(VisibilityDefinition.Standard);
        var initial = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Equal("w-p0-1-current", initial.CurrentWeaponId);
        Assert.True(initial.HasHiddenReserve);
        Assert.Equal(["w-p0-1-current"], initial.RevealedWeaponIds);

        ReachPendingPlayer0(session);
        Submit(session, new ActionPlanStep { ActionId = "prep.switch" });

        var after = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Equal("w-p0-1-reserve", after.CurrentWeaponId);
        Assert.False(after.HasHiddenReserve);
        Assert.Equal(["w-p0-1-current", "w-p0-1-reserve"], after.RevealedWeaponIds);

        var publicSwitch = Assert.Single(
            session.GetEventsAfter(ViewerScope.Player1, 0),
            item => item.Kind == ProjectedEventKind.WeaponSwitched && item.UnitId == 1);
        Assert.Equal("w-p0-1-reserve", publicSwitch.WeaponId);
    }
}

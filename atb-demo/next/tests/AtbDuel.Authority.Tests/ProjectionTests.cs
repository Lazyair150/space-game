using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ProjectionTests
{
    private const string P0OrderMarker = "secret-order-p0";
    private const string P0ProducerMarker = "secret-producer-p0";
    private const string P0ReserveMarker = "secret-reserve-p0";

    private static AuthoritySession CreateIsolationSession(ulong seed = 31)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(
                1,
                PlayerSide.Player0,
                3,
                baseTick: 2,
                maxHp: 10,
                reserveWeaponId: P0ReserveMarker),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.InstallOrder(session, 1, P0OrderMarker);
        AuthorityFixtures.InstallProducer(session, 1, P0ProducerMarker);
        AuthorityFixtures.InstallOrder(session, 2, "secret-order-p1");
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    [Fact]
    public void Owner_projection_exposes_public_inventory_instances_in_role_current_and_reserve_slots()
    {
        static SkillDefinition Definition(string id, SkillKind kind) => new(
            id,
            id,
            "projection-test",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            Range: 2,
            Value: 3,
            MaxTargets: 1,
            AllowSelf: false,
            Kind: kind);

        static SkillInstance Instance(string id, string definitionId, SkillKind kind) => new(
            new SkillInstanceId(id),
            definitionId,
            SkillOwnerRef.PublicLibrary("seat:p0"),
            [],
            SkillType: kind);

        var roleSkill = Instance("inventory:role", "skill:role", SkillKind.Character);
        var currentSkill = Instance("inventory:current", "skill:weapon-current", SkillKind.Weapon);
        var reserveSkill = Instance("inventory:reserve", "skill:weapon-reserve", SkillKind.Weapon);
        var inventory = new SkillLibrary([roleSkill, currentSkill, reserveSkill]);
        var unit = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10) with
        {
            CharacterSkillInstanceIds = [roleSkill.Id],
            CurrentWeaponSkillInstanceIds = [currentSkill.Id],
            ReserveWeaponSkillInstanceIds = [reserveSkill.Id],
        };
        var setup = new AuthoritySetup
        {
            Seed = 47,
            Units = [unit],
            Skills = new[]
            {
                Definition("skill:role", SkillKind.Character),
                Definition("skill:weapon-current", SkillKind.Weapon),
                Definition("skill:weapon-reserve", SkillKind.Weapon),
            }.ToDictionary(skill => skill.Id, StringComparer.Ordinal),
            SkillInventory = inventory,
        };

        using var session = AuthoritySession.Create(setup);
        var owner = Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!);
        Assert.Equal("unit:1", owner.RoleInstanceId);
        Assert.Equal("unit:1/weapon:1", owner.CurrentWeaponInstanceId);
        Assert.Equal("unit:1/weapon:2", owner.ReserveWeaponInstanceId);
        Assert.Equal(roleSkill.Id.Value, owner.CharacterSkillSlots[0].InstalledSkillId);
        Assert.Equal(currentSkill.Id.Value, owner.CurrentWeaponSkillSlots[0].InstalledSkillId);
        Assert.Equal(reserveSkill.Id.Value, owner.ReserveWeaponSkillSlots[0].InstalledSkillId);
        Assert.All(owner.CurrentWeaponSkillSlots.Skip(1), slot => Assert.Null(slot.InstalledSkillId));
        Assert.All(owner.ReserveWeaponSkillSlots.Skip(1), slot => Assert.Null(slot.InstalledSkillId));
        Assert.Equal(roleSkill.Id.Value, Assert.Single(owner.CharacterSkills).Id);
        Assert.Equal(currentSkill.Id.Value, Assert.Single(owner.CurrentWeaponSkills).Id);
        Assert.Equal(reserveSkill.Id.Value, Assert.Single(owner.ReserveWeaponSkills).Id);
        Assert.Equal("Character", owner.CharacterSkills[0].Kind);
        Assert.Equal("Weapon", owner.CurrentWeaponSkills[0].Kind);
        Assert.Null(session.GetView(ViewerScope.Spectator).OwnUnits);
    }

    [Fact]
    public void Per_viewer_projection_isolation_and_leak_scan()
    {
        using var session = CreateIsolationSession();
        AuthorityFixtures.Begin(session);
        AuthorityFixtures.Advance(session);
        AuthorityFixtures.Advance(session);
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);

        var p0 = session.GetView(ViewerScope.Player0);
        var p1 = session.GetView(ViewerScope.Player1);
        var spectator = session.GetView(ViewerScope.Spectator);

        var p0Json = AuthorityFixtures.Json(p0);
        var p1ViewJson = AuthorityFixtures.Json(p1);
        var p1EventsJson = AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Player1, 0));
        var spectatorReplayJson = AuthorityFixtures.Json(session.ExportProjectedReplay(ViewerScope.Spectator));
        var p1ReplayJson = AuthorityFixtures.Json(session.ExportProjectedReplay(ViewerScope.Player1));

        // Owner sees own domain modules/readouts/weapon slots.
        Assert.Contains(P0OrderMarker, p0Json, StringComparison.Ordinal);
        Assert.Contains(P0ProducerMarker, p0Json, StringComparison.Ordinal);
        Assert.Contains(P0ReserveMarker, p0Json, StringComparison.Ordinal);
        Assert.NotNull(p0.OwnUnits![0].Domain.Readouts);
        Assert.NotEmpty(p0.OwnUnits[0].Domain.Readouts);

        // Opponent/spectator must not see any P0 private marker or P1 private order marker.
        foreach (var hiddenForP1 in new[] { P0OrderMarker, P0ProducerMarker, P0ReserveMarker })
        {
            Assert.DoesNotContain(hiddenForP1, p1ViewJson, StringComparison.Ordinal);
            Assert.DoesNotContain(hiddenForP1, p1EventsJson, StringComparison.Ordinal);
            Assert.DoesNotContain(hiddenForP1, p1ReplayJson, StringComparison.Ordinal);
        }

        foreach (var hiddenForSpectator in new[]
                 {
                     P0OrderMarker,
                     P0ProducerMarker,
                     P0ReserveMarker,
                     "secret-order-p1",
                 })
        {
            Assert.DoesNotContain(hiddenForSpectator, spectatorReplayJson, StringComparison.Ordinal);
        }

        Assert.Null(spectator.OwnUnits);
        Assert.Equal([2], p1.OwnUnits!.Select(u => u.UnitId).ToArray());

        // Public snapshot: current weapon public, reserve hidden but its existence flagged.
        var p0Unit = spectator.Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("w-p0-1-current", p0Unit.CurrentWeaponId);
        Assert.True(p0Unit.HasHiddenReserve);
        Assert.Equal(["w-p0-1-current"], p0Unit.RevealedWeaponIds);

        // P1 has no P0 assembly events (hidden config), and its stream is contiguous.
        var p1Events = session.GetEventsAfter(ViewerScope.Player1, 0);
        Assert.DoesNotContain(p1Events, e => e.Kind == ProjectedEventKind.AssemblyChanged && e.UnitId == 1);
        Assert.Equal(
            Enumerable.Range(1, p1Events.Count).Select(i => (long)i).ToArray(),
            p1Events.Select(e => e.Sequence).ToArray());
        var spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Equal(
            Enumerable.Range(1, spectatorEvents.Count).Select(i => (long)i).ToArray(),
            spectatorEvents.Select(e => e.Sequence).ToArray());
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Player0, 0),
            e => e.Kind == ProjectedEventKind.AssemblyChanged);

        // Rejections carry only stable codes: scan acknowledgement JSON for hidden markers.
        var rejected = session.SubmitIntent(
            PlayerSide.Player1,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player1,
                [new ActionPlanStep { ActionId = "combat.order", OptionId = 999, OptionVersion = "bogus" }]));
        Assert.False(rejected.Accepted);
        Assert.Equal(AuthorityRejectCode.NotYourTurn, rejected.Reject);
        var p0TurnRejected = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "combat.order", OptionId = 999, OptionVersion = "bogus" }]));
        Assert.False(p0TurnRejected.Accepted);
        // No installed order source is registered, so even a forged order option is rejected
        // as unavailable before the content port is consulted.
        Assert.Equal(ActionRejectCode.OrderUnavailable, p0TurnRejected.ActionReject!.Code);
        var rejectJson = AuthorityFixtures.Json(p0TurnRejected);
        Assert.DoesNotContain(P0OrderMarker, rejectJson, StringComparison.Ordinal);
        Assert.DoesNotContain(P0ProducerMarker, rejectJson, StringComparison.Ordinal);
        Assert.DoesNotContain(P0ReserveMarker, rejectJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Hidden_configuration_is_indistinguishable_to_other_viewers()
    {
        AuthoritySession CreateWithHiddenConfig(bool variantA)
        {
            var session = AuthorityFixtures.NewSession(
                seed: 37,
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
            if (variantA)
            {
                AuthorityFixtures.InstallOrder(session, 1, "hidden-A-order");
            }
            else
            {
                AuthorityFixtures.InstallOrder(session, 1, "hidden-B-order-1");
                AuthorityFixtures.InstallProducer(session, 1, "hidden-B-producer");
                AuthorityFixtures.InstallWorkbench(session, 1, "hidden-B-workbench");
            }

            AuthorityFixtures.BindBoth(session);
            return session;
        }

        using var variantA = CreateWithHiddenConfig(true);
        using var variantB = CreateWithHiddenConfig(false);

        foreach (var session in new[] { variantA, variantB })
        {
            AuthorityFixtures.Begin(session);
            AuthorityFixtures.Advance(session);
            AuthorityFixtures.Advance(session);
        }

        // Public timeline and all non-owner views must be byte-identical despite different
        // hidden configuration sizes/kinds; public revision ignores hidden-only commits.
        Assert.Equal(variantA.Revision, variantB.Revision);
        Assert.Equal(
            AuthorityFixtures.Json(variantA.GetView(ViewerScope.Player1)),
            AuthorityFixtures.Json(variantB.GetView(ViewerScope.Player1)));
        Assert.Equal(
            AuthorityFixtures.Json(variantA.GetEventsAfter(ViewerScope.Player1, 0)),
            AuthorityFixtures.Json(variantB.GetEventsAfter(ViewerScope.Player1, 0)));
        Assert.Equal(
            AuthorityFixtures.Json(variantA.ExportProjectedReplay(ViewerScope.Spectator)),
            AuthorityFixtures.Json(variantB.ExportProjectedReplay(ViewerScope.Spectator)));

        // The owner can distinguish its own configuration.
        Assert.NotEqual(
            AuthorityFixtures.Json(variantA.GetView(ViewerScope.Player0)),
            AuthorityFixtures.Json(variantB.GetView(ViewerScope.Player0)));
    }

    [Fact]
    public void Reveal_is_monotonic_and_irreversible()
    {
        using var session = AuthorityFixtures.NewSession(
            seed: 41,
            AuthorityFixtures.Unit(
                1,
                PlayerSide.Player0,
                3,
                baseTick: 2,
                maxHp: 10,
                currentWeaponId: "public-current-p0",
                reserveWeaponId: P0ReserveMarker),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);
        AuthorityFixtures.Advance(session);
        AuthorityFixtures.Advance(session);
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);

        var beforeP1 = AuthorityFixtures.Json(session.GetView(ViewerScope.Player1));
        var beforeSpectatorEvents = AuthorityFixtures.Json(session.GetEventsAfter(ViewerScope.Spectator, 0));
        Assert.DoesNotContain(P0ReserveMarker, beforeP1, StringComparison.Ordinal);
        Assert.DoesNotContain(P0ReserveMarker, beforeSpectatorEvents, StringComparison.Ordinal);
        Assert.True(session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).HasHiddenReserve);

        var switchAck = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "prep.switch" }]));
        Assert.True(switchAck.Accepted, $"{switchAck.Reject}/{switchAck.ActionReject?.Code}");

        var after = session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal(P0ReserveMarker, after.CurrentWeaponId);
        Assert.False(after.HasHiddenReserve);
        Assert.Equal(
            new[] { "public-current-p0", P0ReserveMarker }.OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            after.RevealedWeaponIds.ToArray());

        var revealedEvent = session.GetEventsAfter(ViewerScope.Player1, 0)
            .Last(e => e.Kind == ProjectedEventKind.WeaponSwitched);
        Assert.Equal(P0ReserveMarker, revealedEvent.WeaponId);
        Assert.Null(revealedEvent.OtherWeaponId);
        var ownerEvent = session.GetEventsAfter(ViewerScope.Player0, 0)
            .Last(e => e.Kind == ProjectedEventKind.WeaponSwitched);
        Assert.Equal("public-current-p0", ownerEvent.OtherWeaponId);

        // Drive to the next P0 turn and switch back: the revealed weapon id must stay revealed.
        // P1 acts first on tick 5.
        for (var i = 0; i < 6 && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; i++)
        {
            AuthorityFixtures.Advance(session);
        }

        Assert.Equal(2, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
        var passAck = session.SubmitIntent(
            PlayerSide.Player1,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player1, []));
        Assert.True(passAck.Accepted);

        for (var i = 0; i < 8 && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId != 1; i++)
        {
            if (session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null)
            {
                AuthorityFixtures.Advance(session);
            }
            else
            {
                break;
            }
        }

        if (session.GetView(ViewerScope.Spectator).Battle.PendingUnitId == 1)
        {
            var switchBack = session.SubmitIntent(
                PlayerSide.Player0,
                AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "prep.switch" }]));
            Assert.True(switchBack.Accepted, $"{switchBack.Reject}/{switchBack.ActionReject?.Code}");
            var finalUnit = session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
            Assert.Equal("public-current-p0", finalUnit.CurrentWeaponId);
            Assert.Contains(P0ReserveMarker, finalUnit.RevealedWeaponIds);
            Assert.False(finalUnit.HasHiddenReserve);
        }

        var finalReplay = AuthorityFixtures.Json(session.ExportProjectedReplay(ViewerScope.Spectator));
        Assert.Contains(P0ReserveMarker, finalReplay, StringComparison.Ordinal);
    }

    [Fact]
    public void Projected_replay_matches_live_projection_for_every_viewer()
    {
        using var session = CreateIsolationSession(seed: 43);
        AuthorityFixtures.Begin(session);
        AuthorityFixtures.Advance(session);
        AuthorityFixtures.Advance(session);
        var switchAck = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "prep.switch" }]));
        Assert.True(switchAck.Accepted, $"{switchAck.Reject}/{switchAck.ActionReject?.Code}");

        foreach (var viewer in new[] { ViewerScope.Player0, ViewerScope.Player1, ViewerScope.Spectator })
        {
            var replay = session.ExportProjectedReplay(viewer);
            Assert.Equal(AtbDuelApi.Version, replay.ApiVersion);
            Assert.Equal(viewer, replay.Viewer);
            Assert.Equal(AuthoritySessionStatus.Setup, replay.InitialView.Status);
            Assert.Equal(0, replay.InitialView.Battle.Revision);
            Assert.Equal(
                AuthorityFixtures.Json(session.GetEventsAfter(viewer, 0)),
                AuthorityFixtures.Json(replay.Events));
            Assert.Equal(
                AuthorityFixtures.Json(session.GetView(viewer)),
                AuthorityFixtures.Json(replay.FinalView));
        }

        // Owner replay carries owner details; opponent/spectator replays never do.
        Assert.Contains(P0OrderMarker, AuthorityFixtures.Json(session.ExportProjectedReplay(ViewerScope.Player0)), StringComparison.Ordinal);
        var p1Replay = AuthorityFixtures.Json(session.ExportProjectedReplay(ViewerScope.Player1));
        Assert.DoesNotContain(P0OrderMarker, p1Replay, StringComparison.Ordinal);
        Assert.DoesNotContain(P0ProducerMarker, p1Replay, StringComparison.Ordinal);
        // prep.switch revealed the promoted reserve weapon to everyone (public fact).
        Assert.Contains(P0ReserveMarker, p1Replay, StringComparison.Ordinal);
    }
}

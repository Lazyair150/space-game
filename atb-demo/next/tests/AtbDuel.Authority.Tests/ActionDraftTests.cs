using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ActionDraftTests
{
    private static AuthoritySession Duel(ulong seed = 7)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    /// <summary>Drives deterministically from setup to the first Player0 pending turn.</summary>
    private static void ReachPendingPlayer0(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "start");
        for (var i = 0; i < 10; i++)
        {
            var pending = session.GetView(ViewerScope.Spectator).Battle.PendingUnitId;
            if (pending == 1)
            {
                return;
            }

            Assert.Null(pending);
            var ack = session.SubmitIntent(
                PlayerSide.Player0,
                AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: $"advance-{i}"));
            Assert.True(ack.Accepted, ack.Reject?.ToString());
        }

        Assert.Fail("Player0 never became the pending actor.");
    }

    private static string PublicSnapshot(AuthoritySession session)
        => AuthorityFixtures.Json(new
        {
            revision = session.Revision,
            status = session.Status,
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            p0Events = session.GetEventsAfter(ViewerScope.Player0, 0),
            p1Events = session.GetEventsAfter(ViewerScope.Player1, 0),
            spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });

    private static readonly ActionPlanStep Attack = new() { ActionId = "combat.attack", TargetUnitId = 2 };
    private static readonly ActionPlanStep SwitchWeapon = new() { ActionId = "prep.switch" };

    [Fact]
    public void Draft_is_private_until_confirm_and_then_equals_the_same_direct_plan()
    {
        using var session = Duel();
        using var reference = Duel();
        ReachPendingPlayer0(session);
        ReachPendingPlayer0(reference);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        Assert.NotNull(opened.Draft);
        var draft = opened.Draft!;
        Assert.Equal(PlayerSide.Player0, draft.Owner);
        Assert.Equal(session.Revision, draft.BaseRevision);
        Assert.Equal(0, draft.Depth);
        Assert.Empty(draft.Steps);
        Assert.Equal(1, draft.View.Battle.PendingUnitId);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, "other"));
        Assert.Equal(draft.DraftId, session.OpenActionDraft(PlayerSide.Player0).Draft!.DraftId);

        var confirmedPrefix = PublicSnapshot(session);
        var baselineRevision = session.Revision;
        var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draft.DraftId, Attack);
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        Assert.NotNull(appended.Draft);
        var branched = appended.Draft!;
        Assert.Equal(1, branched.Depth);
        Assert.Equal(Attack.ActionId, Assert.Single(branched.Steps).ActionId);
        Assert.Equal(Attack.TargetUnitId, Assert.Single(branched.Steps).TargetUnitId);
        Assert.Equal(8, branched.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.True(branched.View.Battle.Units.Single(u => u.UnitId == 1).Acted);
        Assert.Equal(baselineRevision, session.Revision);
        Assert.Equal(confirmedPrefix, PublicSnapshot(session));

        var confirm = session.ConfirmActionDraft(PlayerSide.Player0, draft.DraftId, "confirm-plan");
        Assert.True(confirm.Accepted, confirm.Reject?.ToString() ?? confirm.ActionReject?.Code.ToString());
        Assert.Equal("confirm-plan", confirm.IntentId);
        Assert.Equal(baselineRevision + 1, session.Revision);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draft.DraftId));
        Assert.Equal(8, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1 && e.TargetUnitId == 2 && e.Amount == 2);

        var direct = reference.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(
                reference,
                PlayerSide.Player0,
                IntentKind.SubmitPlan,
                id: "confirm-plan",
                plan: new ActionPlan { Steps = [Attack] }));
        Assert.True(direct.Accepted, direct.Reject?.ToString() ?? direct.ActionReject?.Code.ToString());
        Assert.Equal(PublicSnapshot(reference), PublicSnapshot(session));
    }

    [Fact]
    public void Action_candidates_expose_adjacent_empty_position_as_a_real_move_target()
    {
        using var session = Duel();
        ReachPendingPlayer0(session);

        var candidates = session.GetActionCandidates(PlayerSide.Player0)
            .Where(candidate => candidate.ActionId == "prep.swap")
            .ToArray();

        var move = Assert.Single(candidates, candidate => candidate.TargetPositionId == "P0-2");
        Assert.Null(move.TargetUnitId);
        Assert.Equal("P0-2", move.TargetPositionId);
        Assert.Equal(3, session.GetView(ViewerScope.Player0).Battle.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Null(session.GetView(ViewerScope.Player0).Battle.Positions.Single(position => position.Id == "P0-2").OccupantUnitId);
    }

    [Fact]
    public void Action_candidates_expose_adjacent_occupied_ally_position_as_a_swap_target()
    {
        using var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
            AuthorityFixtures.Unit(2, PlayerSide.Player0, 2, baseTick: 10, maxHp: 10),
            AuthorityFixtures.Unit(3, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.BindBoth(session);
        ReachPendingPlayer0(session);

        var candidates = session.GetActionCandidates(PlayerSide.Player0)
            .Where(candidate => candidate.ActionId == "prep.swap")
            .ToArray();

        var swap = Assert.Single(candidates, candidate => candidate.TargetPositionId == "P0-2");
        Assert.Equal(2, swap.TargetUnitId);
        Assert.Equal(3, session.GetView(ViewerScope.Player0).Battle.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Equal(2, session.GetView(ViewerScope.Player0).Battle.Positions.Single(position => position.Id == "P0-2").OccupantUnitId);
    }

    [Fact]
    public void Draft_previews_and_confirms_move_to_an_adjacent_empty_position()
    {
        using var session = Duel();
        ReachPendingPlayer0(session);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draftId = opened.Draft!.DraftId;
        var beforeRevision = session.Revision;
        var move = new ActionPlanStep
        {
            ActionId = "prep.swap",
            TargetPositionId = "P0-2",
        };

        var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, move);
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
        var branch = appended.Draft!;
        Assert.Equal("P0-2", Assert.Single(branch.Steps).TargetPositionId);
        Assert.Equal(2, branch.View.Battle.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Equal(1, branch.View.Battle.Positions.Single(position => position.Id == "P0-2").OccupantUnitId);
        Assert.Null(branch.View.Battle.Positions.Single(position => position.Id == "P0-3").OccupantUnitId);

        // Draft preview is isolated from confirmed state until the explicit confirm.
        Assert.Equal(beforeRevision, session.Revision);
        Assert.Equal(3, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Null(session.GetView(ViewerScope.Spectator).Battle.Positions.Single(position => position.Id == "P0-2").OccupantUnitId);

        var confirmed = session.ConfirmActionDraft(PlayerSide.Player0, draftId, "confirm-empty-position-move");
        Assert.True(confirmed.Accepted, confirmed.Reject?.ToString() ?? confirmed.ActionReject?.Code.ToString());
        var final = session.GetView(ViewerScope.Spectator).Battle;
        Assert.Equal(2, final.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Equal(1, final.Positions.Single(position => position.Id == "P0-2").OccupantUnitId);
        Assert.Null(final.Positions.Single(position => position.Id == "P0-3").OccupantUnitId);
        Assert.Contains(session.GetEventsAfter(ViewerScope.Spectator, 0),
            item => item.Kind == ProjectedEventKind.UnitMoved && item.UnitId == 1 && item.Detail == "P0-2");
    }

    [Fact]
    public void Draft_previews_and_confirms_swap_with_an_adjacent_ally_without_changing_character_state()
    {
        using var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
            AuthorityFixtures.Unit(2, PlayerSide.Player0, 2, baseTick: 10, maxHp: 12),
            AuthorityFixtures.Unit(3, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.BindBoth(session);
        ReachPendingPlayer0(session);

        var before = session.GetView(ViewerScope.Player0);
        var actorBefore = before.OwnUnits!.Single(unit => unit.UnitId == 1);
        var allyBefore = before.OwnUnits!.Single(unit => unit.UnitId == 2);
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draftId = opened.Draft!.DraftId;
        var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, new ActionPlanStep
        {
            ActionId = "prep.swap",
            TargetUnitId = 2,
            TargetPositionId = "P0-2",
        });
        Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());

        var preview = appended.Draft!.View;
        Assert.Equal(2, preview.Battle.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Equal(3, preview.Battle.Units.Single(unit => unit.UnitId == 2).Cell);
        Assert.Equal(actorBefore.CurrentWeaponId, preview.OwnUnits!.Single(unit => unit.UnitId == 1).CurrentWeaponId);
        Assert.Equal(allyBefore.CurrentWeaponId, preview.OwnUnits!.Single(unit => unit.UnitId == 2).CurrentWeaponId);
        Assert.Equal(10, preview.Battle.Units.Single(unit => unit.UnitId == 1).Hp);
        Assert.Equal(12, preview.Battle.Units.Single(unit => unit.UnitId == 2).Hp);

        Assert.Equal(3, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).Cell);
        var confirmed = session.ConfirmActionDraft(PlayerSide.Player0, draftId, "confirm-adjacent-ally-swap");
        Assert.True(confirmed.Accepted, confirmed.Reject?.ToString() ?? confirmed.ActionReject?.Code.ToString());
        var final = session.GetView(ViewerScope.Spectator).Battle;
        Assert.Equal(2, final.Units.Single(unit => unit.UnitId == 1).Cell);
        Assert.Equal(3, final.Units.Single(unit => unit.UnitId == 2).Cell);
        Assert.Contains(session.GetEventsAfter(ViewerScope.Spectator, 0), item =>
            item.Kind == ProjectedEventKind.UnitsSwapped && item.UnitId == 1 && item.TargetUnitId == 2);
    }

    [Fact]
    public void Draft_executes_real_kernel_steps_and_rollback_rechooses_the_extended_plan()
    {
        using var session = Duel();
        using var reference = Duel();
        ReachPendingPlayer0(session);
        ReachPendingPlayer0(reference);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.NotNull(opened.Draft);
        var draftId = opened.Draft!.DraftId;

        var switched = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, SwitchWeapon);
        Assert.True(switched.Accepted, switched.ActionReject?.Code.ToString() ?? switched.Reject?.ToString());
        Assert.Equal(1, switched.Draft!.Depth);
        var ownerAfterSwitch = switched.Draft.View.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal("w-p0-1-reserve", ownerAfterSwitch.CurrentWeaponId);
        Assert.Equal("w-p0-1-current", ownerAfterSwitch.ReserveWeaponId);
        Assert.Equal(10, switched.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal("w-p0-1-current", session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId);
        Assert.Equal(10, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);

        var extended = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack);
        Assert.True(extended.Accepted, extended.ActionReject?.Code.ToString() ?? extended.Reject?.ToString());
        Assert.Equal(2, extended.Draft!.Depth);
        Assert.Equal(new[] { "prep.switch", "combat.attack" }, extended.Draft.Steps.Select(s => s.ActionId).ToArray());
        Assert.Equal(7, extended.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(10, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);

        var rolledBack = session.RollbackActionDraft(PlayerSide.Player0, draftId, 1);
        Assert.True(rolledBack.Accepted, rolledBack.ActionReject?.Code.ToString() ?? rolledBack.Reject?.ToString());
        Assert.Equal(1, rolledBack.Draft!.Depth);
        Assert.Equal("prep.switch", Assert.Single(rolledBack.Draft.Steps).ActionId);
        Assert.Equal("w-p0-1-reserve", rolledBack.Draft.View.OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId);
        Assert.Equal(10, rolledBack.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var rechoosing = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack);
        Assert.True(rechoosing.Accepted, rechoosing.ActionReject?.Code.ToString() ?? rechoosing.Reject?.ToString());
        Assert.Equal(2, rechoosing.Draft!.Depth);
        Assert.Equal(7, rechoosing.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var confirm = session.ConfirmActionDraft(PlayerSide.Player0, draftId, "confirm-branch");
        Assert.True(confirm.Accepted, confirm.Reject?.ToString() ?? confirm.ActionReject?.Code.ToString());
        var final = session.GetView(ViewerScope.Spectator).Battle;
        Assert.Equal(7, final.Units.Single(u => u.UnitId == 2).Hp);
        Assert.True(final.Units.Single(u => u.UnitId == 1).Acted);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.WeaponSwitched && e.UnitId == 1);
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1 && e.TargetUnitId == 2 && e.Amount == 3);

        var direct = reference.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(
                reference,
                PlayerSide.Player0,
                IntentKind.SubmitPlan,
                id: "confirm-branch",
                plan: new ActionPlan { Steps = [SwitchWeapon, Attack] }));
        Assert.True(direct.Accepted, direct.Reject?.ToString() ?? direct.ActionReject?.Code.ToString());
        Assert.Equal(PublicSnapshot(reference), PublicSnapshot(session));
    }

    [Fact]
    public void Rejected_steps_and_bad_depths_leave_the_draft_at_its_previous_frame()
    {
        using var session = Duel();
        ReachPendingPlayer0(session);
        var draftId = session.OpenActionDraft(PlayerSide.Player0).Draft!.DraftId;

        var notFound = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 });
        Assert.False(notFound.Accepted);
        Assert.Null(notFound.Reject);
        Assert.NotNull(notFound.ActionReject);
        var ruleReject = notFound.ActionReject!;
        Assert.Equal(ActionRejectCode.TargetNotFound, ruleReject.Code);
        Assert.Equal(0, ruleReject.StepIndex);
        Assert.Equal(0, notFound.Draft!.Depth);
        Assert.Empty(notFound.Draft.Steps);
        Assert.Equal(10, notFound.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var malformed = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = " " });
        Assert.False(malformed.Accepted);
        Assert.Equal(ActionDraftRejectCode.MalformedStep, malformed.Reject);
        Assert.Equal(0, malformed.Draft!.Depth);

        var first = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack);
        Assert.True(first.Accepted);
        Assert.Equal(8, first.Draft!.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var secondAttack = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack);
        Assert.False(secondAttack.Accepted);
        Assert.Null(secondAttack.Reject);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, secondAttack.ActionReject!.Code);
        Assert.Equal(1, secondAttack.ActionReject.StepIndex);
        Assert.Equal(1, secondAttack.Draft!.Depth);
        Assert.Equal(8, secondAttack.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        foreach (var depth in new[] { -1, 2 })
        {
            var invalid = session.RollbackActionDraft(PlayerSide.Player0, draftId, depth);
            Assert.False(invalid.Accepted);
            Assert.Equal(ActionDraftRejectCode.InvalidDepth, invalid.Reject);
            Assert.Equal(1, invalid.Draft!.Depth);
            Assert.Equal(8, invalid.Draft.View.Battle.Units.Single(u => u.UnitId == 2).Hp);
        }

        var cancel = session.CancelActionDraft(PlayerSide.Player0, draftId);
        Assert.True(cancel.Accepted);
        Assert.Null(cancel.Draft);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draftId));
        Assert.Equal(10, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);
    }

    [Fact]
    public void Draft_is_owner_bound_invalidated_by_public_changes_and_survives_a_stale_confirm()
    {
        using var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        session.BindController(PlayerSide.Player0, new LocalHumanController());
        Assert.Equal(ActionDraftRejectCode.SessionNotActive, session.OpenActionDraft(PlayerSide.Player0).Reject);

        AuthorityFixtures.Begin(session, "start");
        Assert.Equal(ActionDraftRejectCode.NoPendingActor, session.OpenActionDraft(PlayerSide.Player0).Reject);
        ReachPendingPlayer0AfterBegin(session);

        Assert.Equal(ActionDraftRejectCode.SeatNotBound, session.OpenActionDraft(PlayerSide.Player1).Reject);
        session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));
        Assert.Equal(ActionDraftRejectCode.NotYourTurn, session.OpenActionDraft(PlayerSide.Player1).Reject);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var draftId = opened.Draft!.DraftId;
        Assert.Equal(draftId, session.OpenActionDraft(PlayerSide.Player0).Draft!.DraftId);

        Assert.Null(session.GetActionDraftView(PlayerSide.Player1, draftId));
        Assert.Equal(ActionDraftRejectCode.DraftNotOwned, session.TryAppendActionDraftStep(PlayerSide.Player1, draftId, Attack).Reject);
        Assert.Equal(ActionDraftRejectCode.DraftNotOwned, session.RollbackActionDraft(PlayerSide.Player1, draftId, 0).Reject);
        Assert.Equal(ActionDraftRejectCode.DraftNotOwned, session.CancelActionDraft(PlayerSide.Player1, draftId).Reject);
        var foreignConfirm = Assert.Throws<InvalidOperationException>(
            () => session.ConfirmActionDraft(PlayerSide.Player1, draftId));
        Assert.Contains("DraftNotOwned", foreignConfirm.Message, StringComparison.Ordinal);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, "unknown"));
        Assert.Equal(ActionDraftRejectCode.DraftNotOpen, session.TryAppendActionDraftStep(PlayerSide.Player0, "unknown", Attack).Reject);

        Assert.True(session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack).Accepted);
        session.Pause();
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, draftId));
        Assert.Equal(ActionDraftRejectCode.DraftNotOpen, session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack).Reject);
        session.Resume();
        Assert.Equal(ActionDraftRejectCode.DraftNotOpen, session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, Attack).Reject);
        Assert.Equal(10, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);

        Assert.NotNull(session.OpenActionDraft(PlayerSide.Player0).Draft);
        var publicDraft = session.OpenActionDraft(PlayerSide.Player0).Draft!;
        var publicDraftId = publicDraft.DraftId;
        Assert.True(session.TryAppendActionDraftStep(PlayerSide.Player0, publicDraftId, Attack).Accepted);
        // ADR-0028 D1: configuration is locked after BeginBattle. The rejected creation is not
        // a public change, so it must not silently invalidate the owner's working draft.
        Assert.Throws<InvalidOperationException>(
            () => session.CreateProducer(1, AuthorityFixtures.ProducerDef("draft-invalidation-producer")));
        Assert.NotNull(session.GetActionDraftView(PlayerSide.Player0, publicDraftId));

        var canceledId = session.OpenActionDraft(PlayerSide.Player0).Draft!.DraftId;
        Assert.True(session.CancelActionDraft(PlayerSide.Player0, canceledId).Accepted);
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, canceledId));

        var staleId = session.OpenActionDraft(PlayerSide.Player0).Draft!.DraftId;
        Assert.True(session.TryAppendActionDraftStep(PlayerSide.Player0, staleId, Attack).Accepted);
        var beforeStale = PublicSnapshot(session);
        var stale = session.ConfirmActionDraft(
            PlayerSide.Player0,
            staleId,
            intentId: "stale-confirm",
            expectedRevision: session.Revision - 1);
        Assert.False(stale.Accepted);
        Assert.Equal(AuthorityRejectCode.StaleRevision, stale.Reject);
        Assert.Equal(beforeStale, PublicSnapshot(session));
        Assert.NotNull(session.GetActionDraftView(PlayerSide.Player0, staleId));
        var stillThere = session.GetActionDraftView(PlayerSide.Player0, staleId)!;
        Assert.Equal(1, stillThere.Depth);
        Assert.Equal(8, stillThere.View.Battle.Units.Single(u => u.UnitId == 2).Hp);

        var confirmed = session.ConfirmActionDraft(PlayerSide.Player0, staleId, "confirm-after-stale");
        Assert.True(confirmed.Accepted, confirmed.Reject?.ToString() ?? confirmed.ActionReject?.Code.ToString());
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, staleId));
        Assert.Equal(8, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Null(session.OpenActionDraft(PlayerSide.Player0).Draft);
    }

    private static void ReachPendingPlayer0AfterBegin(AuthoritySession session)
    {
        for (var i = 0; i < 10; i++)
        {
            var pending = session.GetView(ViewerScope.Spectator).Battle.PendingUnitId;
            if (pending == 1)
            {
                return;
            }

            Assert.Null(pending);
            var ack = session.SubmitIntent(
                PlayerSide.Player0,
                AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: $"advance-{i}"));
            Assert.True(ack.Accepted, ack.Reject?.ToString());
        }

        Assert.Fail("Player0 never became the pending actor.");
    }
}

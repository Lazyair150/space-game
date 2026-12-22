using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class AuthorityIntentTests
{
    [Fact]
    public void Begin_battle_advances_public_revision_and_projects_round_start()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);
        Assert.Equal(AuthoritySessionStatus.Setup, session.Status);
        Assert.Equal(0, session.Revision);
        Assert.Equal(MatchPhase.Setup, session.GetView(ViewerScope.Spectator).Battle.Phase);
        Assert.Null(session.GetView(ViewerScope.Spectator).OwnUnits);

        var start = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: "start");
        var ack = session.SubmitIntent(PlayerSide.Player0, start);
        Assert.True(ack.Accepted);
        Assert.False(ack.Replayed);
        Assert.Equal(1, ack.Revision);
        Assert.Equal(AuthoritySessionStatus.Active, session.Status);
        Assert.Equal(1, session.Revision);

        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.Equal(MatchPhase.Battle, spectator.Battle.Phase);
        Assert.Equal(1, spectator.Battle.Round);
        var startEvent = Assert.Single(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.RoundStarted);
        Assert.Equal(1, startEvent.Round);
        Assert.Equal(1, startEvent.Sequence);

        var digest = session.ExportReplayDigest();
        var eventsBefore = spectator.LastEventSequence;
        var duplicate = session.SubmitIntent(PlayerSide.Player0, start);
        Assert.True(duplicate.Accepted);
        Assert.True(duplicate.Replayed);
        Assert.Equal(1, session.Revision);
        Assert.Equal(eventsBefore, session.GetView(ViewerScope.Spectator).LastEventSequence);
        Assert.Equal(digest, session.ExportReplayDigest());
    }

    [Fact]
    public void Rejections_are_structured_and_leave_state_revision_and_events_untouched()
    {
        using var session = AuthorityFixtures.NewSession();
        session.BindController(PlayerSide.Player0, new LocalHumanController());

        var wrongVersion = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: "wrong-version",
            apiVersion: "9.9.9");
        Assert.Equal(AuthorityRejectCode.VersionMismatch, session.SubmitIntent(PlayerSide.Player0, wrongVersion).Reject);

        var unboundSeat = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player1,
            IntentKind.BeginBattle,
            id: "unbound-seat");
        Assert.Equal(AuthorityRejectCode.SeatNotBound, session.SubmitIntent(PlayerSide.Player1, unboundSeat).Reject);
        session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));

        var baseline = AuthorityFixtures.Json(new
        {
            revision = session.Revision,
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            digest = session.ExportReplayDigest(),
        });

        var impersonation = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: "impersonation");
        Assert.Equal(
            AuthorityRejectCode.NotAuthorized,
            session.SubmitIntent(PlayerSide.Player1, impersonation).Reject);

        var stale = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: "stale",
            expectedRevision: -1);
        Assert.Equal(AuthorityRejectCode.StaleRevision, session.SubmitIntent(PlayerSide.Player0, stale).Reject);

        var unknown = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            (IntentKind)999,
            id: "unknown-kind");
        Assert.Equal(AuthorityRejectCode.UnknownIntent, session.SubmitIntent(PlayerSide.Player0, unknown).Reject);

        var malformed = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: "malformed",
            plan: new ActionPlan { Steps = [] });
        Assert.Equal(AuthorityRejectCode.MalformedIntent, session.SubmitIntent(PlayerSide.Player0, malformed).Reject);

        var emptyId = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: " ");
        Assert.Equal(AuthorityRejectCode.MalformedIntent, session.SubmitIntent(PlayerSide.Player0, emptyId).Reject);

        Assert.Equal(
            baseline,
            AuthorityFixtures.Json(new
            {
                revision = session.Revision,
                p0 = session.GetView(ViewerScope.Player0),
                p1 = session.GetView(ViewerScope.Player1),
                spectator = session.GetView(ViewerScope.Spectator),
                digest = session.ExportReplayDigest(),
            }));

        AuthorityFixtures.Begin(session, "start");
        var afterStart = AuthorityFixtures.Json(new
        {
            revision = session.Revision,
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });

        var secondStart = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.BeginBattle,
            id: "start-again");
        var ack = session.SubmitIntent(PlayerSide.Player0, secondStart);
        Assert.False(ack.Accepted);
        Assert.Equal(AuthorityRejectCode.AlreadyStarted, ack.Reject);
        Assert.Equal(1, ack.Revision);
        Assert.Equal(
            afterStart,
            AuthorityFixtures.Json(new
            {
                revision = session.Revision,
                spectator = session.GetView(ViewerScope.Spectator),
                events = session.GetEventsAfter(ViewerScope.Spectator, 0),
                digest = session.ExportReplayDigest(),
            }));
    }

    [Fact]
    public void Turn_and_phase_guards_enforce_the_authority_action_window()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);

        // Not in battle yet.
        var advanceBeforeStart = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick));
        Assert.Equal(AuthorityRejectCode.WrongPhase, advanceBeforeStart.Reject);

        AuthorityFixtures.Begin(session);

        var planWithoutPending = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 }]));
        Assert.Equal(AuthorityRejectCode.NoPendingActor, planWithoutPending.Reject);

        AuthorityFixtures.Advance(session);
        AuthorityFixtures.Advance(session);
        var view = session.GetView(ViewerScope.Spectator);
        Assert.Equal(1, view.Battle.PendingUnitId);
        var revision = session.Revision;

        var advanceWhilePending = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick));
        Assert.Equal(AuthorityRejectCode.ActionWindowOpen, advanceWhilePending.Reject);

        var outOfTurn = session.SubmitIntent(
            PlayerSide.Player1,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player1, [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 1 }]));
        Assert.Equal(AuthorityRejectCode.NotYourTurn, outOfTurn.Reject);

        var emptyActionId = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = " " }]));
        Assert.Equal(AuthorityRejectCode.MalformedIntent, emptyActionId.Reject);

        var illegal = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 99 }]));
        Assert.False(illegal.Accepted);
        Assert.Equal(AuthorityRejectCode.KernelRejected, illegal.Reject);
        Assert.Equal(ActionRejectCode.TargetNotFound, illegal.ActionReject!.Code);
        Assert.Equal(0, illegal.ActionReject.StepIndex);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);

        var attack = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 }]));
        Assert.True(attack.Accepted);
        Assert.Equal(revision + 1, attack.Revision);
        Assert.Equal(revision + 1, session.Revision);
        var after = session.GetView(ViewerScope.Spectator).Battle;
        Assert.Null(after.PendingUnitId);
        Assert.True(after.Units.Single(u => u.UnitId == 1).Acted);
        Assert.Equal(2, after.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Contains(
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            e => e.Kind == ProjectedEventKind.DamageDealt
                 && e.UnitId == 1
                 && e.TargetUnitId == 2
                 && e.Amount == 2
                 && e.BeforeHp == 4
                 && e.AfterHp == 2);

        var again = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 }]));
        Assert.Equal(AuthorityRejectCode.NoPendingActor, again.Reject);
    }

    [Fact]
    public void Processed_intent_ids_are_scoped_to_the_submitting_seat()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "seat-intent-start");
        for (var i = 0; i < 5 && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; i++)
        {
            AuthorityFixtures.Advance(session);
        }
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
        var revision = session.Revision;
        var emptyPlan = new ActionPlan { Steps = [] };

        // Seat 1 is not the pending actor, so this attempt is rejected at the current revision.
        var seat1 = session.SubmitIntent(
            PlayerSide.Player1,
            AuthorityFixtures.Intent(session, PlayerSide.Player1, IntentKind.SubmitPlan,
                id: "shared-intent", plan: emptyPlan, expectedRevision: revision));
        Assert.False(seat1.Accepted);
        Assert.Equal(AuthorityRejectCode.NotYourTurn, seat1.Reject);

        // Seat 0 reusing the same client-side id is a different command and must be processed,
        // not answered with seat 1's stored rejection.
        var seat0 = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.SubmitPlan,
                id: "shared-intent", plan: emptyPlan, expectedRevision: revision));
        Assert.True(seat0.Accepted, seat0.Reject?.ToString() ?? seat0.ActionReject?.Code.ToString());
    }

    [Fact]
    public void Idempotency_conflict_pause_resume_and_close_are_authoritative()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "start");

        var conflictingId = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.AdvanceTick,
            id: "start");
        var conflict = session.SubmitIntent(PlayerSide.Player0, conflictingId);
        Assert.False(conflict.Accepted);
        Assert.Equal(AuthorityRejectCode.DuplicateConflict, conflict.Reject);
        Assert.Equal(1, session.Revision);

        AuthorityFixtures.Advance(session);
        Assert.Equal(2, session.Revision);

        var rejected = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.AdvanceTick,
            id: "stale-intent",
            expectedRevision: 0);
        var first = session.SubmitIntent(PlayerSide.Player0, rejected);
        Assert.Equal(AuthorityRejectCode.StaleRevision, first.Reject);
        var repeated = session.SubmitIntent(PlayerSide.Player0, rejected);
        Assert.True(repeated.Replayed);
        Assert.Equal(AuthorityRejectCode.StaleRevision, repeated.Reject);
        Assert.Equal(2, session.Revision);

        session.Pause();
        Assert.Equal(AuthoritySessionStatus.Paused, session.GetView(ViewerScope.Spectator).Status);
        var stateWhilePaused = AuthorityFixtures.Json(new
        {
            revision = session.Revision,
            view = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });
        var pausedIntent = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.AdvanceTick,
            id: "while-paused");
        var pausedAck = session.SubmitIntent(PlayerSide.Player0, pausedIntent);
        Assert.False(pausedAck.Accepted);
        Assert.Equal(AuthorityRejectCode.SessionPaused, pausedAck.Reject);
        Assert.Equal(
            stateWhilePaused,
            AuthorityFixtures.Json(new
            {
                revision = session.Revision,
                view = session.GetView(ViewerScope.Spectator),
                events = session.GetEventsAfter(ViewerScope.Spectator, 0),
                digest = session.ExportReplayDigest(),
            }));

        session.Resume();
        Assert.Equal(AuthoritySessionStatus.Active, session.GetView(ViewerScope.Spectator).Status);
        AuthorityFixtures.Advance(session);
        Assert.Equal(3, session.Revision);
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);

        session.Close();
        Assert.Equal(AuthoritySessionStatus.Closed, session.GetView(ViewerScope.Spectator).Status);
        var closedIntent = AuthorityFixtures.Intent(
            session,
            PlayerSide.Player0,
            IntentKind.AdvanceTick,
            id: "after-close");
        var closedAck = session.SubmitIntent(PlayerSide.Player0, closedIntent);
        Assert.False(closedAck.Accepted);
        Assert.Equal(AuthorityRejectCode.SessionClosed, closedAck.Reject);
        Assert.Equal(3, session.Revision);
        Assert.NotNull(session.GetView(ViewerScope.Spectator));

        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: "after-dispose")));
    }
}

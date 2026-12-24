using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class PlanPreviewTests
{
    private static PlanPreviewSnapshot Capture(AuthoritySession session)
        => new(
            session.Revision,
            session.Status,
            AuthorityFixtures.Json(new
            {
                p0 = session.GetView(ViewerScope.Player0),
                p1 = session.GetView(ViewerScope.Player1),
                spectator = session.GetView(ViewerScope.Spectator),
                p0Events = session.GetEventsAfter(ViewerScope.Player0, 0),
                p1Events = session.GetEventsAfter(ViewerScope.Player1, 0),
                spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0),
                digest = session.ExportReplayDigest(),
                draft = session.GetActionDraftView(PlayerSide.Player0, "no-draft"),
            }));

    private sealed record PlanPreviewSnapshot(long Revision, AuthoritySessionStatus Status, string Json);

    private static AuthoritySession Duel()
    {
        var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 10));
        AuthorityFixtures.BindBoth(session);
        return session;
    }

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

    private static readonly ActionPlanStep Attack = new() { ActionId = "combat.attack", TargetUnitId = 2 };

    [Fact]
    public void Preview_reports_step_lock_and_effects_without_mutating_authority()
    {
        using var session = Duel();
        ReachPendingPlayer0(session);
        var before = Capture(session);
        var hpBefore = session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp;

        var preview = session.PreviewActionPlan(
            PlayerSide.Player0,
            new ActionPlan { Steps = [Attack] });

        Assert.True(preview.Accepted);
        Assert.Null(preview.Reject);
        var step = Assert.Single(preview.Steps);
        Assert.Equal(0, step.StepIndex);
        Assert.Equal("combat.attack", step.ActionId);
        Assert.Equal(ActionLockSlot.Combat, step.LockSlot);
        Assert.Null(step.Reject);
        var effect = Assert.Single(step.Effects, e => e.Kind == PreviewEffectKind.Damage);
        Assert.Equal(2, effect.UnitId);
        Assert.Equal(1, effect.OtherUnitId);
        Assert.Equal(2, effect.Value);
        Assert.Equal(before, Capture(session));

        var ack = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [Attack]));
        Assert.True(ack.Accepted, ack.Reject?.ToString() ?? ack.ActionReject?.Code.ToString());
        var hpAfter = session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp;
        Assert.Equal(hpBefore - effect.Value!.Value, hpAfter);
    }

    [Fact]
    public void Preview_surfaces_structural_lock_rejection_before_any_effect_is_resolved()
    {
        using var session = Duel();
        ReachPendingPlayer0(session);
        var before = Capture(session);

        var preview = session.PreviewActionPlan(
            PlayerSide.Player0,
            new ActionPlan { Steps = [Attack, Attack] });

        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, preview.Reject?.Code);
        Assert.Equal(1, preview.Reject?.StepIndex);
        var step = Assert.Single(preview.Steps);
        Assert.Equal(1, step.StepIndex);
        Assert.Equal(ActionLockSlot.Combat, step.LockSlot);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, step.Reject?.Code);
        Assert.Empty(step.Effects);
        Assert.Equal(before, Capture(session));
    }

    [Fact]
    public void Preview_rejects_wrong_seat_and_non_active_session_structurally()
    {
        using var session = Duel();
        var setupPreview = session.PreviewActionPlan(
            PlayerSide.Player0,
            new ActionPlan { Steps = [Attack] });
        Assert.False(setupPreview.Accepted);
        Assert.Equal(ActionRejectCode.InvalidPhase, setupPreview.Reject?.Code);
        Assert.Empty(setupPreview.Steps);

        ReachPendingPlayer0(session);
        var wrongSeat = session.PreviewActionPlan(
            PlayerSide.Player1,
            new ActionPlan { Steps = [Attack] });
        Assert.False(wrongSeat.Accepted);
        Assert.Equal(ActionRejectCode.NotActorsTurn, wrongSeat.Reject?.Code);
        Assert.Empty(wrongSeat.Steps);
    }

}

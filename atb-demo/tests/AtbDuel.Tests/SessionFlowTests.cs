using System.Text.RegularExpressions;
using AtbDuel.Contracts;
using AtbDuel.Runtime;
using Xunit;

namespace AtbDuel.Tests;

public sealed class SessionFlowTests
{
    [Fact]
    public void CreateProducesDeterministicSetupSnapshotAndMetadata()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.CreateSession(pack, seed: 20261215);

        var snapshot = session.GetSnapshot(DuelSide.Player0);
        Assert.Equal(DuelSide.Player0, snapshot.Viewer);
        Assert.Equal("1.0.0", snapshot.ContentVersion);
        Assert.Matches(new Regex("^[0-9a-f]{64}$"), snapshot.ContentHash);
        Assert.Equal(pack.Ruleset, snapshot.Ruleset);
        Assert.Equal(DuelPhase.Setup, snapshot.Phase);
        Assert.Equal(0, snapshot.Round);
        Assert.Equal(0, snapshot.TickCount);
        Assert.Equal(0, snapshot.Revision);
        Assert.Equal(DuelWinner.None, snapshot.Winner);
        Assert.Null(snapshot.PendingUnitId);
        Assert.Empty(snapshot.Units);
        Assert.Equal(2, snapshot.Players.Count);

        foreach (var player in snapshot.Players)
        {
            Assert.Equal(6, player.Hand.Count);
            Assert.Equal(6, player.Hand.Distinct(StringComparer.Ordinal).Count());
            Assert.All(player.Hand, id => Assert.Contains(pack.Characters, character => character.Id == id));
            Assert.False(player.SetupLocked);
            Assert.Null(player.Setup);
        }

        var p0Hand = snapshot.Players.Single(player => player.Side == DuelSide.Player0).Hand;
        var p1Hand = snapshot.Players.Single(player => player.Side == DuelSide.Player1).Hand;
        Assert.Empty(p0Hand.Intersect(p1Hand, StringComparer.Ordinal));
        Assert.Empty(session.GetEvents(DuelSide.Player0));

        var replay = session.ExportReplay();
        Assert.Equal("1.0.0-preview.1", replay.ApiVersion);
        Assert.Equal("1.0.0", replay.ContentVersion);
        Assert.Equal(snapshot.ContentHash, replay.ContentHash);
        Assert.Equal(pack.Ruleset, replay.Ruleset);
        Assert.Equal(20261215UL, replay.Seed);
        Assert.Empty(replay.Commands);

        var second = SessionTestSupport.CreateSession(pack, seed: 20261215);
        Assert.Equal(
            SessionTestSupport.Serialize(snapshot),
            SessionTestSupport.Serialize(second.GetSnapshot(DuelSide.Player0)));
        Assert.Equal(snapshot.ContentHash, second.GetSnapshot(DuelSide.Player1).ContentHash);

        var versionChanged = SessionTestSupport.CreateSession(pack with { ContentVersion = "1.0.1" }, seed: 20261215);
        Assert.NotEqual(snapshot.ContentHash, versionChanged.GetSnapshot(DuelSide.Player0).ContentHash);
    }

    [Fact]
    public void InvalidContentReturnsStructuredErrorsAndCreatesNoSession()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();

        var badRuleset = pack with { Ruleset = pack.Ruleset with { CellsPerSide = 0 } };
        Assert.False(DuelSession.TryCreate(badRuleset, 7, out var session, out var errors));
        Assert.Null(session);
        Assert.Contains(errors, error =>
            error.Code == DuelErrorCode.ContentInvalidRuleset &&
            error.Path == "$.ruleset.cellsPerSide" &&
            !string.IsNullOrWhiteSpace(error.Detail));

        var duplicateCategory = pack with
        {
            Categories = pack.Categories.Concat(new[] { pack.Categories[0] }).ToArray(),
        };
        Assert.False(DuelSession.TryCreate(duplicateCategory, 7, out session, out errors));
        Assert.Null(session);
        Assert.Contains(errors, error =>
            error.Code == DuelErrorCode.ContentDuplicateId &&
            error.Path == "$.categories[6].id");

        var missingVersion = pack with { ContentVersion = " " };
        Assert.False(DuelSession.TryCreate(missingVersion, 7, out session, out errors));
        Assert.Contains(errors, error =>
            error.Code == DuelErrorCode.ContentMissingVersion && error.Path == "$.contentVersion");
    }

    [Fact]
    public void SetupSubmissionIsLockedPrivatelyAndRevealProjectsUnits()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.CreateSession(pack, seed: 20261215);

        var initial = session.GetSnapshot(DuelSide.Player0);
        var setup0 = SessionTestSupport.AutoSetup(pack, initial, DuelSide.Player0);
        var lock0 = session.SubmitSetup(DuelSide.Player0, setup0);
        SessionTestSupport.AssertSuccess(lock0);

        Assert.Equal(1, lock0.Revision);
        var locked = Assert.IsType<DuelSetupLockedEvent>(Assert.Single(lock0.Events));
        Assert.Equal(1, locked.Sequence);
        Assert.Equal(1, locked.Revision);
        Assert.Equal(DuelSide.Player0, locked.Side);

        var p0View = session.GetSnapshot(DuelSide.Player0);
        Assert.Equal(DuelPhase.Setup, p0View.Phase);
        Assert.Equal(1, p0View.Revision);
        var ownPlayer = p0View.Players.Single(player => player.Side == DuelSide.Player0);
        Assert.True(ownPlayer.SetupLocked);
        Assert.NotNull(ownPlayer.Setup);
        Assert.Equal(SessionTestSupport.Serialize(setup0), SessionTestSupport.Serialize(ownPlayer.Setup));

        var p1View = session.GetSnapshot(DuelSide.Player1);
        var opponentPlayer = p1View.Players.Single(player => player.Side == DuelSide.Player0);
        Assert.True(opponentPlayer.SetupLocked);
        Assert.Null(opponentPlayer.Setup);
        Assert.False(p1View.Players.Single(player => player.Side == DuelSide.Player1).SetupLocked);

        var duplicate = session.SubmitSetup(DuelSide.Player0, setup0);
        SessionTestSupport.AssertFailure(duplicate, DuelErrorCode.SetupAlreadySubmitted);
        Assert.Equal(1, duplicate.Revision);
        Assert.Single(session.GetEvents(DuelSide.Player0));

        var setup1 = SessionTestSupport.AutoSetup(pack, p1View, DuelSide.Player1);
        var lock1 = session.SubmitSetup(DuelSide.Player1, setup1);
        SessionTestSupport.AssertSuccess(lock1);
        Assert.Equal(2, lock1.Revision);
        Assert.Equal(2, lock1.Events.Count);

        var secondLock = Assert.IsType<DuelSetupLockedEvent>(lock1.Events[0]);
        Assert.Equal(2, secondLock.Sequence);
        Assert.Equal(DuelSide.Player1, secondLock.Side);
        var revealed = Assert.IsType<DuelMatchRevealedEvent>(lock1.Events[1]);
        Assert.Equal(3, revealed.Sequence);
        Assert.Equal(2, revealed.Revision);

        var revealedView = session.GetSnapshot(DuelSide.Player0);
        Assert.Equal(DuelPhase.Reveal, revealedView.Phase);
        Assert.Equal(6, revealedView.Units.Count);
        Assert.Null(revealedView.PendingUnitId);

        var setupUnits = setup0.Units.Concat(setup1.Units).ToDictionary(unit => unit.CharacterId);
        foreach (var unit in revealedView.Units)
        {
            var expected = setupUnits[unit.CharacterId];
            var character = pack.Characters.Single(item => item.Id == unit.CharacterId);
            Assert.Equal(expected.Cell, unit.Cell);
            Assert.Equal(character.MaxHp, unit.MaxHp);
            Assert.Equal(character.MaxHp, unit.Hp);
            Assert.False(unit.Dead);
            Assert.Equal(0, unit.Progress);
            Assert.Equal(0, unit.TickCap);
            Assert.False(unit.Acted);
            Assert.NotNull(unit.CurrentWeapon);
            Assert.Equal(expected.CurrentWeaponDefId, unit.CurrentWeapon!.DefId);
            Assert.True(unit.CurrentWeapon.Revealed);
            Assert.True(unit.HasHiddenReserve);
            if (unit.Owner == DuelSide.Player0)
            {
                Assert.NotNull(unit.ReserveWeapon);
                Assert.Equal(expected.ReserveWeaponDefId, unit.ReserveWeapon!.DefId);
                Assert.False(unit.ReserveWeapon.Revealed);
            }
            else
            {
                Assert.Null(unit.ReserveWeapon);
            }
        }

        var p1ViewAfterReveal = session.GetSnapshot(DuelSide.Player1);
        Assert.All(
            p1ViewAfterReveal.Units.Where(unit => unit.Owner == DuelSide.Player0),
            unit => Assert.Null(unit.ReserveWeapon));
        Assert.All(
            p1ViewAfterReveal.Units.Where(unit => unit.Owner == DuelSide.Player0),
            unit => Assert.True(unit.HasHiddenReserve));
        Assert.All(
            p1ViewAfterReveal.Units.Where(unit => unit.Owner == DuelSide.Player1),
            unit => Assert.NotNull(unit.ReserveWeapon));
    }

    [Fact]
    public void BeginBattleStartsRoundAndTickStopsAtPendingAction()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.CreateSession(pack, seed: 20261215);
        SessionTestSupport.AssertSuccess(
            session.SubmitSetup(
                DuelSide.Player0,
                SessionTestSupport.AutoSetup(pack, session.GetSnapshot(DuelSide.Player0), DuelSide.Player0)));
        SessionTestSupport.AssertSuccess(
            session.SubmitSetup(
                DuelSide.Player1,
                SessionTestSupport.AutoSetup(pack, session.GetSnapshot(DuelSide.Player1), DuelSide.Player1)));

        var begin = session.BeginBattle();
        SessionTestSupport.AssertSuccess(begin);
        Assert.Equal(3, begin.Revision);
        Assert.Equal(2, begin.Events.Count);
        var started = Assert.IsType<DuelBattleStartedEvent>(begin.Events[0]);
        Assert.Equal(4, started.Sequence);
        var round = Assert.IsType<DuelRoundStartedEvent>(begin.Events[1]);
        Assert.Equal(5, round.Sequence);
        Assert.Equal(1, round.Round);
        Assert.Equal(6, round.TickCaps.Count);

        var snapshot = session.GetSnapshot(DuelSide.Player0);
        Assert.Equal(DuelPhase.Battle, snapshot.Phase);
        Assert.Equal(1, snapshot.Round);
        Assert.Equal(0, snapshot.TickCount);
        Assert.Equal(3, snapshot.Revision);
        Assert.Null(snapshot.PendingUnitId);

        foreach (var cap in round.TickCaps)
        {
            var unit = snapshot.Units.Single(item => item.Id == cap.UnitId);
            var character = pack.Characters.Single(item => item.Id == unit.CharacterId);
            var weapon = pack.Weapons.Single(item => item.Id == unit.CurrentWeapon!.DefId);
            Assert.Equal(character.BaseTick + weapon.TickModifier, cap.TickCap);
            Assert.Equal(cap.TickCap, unit.TickCap);
        }

        var pendingSnapshot = SessionTestSupport.AdvanceUntilPending(session, DuelSide.Player0);
        var pendingId = pendingSnapshot.PendingUnitId!;
        Assert.Equal(1, pendingSnapshot.Round);
        Assert.True(pendingSnapshot.TickCount > 0);
        var pendingOwner = pendingSnapshot.Units.Single(unit => unit.Id == pendingId).Owner;
        var ownerSnapshot = session.GetSnapshot(pendingOwner);

        var beforeRejectRevision = ownerSnapshot.Revision;
        var beforeRejectEventCount = session.GetEvents(DuelSide.Player0).Count;
        var rejectedTick = session.AdvanceTick();
        SessionTestSupport.AssertFailure(rejectedTick, DuelErrorCode.InvalidPhase);
        Assert.Equal(beforeRejectRevision, rejectedTick.Revision);
        Assert.Equal(beforeRejectRevision, session.GetSnapshot(DuelSide.Player0).Revision);
        Assert.Equal(beforeRejectEventCount, session.GetEvents(DuelSide.Player0).Count);

        var plan = SessionTestSupport.ChooseScriptedPlan(session, pack, ownerSnapshot, pendingOwner);
        var previewBefore = SessionTestSupport.Serialize(ownerSnapshot);
        var previewEventsBefore = session.GetEvents(DuelSide.Player0).Count;
        var replayCountBefore = session.ExportReplay().Commands.Count;

        var preview = session.PreviewPlan(pendingOwner, plan);
        Assert.True(preview.Success, preview.Error?.ToString());
        Assert.Null(preview.Error);
        var previewValue = preview.Preview!;
        Assert.Equal(pendingId, previewValue.UnitId);
        Assert.Equal(plan.Order, previewValue.Order);
        Assert.All(previewValue.DeterministicEvents, evt => Assert.Null(evt.Sequence));
        Assert.Equal(previewBefore, SessionTestSupport.Serialize(session.GetSnapshot(pendingOwner)));
        Assert.Equal(beforeRejectRevision, session.GetSnapshot(DuelSide.Player0).Revision);
        Assert.Equal(previewEventsBefore, session.GetEvents(DuelSide.Player0).Count);
        Assert.Equal(replayCountBefore, session.ExportReplay().Commands.Count);

        var wrongSide = pendingOwner == DuelSide.Player0 ? DuelSide.Player1 : DuelSide.Player0;
        var wrongPreview = session.PreviewPlan(wrongSide, plan);
        Assert.False(wrongPreview.Success);
        Assert.Equal(DuelErrorCode.WrongSide, wrongPreview.Error!.Code);
        var wrongSubmit = session.SubmitPlan(wrongSide, plan);
        SessionTestSupport.AssertFailure(wrongSubmit, DuelErrorCode.WrongSide);
        Assert.Equal(beforeRejectRevision, session.GetSnapshot(DuelSide.Player0).Revision);

        var eventsBefore = session.GetEvents(DuelSide.Player0);
        var lastSequence = eventsBefore[^1].Sequence ?? 0;
        var submit = session.SubmitPlan(pendingOwner, plan);
        SessionTestSupport.AssertSuccess(submit);
        Assert.Equal(beforeRejectRevision + 1, submit.Revision);
        Assert.NotEmpty(submit.Events);
        Assert.All(submit.Events, evt =>
        {
            Assert.NotNull(evt.Sequence);
            Assert.True(evt.Sequence > lastSequence);
        });
        Assert.Equal(submit.Revision, session.GetSnapshot(DuelSide.Player0).Revision);

        var afterEvents = session.GetEvents(DuelSide.Player0, lastSequence);
        Assert.Equal(
            SessionTestSupport.Serialize(submit.Events),
            SessionTestSupport.Serialize(afterEvents));

        var replay = session.ExportReplay();
        Assert.Equal(replayCountBefore + 1, replay.Commands.Count);
        var lastCommand = Assert.IsType<DuelReplaySubmitPlanCommand>(replay.Commands[^1]);
        Assert.Equal(pendingOwner, lastCommand.Side);
        Assert.Equal(SessionTestSupport.Serialize(plan), SessionTestSupport.Serialize(lastCommand.Plan));
    }

    [Fact]
    public void MalformedCommandsReturnStructuredErrorsWithoutMutatingState()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.CreateSession(pack, seed: 20261215);

        SessionTestSupport.AssertFailure(
            session.SubmitSetup(DuelSide.Player0, null!),
            DuelErrorCode.InvalidSetup);
        SessionTestSupport.AssertFailure(
            session.SubmitSetup(DuelSide.Player0, new DuelSetupSubmission(Array.Empty<DuelSetupUnit>())),
            DuelErrorCode.InvalidSetup);
        SessionTestSupport.AssertFailure(
            session.SubmitSetup((DuelSide)2, SessionTestSupport.AutoSetup(pack, session.GetSnapshot(DuelSide.Player0), DuelSide.Player0)),
            DuelErrorCode.WrongSide);
        Assert.Equal(0, session.GetSnapshot(DuelSide.Player0).Revision);
        Assert.Empty(session.GetEvents(DuelSide.Player0));
        Assert.Empty(session.ExportReplay().Commands);

        Assert.False(session.PreviewPlan(DuelSide.Player0, new DuelActionPlan(
            DuelActionOrder.PrepFirst,
            new DuelPrepAction(DuelPrepKind.None),
            new DuelCombatAction(DuelCombatKind.None))).Success);

        var setupSession = SessionTestSupport.StartBattle(pack);
        var ownerView = SessionTestSupport.AdvanceUntilPending(setupSession, DuelSide.Player0);
        var owner = ownerView.Units.Single(unit => unit.Id == ownerView.PendingUnitId).Owner;
        var ownerSnapshot = setupSession.GetSnapshot(owner);
        var revision = ownerSnapshot.Revision;
        var eventCount = setupSession.GetEvents(DuelSide.Player0).Count;

        var nullPrep = new DuelActionPlan(
            DuelActionOrder.PrepFirst,
            null!,
            new DuelCombatAction(DuelCombatKind.None));
        var previewInvalid = setupSession.PreviewPlan(owner, nullPrep);
        Assert.False(previewInvalid.Success);
        Assert.Equal(DuelErrorCode.InvalidPlan, previewInvalid.Error!.Code);
        SessionTestSupport.AssertFailure(setupSession.SubmitPlan(owner, nullPrep), DuelErrorCode.InvalidPlan);

        var badSwap = new DuelActionPlan(
            DuelActionOrder.PrepFirst,
            new DuelPrepAction(DuelPrepKind.Swap, "missing-unit"),
            new DuelCombatAction(DuelCombatKind.None));
        var previewSwap = setupSession.PreviewPlan(owner, badSwap);
        Assert.False(previewSwap.Success);
        Assert.Equal(DuelErrorCode.NoValidSwapTarget, previewSwap.Error!.Code);
        SessionTestSupport.AssertFailure(setupSession.SubmitPlan(owner, badSwap), DuelErrorCode.NoValidSwapTarget);

        Assert.Equal(revision, setupSession.GetSnapshot(DuelSide.Player0).Revision);
        Assert.Equal(eventCount, setupSession.GetEvents(DuelSide.Player0).Count);

        Assert.Throws<ArgumentOutOfRangeException>(() => setupSession.GetSnapshot((DuelSide)9));
        Assert.Throws<ArgumentOutOfRangeException>(() => setupSession.GetEvents((DuelSide)9));
    }
}

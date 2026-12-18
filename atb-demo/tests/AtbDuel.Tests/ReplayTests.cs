using System.Text.Json;
using AtbDuel.Contracts;
using AtbDuel.Runtime;
using Xunit;

namespace AtbDuel.Tests;

public sealed class ReplayTests
{
    [Fact]
    public void ExportedReplayRoundTripsThroughJsonAndRebuildsIdenticalDuel()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.StartBattle(pack, seed: 424242);
        SessionTestSupport.PlayToEnd(session, pack);

        var finalSnapshot0 = session.GetSnapshot(DuelSide.Player0);
        var finalSnapshot1 = session.GetSnapshot(DuelSide.Player1);
        Assert.Equal(DuelPhase.GameOver, finalSnapshot0.Phase);
        Assert.NotEqual(DuelWinner.None, finalSnapshot0.Winner);

        var replay = session.ExportReplay();
        Assert.Equal("1.0.0-preview.1", replay.ApiVersion);
        Assert.Equal("1.0.0", replay.ContentVersion);
        Assert.Equal(finalSnapshot0.ContentHash, replay.ContentHash);
        Assert.Equal(pack.Ruleset, replay.Ruleset);
        Assert.Equal(424242UL, replay.Seed);
        Assert.Equal(2, replay.Commands.OfType<DuelReplaySetupCommand>().Count());
        Assert.Single(replay.Commands.OfType<DuelReplayBeginBattleCommand>());
        Assert.NotEmpty(replay.Commands.OfType<DuelReplayAdvanceTickCommand>());
        Assert.NotEmpty(replay.Commands.OfType<DuelReplaySubmitPlanCommand>());

        Assert.True(DuelSession.TryFromReplay(pack, replay, out var rebuilt, out var errors));
        Assert.Empty(errors);
        Assert.NotNull(rebuilt);
        Assert.Equal(
            SessionTestSupport.Serialize(finalSnapshot0),
            SessionTestSupport.Serialize(rebuilt!.GetSnapshot(DuelSide.Player0)));
        Assert.Equal(
            SessionTestSupport.Serialize(finalSnapshot1),
            SessionTestSupport.Serialize(rebuilt.GetSnapshot(DuelSide.Player1)));
        Assert.Equal(
            SessionTestSupport.Serialize(session.GetEvents(DuelSide.Player0)),
            SessionTestSupport.Serialize(rebuilt.GetEvents(DuelSide.Player0)));
        Assert.Equal(
            SessionTestSupport.Serialize(replay),
            SessionTestSupport.Serialize(rebuilt.ExportReplay()));

        var replayJson = SessionTestSupport.Serialize(replay);
        var parsed = JsonSerializer.Deserialize<DuelReplay>(replayJson, SessionTestSupport.JsonOptions);
        Assert.NotNull(parsed);
        Assert.True(DuelSession.TryFromReplay(pack, parsed!, out var rebuiltFromJson, out errors));
        Assert.Empty(errors);
        Assert.Equal(
            SessionTestSupport.Serialize(finalSnapshot0),
            SessionTestSupport.Serialize(rebuiltFromJson!.GetSnapshot(DuelSide.Player0)));
        Assert.Equal(
            SessionTestSupport.Serialize(session.GetEvents(DuelSide.Player0)),
            SessionTestSupport.Serialize(rebuiltFromJson.GetEvents(DuelSide.Player0)));
    }

    [Fact]
    public void ReplayRejectsContentMismatchAndTampering()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.StartBattle(pack, seed: 424242);
        SessionTestSupport.AssertSuccess(session.AdvanceTick());
        var replay = session.ExportReplay();
        Assert.Equal(4, replay.Commands.Count);

        var versionChanged = pack with { ContentVersion = "9.9.9" };
        Assert.False(DuelSession.TryFromReplay(versionChanged, replay, out var rebuilt, out var errors));
        Assert.Null(rebuilt);
        Assert.Contains(errors, error => error.Code == DuelErrorCode.ReplayContentMismatch);

        var characters = pack.Characters.ToArray();
        characters[0] = characters[0] with { MaxHp = characters[0].MaxHp + 1 };
        var contentChanged = pack with { Characters = characters };
        Assert.False(DuelSession.TryFromReplay(contentChanged, replay, out rebuilt, out errors));
        Assert.Null(rebuilt);
        Assert.Contains(errors, error => error.Code == DuelErrorCode.ReplayContentMismatch);

        Assert.False(DuelSession.TryFromReplay(pack, replay with { ApiVersion = "0.0.0" }, out rebuilt, out errors));
        Assert.Null(rebuilt);
        Assert.Contains(errors, error => error.Code == DuelErrorCode.ReplayInvalid && error.Path == "$.apiVersion");

        var invalidFirst = replay with
        {
            Commands = new DuelReplayCommand[] { new DuelReplayAdvanceTickCommand() },
        };
        Assert.False(DuelSession.TryFromReplay(pack, invalidFirst, out rebuilt, out errors));
        Assert.Null(rebuilt);
        Assert.Contains(errors, error =>
            error.Code == DuelErrorCode.ReplayInvalid &&
            error.Path == "$.commands[0]" &&
            error.Detail is not null &&
            error.Detail.Contains("InvalidPhase", StringComparison.Ordinal));

        Assert.False(DuelSession.TryFromReplay(pack, replay with { Commands = null! }, out rebuilt, out errors));
        Assert.Null(rebuilt);
        Assert.Contains(errors, error => error.Code == DuelErrorCode.ReplayInvalid && error.Path == "$.commands");
    }

    [Fact]
    public void RejectedCommandsAndPreviewsAreNotRecorded()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.CreateSession(pack, seed: 99);

        var invalidSetup = new DuelSetupSubmission(Array.Empty<DuelSetupUnit>());
        SessionTestSupport.AssertFailure(session.SubmitSetup(DuelSide.Player0, invalidSetup), DuelErrorCode.InvalidSetup);
        Assert.Empty(session.ExportReplay().Commands);

        var setup = SessionTestSupport.AutoSetup(pack, session.GetSnapshot(DuelSide.Player0), DuelSide.Player0);
        SessionTestSupport.AssertSuccess(session.SubmitSetup(DuelSide.Player0, setup));
        SessionTestSupport.AssertFailure(session.SubmitSetup(DuelSide.Player0, setup), DuelErrorCode.SetupAlreadySubmitted);
        Assert.Single(session.ExportReplay().Commands);

        SessionTestSupport.AssertSuccess(
            session.SubmitSetup(
                DuelSide.Player1,
                SessionTestSupport.AutoSetup(pack, session.GetSnapshot(DuelSide.Player1), DuelSide.Player1)));
        SessionTestSupport.AssertSuccess(session.BeginBattle());
        var before = session.ExportReplay().Commands.Count;

        var snapshot = SessionTestSupport.AdvanceUntilPending(session, DuelSide.Player0);
        var owner = snapshot.Units.Single(unit => unit.Id == snapshot.PendingUnitId).Owner;
        var previewPlan = SessionTestSupport.ChooseScriptedPlan(session, pack, session.GetSnapshot(owner), owner);
        var preview = session.PreviewPlan(owner, previewPlan);
        Assert.True(preview.Success, preview.Error?.ToString());
        Assert.Equal(before + snapshot.TickCount, session.ExportReplay().Commands.Count);
        SessionTestSupport.AssertFailure(
            session.SubmitPlan(owner == DuelSide.Player0 ? DuelSide.Player1 : DuelSide.Player0, previewPlan),
            DuelErrorCode.WrongSide);
        Assert.Equal(before + snapshot.TickCount, session.ExportReplay().Commands.Count);

        SessionTestSupport.AssertSuccess(session.SubmitPlan(owner, previewPlan));
        Assert.Equal(before + snapshot.TickCount + 1, session.ExportReplay().Commands.Count);
    }
}

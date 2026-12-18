using System.Collections.Immutable;
using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Engine;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

public sealed class MatchFlowTests
{
    [Fact]
    public void CreateDealsSixDisjointCardsPerSide()
    {
        var content = TestSupport.BaseContent;
        var match = DuelMatch.Create(content, 42);

        Assert.Equal(Phase.Setup, match.State.Phase);
        Assert.Equal(0, match.State.Round);
        Assert.Equal(0, match.State.Revision);
        Assert.Equal(6, match.State.Players[0].Hand.Length);
        Assert.Equal(6, match.State.Players[1].Hand.Length);

        var all = match.State.Players[0].Hand.Concat(match.State.Players[1].Hand).ToList();
        Assert.Equal(12, all.Distinct().Count());
        Assert.All(all, id => Assert.True(content.TryCharacter(id, out _)));
    }

    [Fact]
    public void InvalidSetupSubmissionsAreRejectedAndStateIsUnchanged()
    {
        var content = TestSupport.BaseContent;
        var match = DuelMatch.Create(content, 11);
        var before = TestSupport.StateFingerprint(match.State);
        var valid = TestSupport.AutoSetup(content, match, Side.Player0);

        TestSupport.AssertFailure(
            match.SubmitSetup(Side.Player0, new SetupSubmission(valid.Units.RemoveAt(valid.Units.Length - 1))),
            DuelErrorCode.InvalidSetup);

        var outOfHand = content.Characters.First(c => !match.State.Players[0].Hand.Contains(c.Id)).Id;
        TestSupport.AssertFailure(
            match.SubmitSetup(Side.Player0, valid with
            {
                Units = valid.Units.SetItem(0, valid.Units[0] with { CharacterId = outOfHand }),
            }),
            DuelErrorCode.InvalidSetup);

        TestSupport.AssertFailure(
            match.SubmitSetup(Side.Player0, valid with
            {
                Units = valid.Units.SetItem(0, valid.Units[0] with { Cell = 3 }),
            }),
            DuelErrorCode.InvalidSetup);

        TestSupport.AssertFailure(
            match.SubmitSetup(Side.Player0, valid with
            {
                Units = valid.Units.SetItem(1, valid.Units[1] with { Cell = valid.Units[0].Cell }),
            }),
            DuelErrorCode.InvalidSetup);

        TestSupport.AssertFailure(
            match.SubmitSetup(Side.Player0, valid with
            {
                Units = valid.Units.SetItem(0, valid.Units[0] with { ReserveWeaponDefId = valid.Units[0].CurrentWeaponDefId }),
            }),
            DuelErrorCode.InvalidSetup);

        TestSupport.AssertFailure(
            match.SubmitSetup(Side.Player0, valid with
            {
                Units = valid.Units.SetItem(1, valid.Units[1] with { CurrentWeaponDefId = valid.Units[0].CurrentWeaponDefId }),
            }),
            DuelErrorCode.InvalidSetup);

        // 角色 c01 只能使用斧锤/长兵，w05 是短兵。
        var c01 = new CharacterId("c01");
        if (match.State.Players[0].Hand.Contains(c01))
        {
            var illegalWeapon = valid with
            {
                Units = valid.Units.SetItem(0, valid.Units[0] with
                {
                    CharacterId = c01,
                    CurrentWeaponDefId = new WeaponDefId("w05"),
                    ReserveWeaponDefId = new WeaponDefId("w06"),
                }),
            };
            TestSupport.AssertFailure(match.SubmitSetup(Side.Player0, illegalWeapon), DuelErrorCode.InvalidSetup);
        }

        Assert.Equal(before, TestSupport.StateFingerprint(match.State));
        Assert.Equal(0, match.State.Revision);
    }

    [Fact]
    public void BothSetupsRevealStableUnitsAndWeaponsThenBeginBattle()
    {
        var content = TestSupport.BaseContent;
        var match = DuelMatch.Create(content, 123);
        var p0Setup = TestSupport.AutoSetup(content, match, Side.Player0);
        var p1Setup = TestSupport.AutoSetup(content, match, Side.Player1);

        var first = match.SubmitSetup(Side.Player0, p0Setup);
        TestSupport.AssertSuccess(first);
        Assert.Equal(Phase.Setup, match.State.Phase);
        Assert.Equal(1, match.State.Revision);
        Assert.Contains(first.Events, e => e is SetupLockedEvent { Side: Side.Player0 });
        Assert.DoesNotContain(first.Events, e => e is MatchRevealedEvent);

        TestSupport.AssertFailure(match.SubmitSetup(Side.Player0, p0Setup), DuelErrorCode.SetupAlreadySubmitted);

        var second = match.SubmitSetup(Side.Player1, p1Setup);
        TestSupport.AssertSuccess(second);
        Assert.Equal(Phase.Reveal, match.State.Phase);
        Assert.Equal(2, match.State.Revision);
        Assert.Contains(second.Events, e => e is SetupLockedEvent { Side: Side.Player1 });
        Assert.Contains(second.Events, e => e is MatchRevealedEvent);
        Assert.Equal(6, match.State.Units.Count);

        foreach (var unit in match.State.Units)
        {
            var character = content.Character(unit.CharacterId);
            Assert.Equal(character.MaxHp, unit.MaxHp);
            Assert.Equal(character.MaxHp, unit.Hp);
            Assert.False(unit.Dead);
            Assert.NotNull(unit.CurrentWeapon);
            Assert.NotNull(unit.ReserveWeapon);
            Assert.True(unit.CurrentWeapon!.Revealed);
            Assert.False(unit.ReserveWeapon!.Revealed);
            Assert.NotEqual(unit.CurrentWeapon.DefId, unit.ReserveWeapon.DefId);
            Assert.StartsWith(unit.Owner == Side.Player0 ? "p0-" : "p1-", unit.Id.Value);
            Assert.True(content.Ruleset.OwnsCell(unit.Owner, unit.Cell));

            Assert.Single(match.State.Units, u => u.Cell == unit.Cell);
            Assert.Contains(unit.Id.Value, unit.CurrentWeapon.Id.Value);
        }

        TestSupport.AssertFailure(match.SubmitSetup(Side.Player1, p1Setup), DuelErrorCode.InvalidPhase);

        var begin = match.BeginBattle();
        TestSupport.AssertSuccess(begin);
        Assert.Equal(Phase.Battle, match.State.Phase);
        Assert.Equal(1, match.State.Round);
        Assert.Equal(3, match.State.Revision);
        Assert.Contains(begin.Events, e => e is BattleStartedEvent);
        var roundStarted = Assert.IsType<RoundStartedEvent>(begin.Events[1]);
        Assert.Equal(1, roundStarted.Round);
        Assert.Equal(6, roundStarted.TickCaps.Length);

        foreach (var unit in match.State.Units)
        {
            var character = content.Character(unit.CharacterId);
            var weapon = content.Weapon(unit.CurrentWeapon!.DefId);
            Assert.Equal(character.BaseTick + weapon.TickModifier, unit.TickCap);
            Assert.Equal(0, unit.Progress);
            Assert.False(unit.Acted);
        }

        TestSupport.AssertFailure(match.BeginBattle(), DuelErrorCode.InvalidPhase);
        TestSupport.AssertSuccess(match.AdvanceTick());
    }
}

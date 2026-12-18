using System.Text.Json;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Tests;

public sealed class ProjectionTests
{
    [Fact]
    public void SetupSnapshotHidesOpponentSetupAndRevealHidesUnrevealedReserves()
    {
        var basePack = SessionTestSupport.LoadBaseContentPack();
        var pack = SessionTestSupport.WithExtraHiddenWeapons(basePack);
        var session = SessionTestSupport.CreateSession(pack, seed: 20261215);

        static bool IsNormal(DuelWeaponDef weapon) => !weapon.Id.StartsWith("extra-", StringComparison.Ordinal);
        static bool IsHidden(DuelWeaponDef weapon) => weapon.Id.StartsWith("extra-", StringComparison.Ordinal);

        var setup0 = SessionTestSupport.AutoSetup(pack, session.GetSnapshot(DuelSide.Player0), DuelSide.Player0, weaponFilter: IsNormal);
        SessionTestSupport.AssertSuccess(session.SubmitSetup(DuelSide.Player0, setup0));

        var p1ViewInSetup = session.GetSnapshot(DuelSide.Player1);
        var p1ViewInSetupJson = SessionTestSupport.Serialize(p1ViewInSetup);
        Assert.All(
            setup0.Units.SelectMany(unit => new[] { unit.CurrentWeaponDefId, unit.ReserveWeaponDefId }),
            weaponDefId => Assert.DoesNotContain(weaponDefId, p1ViewInSetupJson));

        var setup1 = SessionTestSupport.AutoSetup(pack, p1ViewInSetup, DuelSide.Player1, weaponFilter: IsHidden);
        SessionTestSupport.AssertSuccess(session.SubmitSetup(DuelSide.Player1, setup1));

        var p0Current = setup0.Units.Select(unit => unit.CurrentWeaponDefId).ToArray();
        var p0Reserve = setup0.Units.Select(unit => unit.ReserveWeaponDefId).ToArray();
        var p1Current = setup1.Units.Select(unit => unit.CurrentWeaponDefId).ToArray();
        var p1Reserve = setup1.Units.Select(unit => unit.ReserveWeaponDefId).ToArray();

        var p0View = session.GetSnapshot(DuelSide.Player0);
        var p1View = session.GetSnapshot(DuelSide.Player1);
        var p0ViewJson = SessionTestSupport.Serialize(p0View);
        var p1ViewJson = SessionTestSupport.Serialize(p1View);

        foreach (var defId in p1Current)
            Assert.Contains(defId, p0ViewJson);
        foreach (var defId in p0Current)
            Assert.Contains(defId, p1ViewJson);

        foreach (var defId in p1Reserve)
            Assert.DoesNotContain(defId, p0ViewJson);
        foreach (var defId in p0Reserve)
            Assert.DoesNotContain(defId, p1ViewJson);

        Assert.All(
            p0View.Units.Where(unit => unit.Owner == DuelSide.Player1),
            unit =>
            {
                Assert.NotNull(unit.CurrentWeapon);
                Assert.True(unit.CurrentWeapon!.Revealed);
                Assert.Null(unit.ReserveWeapon);
                Assert.True(unit.HasHiddenReserve);
            });
        Assert.All(
            p1View.Units.Where(unit => unit.Owner == DuelSide.Player0),
            unit =>
            {
                Assert.NotNull(unit.CurrentWeapon);
                Assert.Null(unit.ReserveWeapon);
                Assert.True(unit.HasHiddenReserve);
            });
        Assert.All(
            p1View.Units.Where(unit => unit.Owner == DuelSide.Player1),
            unit =>
            {
                Assert.NotNull(unit.ReserveWeapon);
                Assert.False(unit.ReserveWeapon!.Revealed);
                Assert.True(unit.HasHiddenReserve);
                Assert.Contains(unit.ReserveWeapon.DefId, p1Reserve);
            });
        Assert.All(
            p0View.Units.Where(unit => unit.Owner == DuelSide.Player0),
            unit =>
            {
                Assert.NotNull(unit.ReserveWeapon);
                Assert.False(unit.ReserveWeapon!.Revealed);
                Assert.Contains(unit.ReserveWeapon.DefId, p0Reserve);
            });

        var p0EventsJson = SessionTestSupport.Serialize(session.GetEvents(DuelSide.Player0));
        foreach (var defId in p0Reserve)
            Assert.DoesNotContain(defId, p0EventsJson);
        foreach (var defId in p1Reserve)
            Assert.DoesNotContain(defId, p0EventsJson);
    }

    [Fact]
    public void WeaponSwitchRevealsPreviouslyHiddenReserveToBothViews()
    {
        var basePack = SessionTestSupport.LoadBaseContentPack();
        var pack = SessionTestSupport.WithExtraHiddenWeapons(basePack);
        var session = SessionTestSupport.StartBattle(
            pack,
            seed: 20261215,
            p0Filter: weapon => !weapon.Id.StartsWith("extra-", StringComparison.Ordinal),
            p1Filter: weapon => weapon.Id.StartsWith("extra-", StringComparison.Ordinal));

        var pendingSnapshot = SessionTestSupport.AdvanceUntilPending(session, DuelSide.Player0);
        var pending = pendingSnapshot.Units.Single(unit => unit.Id == pendingSnapshot.PendingUnitId);
        var owner = pending.Owner;
        var opponent = owner == DuelSide.Player0 ? DuelSide.Player1 : DuelSide.Player0;

        var ownerView = session.GetSnapshot(owner);
        var opponentView = session.GetSnapshot(opponent);
        var activeOwnerView = ownerView.Units.Single(unit => unit.Id == pending.Id);
        var activeOpponentView = opponentView.Units.Single(unit => unit.Id == pending.Id);
        var reserveDefId = activeOwnerView.ReserveWeapon!.DefId;
        var reserveInstanceId = activeOwnerView.ReserveWeapon.Id;
        var oldCurrentDefId = activeOwnerView.CurrentWeapon!.DefId;
        var oldCurrentInstanceId = activeOwnerView.CurrentWeapon.Id;
        Assert.False(activeOwnerView.ReserveWeapon.Revealed);
        Assert.Null(activeOpponentView.ReserveWeapon);
        Assert.True(activeOpponentView.HasHiddenReserve);

        Assert.DoesNotContain(reserveDefId, SessionTestSupport.Serialize(opponentView));
        Assert.DoesNotContain(reserveDefId, SessionTestSupport.Serialize(session.GetEvents(DuelSide.Player0)));
        Assert.DoesNotContain(reserveDefId, SessionTestSupport.Serialize(session.GetEvents(DuelSide.Player1)));

        var plan = new DuelActionPlan(
            DuelActionOrder.PrepFirst,
            new DuelPrepAction(DuelPrepKind.Switch),
            new DuelCombatAction(DuelCombatKind.None));
        var preview = session.PreviewPlan(owner, plan);
        Assert.True(preview.Success, preview.Error?.ToString());
        var submit = session.SubmitPlan(owner, plan);
        SessionTestSupport.AssertSuccess(submit);

        var switched = Assert.Single(submit.Events.OfType<DuelWeaponSwitchedEvent>());
        Assert.Equal(pending.Id, switched.UnitId);
        Assert.Equal(reserveDefId, switched.NewCurrentDefId);
        Assert.Equal(reserveInstanceId, switched.NewCurrentWeaponId);
        Assert.Equal(oldCurrentInstanceId, switched.NewReserveWeaponId);
        Assert.Equal(reserveInstanceId, switched.RevealedWeaponId);

        foreach (var viewer in new[] { DuelSide.Player0, DuelSide.Player1 })
        {
            var view = session.GetSnapshot(viewer);
            var unit = view.Units.Single(item => item.Id == pending.Id);
            Assert.Equal(reserveDefId, unit.CurrentWeapon!.DefId);
            Assert.True(unit.CurrentWeapon.Revealed);
            Assert.NotNull(unit.ReserveWeapon);
            Assert.Equal(oldCurrentDefId, unit.ReserveWeapon!.DefId);
            Assert.True(unit.ReserveWeapon.Revealed);
            Assert.False(unit.HasHiddenReserve);
            Assert.Contains(reserveDefId, SessionTestSupport.Serialize(view));
        }

        var eventsAfter = session.GetEvents(owner, switched.Sequence!.Value - 1);
        Assert.Contains(reserveDefId, SessionTestSupport.Serialize(eventsAfter));
    }

    [Fact]
    public void EventsCarryKindDiscriminatorAndRoundTripThroughJson()
    {
        var pack = SessionTestSupport.LoadBaseContentPack();
        var session = SessionTestSupport.StartBattle(pack, seed: 20261215);
        SessionTestSupport.AdvanceUntilPending(session, DuelSide.Player0);

        var events = session.GetEvents(DuelSide.Player0);
        Assert.NotEmpty(events);
        Assert.All(events, evt =>
        {
            Assert.NotNull(evt.Sequence);
            Assert.True(evt.Revision > 0);
        });
        Assert.Equal(
            events.Select(evt => evt.Sequence!.Value).OrderBy(sequence => sequence),
            events.Select(evt => evt.Sequence!.Value));

        var json = SessionTestSupport.Serialize(events);
        using var document = JsonDocument.Parse(json);
        var kinds = new List<string>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            Assert.True(element.TryGetProperty("kind", out var kind));
            kinds.Add(kind.GetString()!);
        }

        Assert.Contains("setupLocked", kinds);
        Assert.Contains("matchRevealed", kinds);
        Assert.Contains("battleStarted", kinds);
        Assert.Contains("roundStarted", kinds);
        Assert.Contains("tickAdvanced", kinds);

        var roundTripped = JsonSerializer.Deserialize<List<DuelEvent>>(json, SessionTestSupport.JsonOptions);
        Assert.NotNull(roundTripped);
        Assert.Equal(json, SessionTestSupport.Serialize(roundTripped!));

        var pending = session.GetSnapshot(DuelSide.Player0).PendingUnitId!;
        var owner = session.GetSnapshot(DuelSide.Player0).Units.Single(unit => unit.Id == pending).Owner;
        var preview = session.PreviewPlan(owner, new DuelActionPlan(
            DuelActionOrder.PrepFirst,
            new DuelPrepAction(DuelPrepKind.None),
            new DuelCombatAction(DuelCombatKind.None)));
        Assert.True(preview.Success);
        Assert.All(preview.Preview!.DeterministicEvents, evt => Assert.Null(evt.Sequence));
    }
}

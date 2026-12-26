using System.Reflection;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// ADR-0028 G2 follow-up: Authority reads death from the Kernel state ledger. The legacy
/// Battle.Unit.Dead mirror is deliberately made stale here to prove that neither the public
/// snapshot nor lifecycle/production decisions trust it as a second source of truth.
/// </summary>
public sealed class AuthorityDeathFactTests
{
    private static object MatchOf(AuthoritySession session)
        => typeof(AuthoritySession)
            .GetField("_match", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(session)!;

    private static void MarkLedgerDeadWithoutUpdatingLegacyMirror(AuthoritySession session, int unitId)
    {
        var match = MatchOf(session);
        var state = match.GetType().GetProperty("State")!.GetValue(match)!;
        var facts = state.GetType().GetProperty("Facts")!.GetValue(state)!;
        var setTruth = facts.GetType().GetMethod("SetTruth")!;
        var parameters = setTruth.GetParameters();
        var kind = Enum.Parse(parameters[0].ParameterType, "Dead");
        var visibility = Enum.Parse(parameters[6].ParameterType, "Public");
        setTruth.Invoke(facts, [kind, $"unit:{unitId}", true, "test.ledger", "stale-mirror-probe", 0, visibility, null]);
    }

    [Fact]
    public void Snapshot_reports_death_from_ledger_when_legacy_mirror_is_stale()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);
        MarkLedgerDeadWithoutUpdatingLegacyMirror(session, 1);

        var view = session.GetView(ViewerScope.Player0);
        Assert.True(view.Battle.Units.Single(unit => unit.UnitId == 1).Dead);
        Assert.False(view.Battle.Units.Single(unit => unit.UnitId == 2).Dead);
        Assert.True(session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).Dead);
    }

    [Fact]
    public void Accepted_command_freezes_dead_unit_domain_from_ledger_and_stops_production()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);
        var before = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1).Domain!;
        Assert.False(before.Frozen);
        MarkLedgerDeadWithoutUpdatingLegacyMirror(session, 1);

        AuthorityFixtures.Advance(session);

        var after = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1).Domain!;
        Assert.True(after.Frozen);
        Assert.Equal("unit-died", after.FrozenReason);
        Assert.Equal(before.LastWorldTick, after.LastWorldTick);
        var other = session.GetView(ViewerScope.Player1).OwnUnits!.Single(unit => unit.UnitId == 2).Domain!;
        Assert.False(other.Frozen);
    }

    [Fact]
    public void Kernel_frozen_fact_does_not_freeze_character_domain_lifecycle()
    {
        using var session = AuthorityFixtures.NewSession();
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);
        var match = MatchOf(session);
        var derive = match.GetType().GetMethod("DeriveActionSources")!;
        var unitIdType = derive.GetParameters()[0].ParameterType;
        var unitId = Activator.CreateInstance(unitIdType, [1])!;
        var setFrozen = match.GetType().GetMethod("SetFrozen")!;

        Assert.True((bool)setFrozen.Invoke(match, [unitId, true])!);

        var domain = session.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1).Domain!;
        Assert.False(domain.Frozen);
        Assert.Null(domain.FrozenReason);
        Assert.Contains(domain.StateFacts, fact =>
            fact.Subject == "unit:1"
            && fact.Kind == ProjectedStateFactKind.Frozen
            && fact.Value);
        Assert.DoesNotContain(domain.StateFacts, fact =>
            fact.Subject == "unit:1" && fact.Kind == ProjectedStateFactKind.Dead && fact.Value);
    }
}

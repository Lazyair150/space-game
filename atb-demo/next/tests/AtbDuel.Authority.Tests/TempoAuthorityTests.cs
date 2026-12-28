using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Environment concept: tempo. Authority compiles the injected tempo into the kernel timing
/// policy set, so progress per tick, tie-break ordering and reschedule permission are changed
/// by replacing the concept, never by editing kernel or authority flow.
/// </summary>
public sealed class TempoAuthorityTests
{
    private static AuthoritySession CreateSession(
        TempoDefinition tempo,
        int unit1BaseTick = 3,
        int unit2BaseTick = 3)
    {
        var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 21,
            Units =
            [
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: unit1BaseTick, maxHp: 10),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: unit2BaseTick, maxHp: 10),
            ],
            Tempo = tempo,
            Skills = new Dictionary<string, SkillDefinition>
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
        });
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    [Fact]
    public void Tempo_progress_per_tick_and_tie_break_govern_who_acts_first()
    {
        using var lowest = CreateSession(new TempoDefinition(
            "quick-lowest",
            progressPerTick: 2,
            tieBreak: TempoTieBreak.LowestUnitId));
        AuthorityFixtures.Begin(lowest);
        var opened = lowest.GetView(ViewerScope.Spectator);
        Assert.Equal(2, opened.Battle.Horizon);
        Assert.Equal(3, opened.Battle.Units.Single(unit => unit.UnitId == 1).TickTarget);

        AuthorityFixtures.Advance(lowest);
        var afterFirst = lowest.GetView(ViewerScope.Spectator);
        Assert.Equal(2, afterFirst.Battle.Units.Single(unit => unit.UnitId == 1).Progress);
        Assert.Null(afterFirst.Battle.PendingUnitId);

        AuthorityFixtures.Advance(lowest);
        var afterSecond = lowest.GetView(ViewerScope.Spectator);
        Assert.Equal(3, afterSecond.Battle.Units.Single(unit => unit.UnitId == 1).Progress);
        Assert.Equal(1, afterSecond.Battle.PendingUnitId);

        using var highest = CreateSession(new TempoDefinition(
            "quick-highest",
            progressPerTick: 2,
            tieBreak: TempoTieBreak.HighestUnitId));
        AuthorityFixtures.Begin(highest);
        AuthorityFixtures.Advance(highest);
        AuthorityFixtures.Advance(highest);
        Assert.Equal(2, highest.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
    }

    [Fact]
    public void Reschedule_intent_is_gated_by_the_tempo_concept()
    {
        using var locked = CreateSession(TempoDefinition.Standard, unit1BaseTick: 5, unit2BaseTick: 50);
        AuthorityFixtures.Begin(locked);
        var rejected = locked.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(
                locked,
                PlayerSide.Player0,
                IntentKind.RescheduleTarget,
                unitId: 1,
                newTarget: 2));
        Assert.False(rejected.Accepted);
        Assert.Equal(AuthorityRejectCode.KernelRejected, rejected.Reject);
        Assert.Equal(5, locked.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).TickTarget);

        using var flexible = CreateSession(
            new TempoDefinition("reschedulable", allowReschedule: true),
            unit1BaseTick: 5,
            unit2BaseTick: 50);
        AuthorityFixtures.Begin(flexible);
        var accepted = flexible.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(
                flexible,
                PlayerSide.Player0,
                IntentKind.RescheduleTarget,
                unitId: 1,
                newTarget: 2));
        Assert.True(accepted.Accepted, accepted.Reject?.ToString());
        Assert.Equal(2, flexible.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1).TickTarget);

        AuthorityFixtures.Advance(flexible);
        AuthorityFixtures.Advance(flexible);
        Assert.Equal(1, flexible.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
    }
}

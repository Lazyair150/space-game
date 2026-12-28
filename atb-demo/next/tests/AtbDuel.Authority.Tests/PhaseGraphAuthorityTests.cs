using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Environment concept: phase graph. Authority compiles the injected graph into the kernel
/// runtime, projects the graph-defined phase id, and derives session status from phase
/// capabilities; no layer compares the legacy phase enum names.
/// </summary>
public sealed class PhaseGraphAuthorityTests
{
    private static PhaseGraphDefinition TrialGraph() => new(
        "trial-authority",
        "lobby",
        [
            new PhaseNodeDefinition("lobby", "Lobby", PhaseCapability.Configure),
            new PhaseNodeDefinition("clash", "Clash", PhaseCapability.Combat),
            new PhaseNodeDefinition("settled", "Settled", PhaseCapability.Terminal),
        ],
        [
            new PhaseTransitionDefinition("lobby", "clash", PhaseTrigger.BeginBattle),
            new PhaseTransitionDefinition("clash", "settled", PhaseTrigger.OutcomeDecided),
        ]);

    [Fact]
    public void Authority_runs_on_an_injected_phase_graph_and_derives_status_from_capabilities()
    {
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 13,
            Units =
            [
                AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4),
                AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4),
            ],
            PhaseGraph = TrialGraph(),
            Skills = new Dictionary<string, SkillDefinition>
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
        });
        session.BindController(
            PlayerSide.Player0,
            new ScriptedController("p0-scripted", new ScriptedDriver("p0").Decide, ControllerKind.Scripted));
        session.BindController(
            PlayerSide.Player1,
            new ScriptedController("p1-scripted", new ScriptedDriver("p1").Decide, ControllerKind.Scripted));

        var opening = session.GetView(ViewerScope.Spectator);
        Assert.Equal("lobby", opening.Battle.Phase);
        Assert.Equal(AuthoritySessionStatus.Setup, session.Status);
        Assert.Equal("Setup", PhaseGraphDefinition.Standard.InitialPhaseId);

        AuthorityFixtures.Begin(session);
        Assert.Equal(AuthoritySessionStatus.Active, session.Status);
        Assert.Equal("clash", session.GetView(ViewerScope.Spectator).Battle.Phase);

        // A configuration-phase command is refused once the graph has left the configure phase.
        var repeated = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle));
        Assert.False(repeated.Accepted);
        Assert.Equal(AuthorityRejectCode.AlreadyStarted, repeated.Reject);

        AuthorityPlay.PlayUntilCompleted(session);
        Assert.Equal(AuthoritySessionStatus.Completed, session.Status);
        var final = session.GetView(ViewerScope.Spectator);
        Assert.Equal("settled", final.Battle.Phase);
        Assert.NotEqual(MatchOutcome.Ongoing, final.Battle.Outcome);
    }
}

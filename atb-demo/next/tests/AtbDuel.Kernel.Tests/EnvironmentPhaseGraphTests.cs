using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// Environment concept: phase graph. Kernel flow asks the injected graph for capabilities and
/// transition targets; it never compares a hard-coded phase enum, so a renamed or restructured
/// phase sequence runs through the same commands and replay machinery.
/// </summary>
public sealed class EnvironmentPhaseGraphTests
{
    private static UnitId Id(int value) => new(value);

    private static PhaseGraphLayout TrialGraph() => new(
        "trial-graph",
        "lobby",
        [
            new PhaseNode("lobby", "Lobby", KernelPhaseCapability.Configure),
            new PhaseNode("clash", "Clash", KernelPhaseCapability.Combat),
            new PhaseNode("settled", "Settled", KernelPhaseCapability.Terminal),
        ],
        [
            new PhaseTransition("lobby", "clash", KernelPhaseTrigger.BeginBattle),
            new PhaseTransition("clash", "settled", KernelPhaseTrigger.OutcomeDecided),
        ]);

    private static UnitSeed[] TwoSides() =>
    [
        UnitSeed.Battle(1, KernelSide.Player0, 3, 1),
        UnitSeed.Battle(2, KernelSide.Player1, 4, 100),
    ];

    [Fact]
    public void Match_starts_in_the_initial_phase_of_the_default_graph_and_commands_follow_capabilities()
    {
        var match = KernelMatch.Create(5, [UnitSeed.Of(1, 1)]);

        Assert.Equal("Setup", match.PhaseId);
        Assert.Equal("Setup", match.State.Battle.PhaseGraph.InitialPhaseId);
        Assert.True(match.PhaseAllows(KernelPhaseCapability.Configure));
        Assert.False(match.PhaseAllows(KernelPhaseCapability.Combat));
        Assert.False(match.AdvanceTick());
        Assert.False(match.Kill(Id(1)));

        Assert.True(match.BeginBattle());
        Assert.Equal("Battle", match.PhaseId);
        Assert.True(match.PhaseAllows(KernelPhaseCapability.Combat));
        Assert.False(match.PhaseAllows(KernelPhaseCapability.Configure));
        Assert.False(match.RegisterOrderAbility(1, 1));

        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());
        Assert.Equal("GameOver", match.PhaseId);
        Assert.True(match.PhaseAllows(KernelPhaseCapability.Terminal));
        Assert.Contains(match.Events, logged => logged.Event is GameEnded);

        // A terminal phase accepts no further commands.
        Assert.False(match.AdvanceTick());
        Assert.False(match.Kill(Id(1)));
        Assert.Equal(ActionRejectCode.InvalidPhase, match.PreviewPlan(KernelPlan.Empty).Reject!.Code);
    }

    [Fact]
    public void Custom_phase_ids_drive_setup_combat_and_terminal_without_code_changes()
    {
        var graph = TrialGraph();
        var match = KernelMatch.Create(5, TwoSides(), phaseGraph: graph);

        Assert.Equal("lobby", match.PhaseId);
        Assert.Equal("trial-graph", match.State.Battle.PhaseGraph.Id);
        Assert.False(match.AdvanceTick());

        Assert.True(match.BeginBattle());
        Assert.Equal("clash", match.PhaseId);
        Assert.Equal(1, match.State.Battle.Round);
        Assert.False(match.RegisterOrderAbility(1, 1));

        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.True(match.CompletePendingAction());
        Assert.Equal("clash", match.PhaseId);

        Assert.True(match.Kill(Id(1)));
        Assert.True(match.Kill(Id(2)));
        Assert.Equal("settled", match.PhaseId);
        Assert.True(match.PhaseAllows(KernelPhaseCapability.Terminal));
        Assert.Equal(KernelOutcome.Draw, match.State.Battle.Outcome);
        Assert.Contains(match.Events, logged => logged.Event is GameEnded { Outcome: KernelOutcome.Draw });
        Assert.False(match.AdvanceTick());
    }

    [Fact]
    public void Graph_without_a_configuration_phase_rejects_battle_start()
    {
        var graph = new PhaseGraphLayout(
            "combat-only",
            "clash",
            [
                new PhaseNode("clash", "Clash", KernelPhaseCapability.Combat),
                new PhaseNode("settled", "Settled", KernelPhaseCapability.Terminal),
            ],
            [new PhaseTransition("clash", "settled", KernelPhaseTrigger.OutcomeDecided)]);
        var match = KernelMatch.Create(5, [UnitSeed.Of(1, 1)], phaseGraph: graph);

        Assert.Equal("clash", match.PhaseId);
        Assert.False(match.BeginBattle());
        Assert.False(match.RegisterOrderAbility(1, 1));
        Assert.Equal("clash", match.PhaseId);
    }

    [Fact]
    public void Order_ability_batch_rolls_back_when_begin_battle_transition_is_missing()
    {
        var graph = new PhaseGraphLayout(
            "lobby-without-begin",
            "lobby",
            [
                new PhaseNode("lobby", "Lobby", KernelPhaseCapability.Configure),
                new PhaseNode("clash", "Clash", KernelPhaseCapability.Combat),
                new PhaseNode("settled", "Settled", KernelPhaseCapability.Terminal),
            ],
            [new PhaseTransition("clash", "settled", KernelPhaseTrigger.OutcomeDecided)]);
        var match = KernelMatch.Create(17, [UnitSeed.Of(1, 1)], phaseGraph: graph);

        Assert.False(match.RegisterOrderAbilitiesAndBeginBattle([(Id(1), 1)]));
        Assert.Equal("lobby", match.PhaseId);
        Assert.Empty(match.ExportReplay().Commands);

        // A rejected start leaves no hidden registration that would block a retry.
        Assert.True(match.RegisterOrderAbility(Id(1), 1));
    }

    [Fact]
    public void Replay_roundtrips_a_custom_phase_graph_and_rejects_a_mismatched_one()
    {
        var graph = TrialGraph();
        var match = KernelMatch.Create(17, [UnitSeed.Of(1, 1)], phaseGraph: graph);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());
        Assert.Equal("settled", match.PhaseId);
        var log = match.ExportReplay();
        Assert.Equal("trial-graph", log.PhaseGraph.Id);

        var same = KernelMatch.Replay(
            log,
            new KernelRuleset(
                KernelRuleset.BaselineId,
                TimingPolicySet.Default,
                ActionRegistry.Default,
                PhaseGraph: graph));
        Assert.True(same.Ok, same.Failure?.Code.ToString());
        Assert.Equal("settled", same.Match!.PhaseId);
        Assert.Equal(log.FinalDigest, same.Match.ExportReplay().FinalDigest);

        var mismatched = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.False(mismatched.Ok);
        Assert.Equal(ReplayFailureCode.ConfigurationMismatch, mismatched.Failure!.Code);
    }

    [Fact]
    public void Phase_graph_layout_rejects_unknown_transition_targets_and_self_loops()
    {
        Assert.Throws<ArgumentException>(() => new PhaseGraphLayout(
            "bad",
            "lobby",
            [new PhaseNode("lobby", "Lobby", KernelPhaseCapability.Configure)],
            [new PhaseTransition("lobby", "missing", KernelPhaseTrigger.BeginBattle)]));
        Assert.Throws<ArgumentException>(() => new PhaseGraphLayout(
            "bad",
            "lobby",
            [
                new PhaseNode("lobby", "Lobby", KernelPhaseCapability.Configure),
                new PhaseNode("clash", "Clash", KernelPhaseCapability.Combat),
                new PhaseNode("settled", "Settled", KernelPhaseCapability.Terminal),
            ],
            [
                new PhaseTransition("lobby", "clash", KernelPhaseTrigger.BeginBattle),
                new PhaseTransition("clash", "settled", KernelPhaseTrigger.OutcomeDecided),
                new PhaseTransition("settled", "settled", KernelPhaseTrigger.OutcomeDecided),
            ]));
    }
}

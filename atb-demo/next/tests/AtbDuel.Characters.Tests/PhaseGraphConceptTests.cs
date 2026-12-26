using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Environment concept: phase graph. Phases grant capability ports, transitions are keyed by
/// triggers, and rules ask capabilities instead of comparing phase names, so a replacement graph
/// reshapes the encounter's stage structure without code changes.
/// </summary>
public sealed class PhaseGraphConceptTests
{
    [Fact]
    public void Standard_graph_declares_configuration_combat_and_terminal_capabilities()
    {
        var graph = PhaseGraphDefinition.Standard;

        Assert.Equal("standard", graph.Id);
        Assert.Equal("Setup", graph.InitialPhaseId);
        Assert.Equal("Setup", graph.InitialPhase.Id);
        Assert.Equal(["Setup", "Battle", "GameOver"], graph.Phases.Select(node => node.Id).ToArray());

        Assert.True(graph.Allows("Setup", PhaseCapability.Configure));
        Assert.False(graph.Allows("Setup", PhaseCapability.Combat));
        Assert.True(graph.Allows("Battle", PhaseCapability.Combat));
        Assert.False(graph.Allows("Battle", PhaseCapability.Configure));
        Assert.True(graph.IsTerminal("GameOver"));
        Assert.False(graph.IsTerminal("Battle"));
        Assert.False(graph.Allows("missing", PhaseCapability.Combat));

        Assert.True(graph.TryTransition("Setup", PhaseTrigger.BeginBattle, out var combat));
        Assert.Equal("Battle", combat);
        Assert.True(graph.TryTransition("Battle", PhaseTrigger.OutcomeDecided, out var end));
        Assert.Equal("GameOver", end);
        Assert.False(graph.TryTransition("Setup", PhaseTrigger.OutcomeDecided, out _));
        Assert.False(graph.TryTransition("GameOver", PhaseTrigger.BeginBattle, out _));
    }

    [Fact]
    public void Custom_graph_can_rename_phases_and_replace_the_stage_sequence()
    {
        var graph = new PhaseGraphDefinition(
            "custom-three-stage",
            "lobby",
            [
                new PhaseNodeDefinition("lobby", "准备大厅", PhaseCapability.Configure),
                new PhaseNodeDefinition("arena", "战场", PhaseCapability.Combat),
                new PhaseNodeDefinition("settled", "结算", PhaseCapability.Terminal),
            ],
            [
                new PhaseTransitionDefinition("lobby", "arena", PhaseTrigger.BeginBattle),
                new PhaseTransitionDefinition("arena", "settled", PhaseTrigger.OutcomeDecided),
            ]);

        Assert.Equal("lobby", graph.InitialPhaseId);
        Assert.True(graph.Allows("lobby", PhaseCapability.Configure));
        Assert.True(graph.Allows("arena", PhaseCapability.Combat));
        Assert.True(graph.IsTerminal("settled"));
        Assert.Null(graph.FindPhase("Setup"));
        Assert.Equal("战场", graph.FindPhase("arena")!.Name);
        Assert.True(graph.TryTransition("lobby", PhaseTrigger.BeginBattle, out var next));
        Assert.Equal("arena", next);
    }

    [Fact]
    public void Graph_rejects_missing_initial_duplicate_phases_and_malformed_nodes()
    {
        var combat = new PhaseNodeDefinition("fight", "Fight", PhaseCapability.Combat);
        var terminal = new PhaseNodeDefinition("done", "Done", PhaseCapability.Terminal);
        var settle = new PhaseTransitionDefinition("fight", "done", PhaseTrigger.OutcomeDecided);

        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition("g", "start", [combat, terminal], [settle]));
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "fight", [combat, combat, terminal], [settle]));
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "fight", [combat, new PhaseNodeDefinition("done", "Done", PhaseCapability.Terminal | PhaseCapability.Combat)], [settle]));
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "fight", [combat, terminal], [settle, new PhaseTransitionDefinition("fight", "fight", PhaseTrigger.OutcomeDecided)]));
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "fight", [combat, terminal], [settle, new PhaseTransitionDefinition("fight", "done", (PhaseTrigger)9)]));
    }

    [Fact]
    public void Graph_enforces_trigger_semantics_between_capability_ports()
    {
        var configure = new PhaseNodeDefinition("prep", "Prep", PhaseCapability.Configure);
        var combat = new PhaseNodeDefinition("fight", "Fight", PhaseCapability.Combat);
        var terminal = new PhaseNodeDefinition("done", "Done", PhaseCapability.Terminal);

        // BeginBattle must leave a Configure phase and enter a Combat phase.
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "prep", [configure, combat, terminal],
            [new PhaseTransitionDefinition("prep", "done", PhaseTrigger.BeginBattle)]));
        // OutcomeDecided must enter a Terminal phase.
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "prep", [configure, combat, terminal],
            [
                new PhaseTransitionDefinition("prep", "fight", PhaseTrigger.BeginBattle),
                new PhaseTransitionDefinition("fight", "prep", PhaseTrigger.OutcomeDecided),
            ]));
        // A Combat phase without an OutcomeDecided transition is incomplete.
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "prep", [configure, combat, terminal],
            [new PhaseTransitionDefinition("prep", "fight", PhaseTrigger.BeginBattle)]));
        // A terminal phase cannot have outgoing transitions.
        Assert.Throws<ArgumentException>(() => new PhaseGraphDefinition(
            "g", "prep",
            [configure, combat, terminal, new PhaseNodeDefinition("done2", "Done2", PhaseCapability.Terminal)],
            [
                new PhaseTransitionDefinition("prep", "fight", PhaseTrigger.BeginBattle),
                new PhaseTransitionDefinition("fight", "done2", PhaseTrigger.OutcomeDecided),
                new PhaseTransitionDefinition("done", "done2", PhaseTrigger.OutcomeDecided),
            ]));
    }
}

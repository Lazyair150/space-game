using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// The pre-battle preparation protocol is its own concept graph with capability ports and
/// explicit transitions, separate from the match phase graph.
/// </summary>
public sealed class PreparationProtocolConceptTests
{
    [Fact]
    public void Standard_protocol_declares_both_drafts_revelation_and_consumption()
    {
        var protocol = PreparationProtocolDefinition.Standard;
        Assert.Equal("hot-seat-two-drafts", protocol.Id);
        Assert.Equal(PreparationNode.PreparingPlayer0, protocol.Initial);

        Assert.True(protocol.Allows(PreparationNode.PreparingPlayer0, PreparationCapability.DraftPlayer0));
        Assert.False(protocol.Allows(PreparationNode.PreparingPlayer0, PreparationCapability.DraftPlayer1));
        Assert.True(protocol.Allows(PreparationNode.PreparingPlayer1, PreparationCapability.DraftPlayer1));
        Assert.True(protocol.Allows(PreparationNode.Revealed, PreparationCapability.Reveal));
        Assert.True(protocol.Allows(PreparationNode.Consumed, PreparationCapability.Consumed));

        Assert.Equal(PreparationNode.PreparingPlayer1,
            protocol.Next(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0));
        Assert.Equal(PreparationNode.Revealed,
            protocol.Next(PreparationNode.PreparingPlayer1, PreparationTrigger.LockPlayer1));
        Assert.Equal(PreparationNode.Consumed,
            protocol.Next(PreparationNode.Revealed, PreparationTrigger.Compile));
        Assert.False(protocol.TryNext(PreparationNode.Consumed, PreparationTrigger.Compile, out _));
    }

    [Fact]
    public void Single_draft_protocol_can_be_replaced_without_changing_preparation_flow()
    {
        var single = new PreparationProtocolDefinition(
            "single-draft",
            PreparationNode.PreparingPlayer0,
            [
                new PreparationNodeDefinition(PreparationNode.PreparingPlayer0, [PreparationCapability.DraftPlayer0]),
                new PreparationNodeDefinition(PreparationNode.Revealed, [PreparationCapability.Reveal]),
                new PreparationNodeDefinition(PreparationNode.Consumed, [PreparationCapability.Consumed]),
            ],
            [
                new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.Revealed),
                new PreparationTransitionDefinition(PreparationNode.Revealed, PreparationTrigger.Compile, PreparationNode.Consumed),
            ]);

        Assert.Equal(PreparationNode.Revealed,
            single.Next(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0));
        Assert.False(single.Allows(PreparationNode.PreparingPlayer1, PreparationCapability.DraftPlayer1));
        Assert.NotEqual(PreparationProtocolDefinition.Standard.Signature, single.Signature);
    }

    [Fact]
    public void Protocol_rejects_invalid_graphs_and_undeclared_transitions()
    {
        Assert.Throws<ArgumentException>(() => new PreparationProtocolDefinition(
            " ", PreparationNode.PreparingPlayer0, PreparationProtocolDefinition.Standard.Nodes, []));
        Assert.Throws<ArgumentException>(() => new PreparationProtocolDefinition(
            "bad-initial", PreparationNode.Revealed,
            [new PreparationNodeDefinition(PreparationNode.PreparingPlayer0, [PreparationCapability.DraftPlayer0])],
            []));
        Assert.Throws<ArgumentException>(() => new PreparationProtocolDefinition(
            "bad-edge", PreparationNode.PreparingPlayer0,
            [new PreparationNodeDefinition(PreparationNode.PreparingPlayer0, [PreparationCapability.DraftPlayer0])],
            [new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.Consumed)]));
        Assert.Throws<ArgumentException>(() => new PreparationProtocolDefinition(
            "dup-edge", PreparationNode.PreparingPlayer0,
            PreparationProtocolDefinition.Standard.Nodes,
            [
                new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.PreparingPlayer1),
                new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.Revealed),
            ]));
        Assert.Throws<InvalidOperationException>(() =>
            PreparationProtocolDefinition.Standard.Next(PreparationNode.Consumed, PreparationTrigger.Compile));
    }
}

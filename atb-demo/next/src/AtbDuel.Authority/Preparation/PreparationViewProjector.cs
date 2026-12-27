using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>Input snapshot for projecting the current preparation state into a viewer DTO.</summary>
public sealed record PreparationViewSnapshot(
    PreparationStage Stage,
    long Revision,
    PlayerSide? ActingSeat,
    bool Player0Locked,
    bool Player1Locked,
    IReadOnlyList<PreparationDraftSlotView> DraftSlots,
    IReadOnlyList<PreparationRevealedSlotView> RevealedSlots,
    bool CanStartBattle,
    int MaxUnitsPerSide,
    BattlefieldDefinition Battlefield,
    string? ProtocolId,
    PlayerSide? InitialActingSeat,
    PreparationSeatSkillInventoryView? SkillInventory);

/// <summary>
/// Pure view projection boundary. Session policy and data gathering stay in PreparationSession;
/// this projector is responsible only for assembling the externally visible view contract.
/// </summary>
public static class PreparationViewProjector
{
    public static PreparationView Project(PreparationViewSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new PreparationView(
            snapshot.Stage,
            snapshot.Revision,
            snapshot.ActingSeat,
            snapshot.Player0Locked,
            snapshot.Player1Locked,
            snapshot.DraftSlots,
            snapshot.RevealedSlots,
            snapshot.CanStartBattle,
            snapshot.MaxUnitsPerSide,
            snapshot.Battlefield,
            [],
            snapshot.ProtocolId)
        {
            InitialActingSeat = snapshot.InitialActingSeat,
            SkillInventory = snapshot.SkillInventory,
        };
    }
}

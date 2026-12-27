using AtbDuel.Authority;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Preparation-stage application use cases. The live duel service owns locking and supplies
/// aggregate replacement, replay reconstruction and snapshot ports.
/// </summary>
internal static class LocalDuelPreparationUseCases
{
    public static HostConceptResponse ApplyConcepts(
        HostConceptSelectionRequest request,
        PreparationSession? preparation,
        HostConceptSelection currentConcepts,
        HostTranscript transcript,
        Func<HostConceptSelection, IReadOnlyList<HostTranscriptOperation>, PreparationSession> rebuildPreparation,
        Action<PreparationSession> replacePreparation,
        Action<HostConceptSelection> replaceConcepts,
        Func<HostStateDto> snapshot)
    {
        if (request.Revision is not { } revision)
            throw new ArgumentException("A preparation revision is required.", nameof(request));
        if (preparation is null)
            return new HostConceptResponse(false, "BattleStarted", snapshot());
        if (revision != preparation.Revision)
            return new HostConceptResponse(false, "StaleRevision", snapshot());

        var selected = HostConceptCatalog.Resolve(request, currentConcepts, out var unknownSlot, out var unknownId);
        if (selected is null)
            throw new ArgumentException($"Unknown concept '{unknownId}' for slot '{unknownSlot}'.");

        try
        {
            var rebuilt = rebuildPreparation(selected, transcript.Operations);
            replacePreparation(rebuilt);
            replaceConcepts(selected);
            transcript.RecordConcepts(HostConceptCatalog.StateOf(selected).Ids);
            return new HostConceptResponse(true, null, snapshot());
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return new HostConceptResponse(false, "IncompatibleWithPreparation", snapshot());
        }
    }
}

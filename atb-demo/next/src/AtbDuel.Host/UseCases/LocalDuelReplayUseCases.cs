using AtbDuel.Authority;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Transcript import application workflow. Candidate reconstruction is isolated from the
/// live session until every operation and the final deterministic digest have been verified.
/// </summary>
internal static class LocalDuelReplayUseCases
{
    public static HostStateDto ImportTranscript(
        HostTranscriptDto transcript,
        bool fixtureMode,
        bool hotSeat,
        HostContentRuntime content,
        string transcriptFormat,
        Func<HostTranscriptDto, LocalDuelService> createReplay,
        Action<LocalDuelService> beginReplay,
        Action<LocalDuelService, IReadOnlyList<HostTranscriptOperation>> restoreStartingCollection,
        Action<LocalDuelService, HostTranscriptOperation, int> replayOperation,
        Func<LocalDuelService, string?> getReplayDigest,
        Action<LocalDuelService> adoptSession,
        Action<List<HostTranscriptOperation>> replaceTranscript,
        Action<LocalDuelService> endReplay,
        Func<LocalDuelService, HostStateDto> snapshotCandidate)
    {
        if (fixtureMode)
            throw new InvalidOperationException("Transcript import is not available in fixture mode.");

        if (!string.Equals(transcript.Format, transcriptFormat, StringComparison.Ordinal))
            throw new ArgumentException($"Unsupported transcript format '{transcript.Format}'.");

        if (!string.Equals(transcript.ApiVersion, AtbDuelApi.Version, StringComparison.Ordinal))
            throw new ArgumentException(
                $"Transcript API version '{transcript.ApiVersion}' does not match host '{AtbDuelApi.Version}'.");

        var meta = content.ToMeta();
        if (!string.Equals(transcript.ContentVersion, meta.ContentVersion, StringComparison.Ordinal)
            || !string.Equals(transcript.ContentHash, content.ContentHash, StringComparison.Ordinal))
            throw new ArgumentException("Transcript content version/hash does not match this host.");

        if (transcript.HotSeat != hotSeat)
            throw new ArgumentException(
                $"Transcript was recorded with hotSeat={transcript.HotSeat}, but this host is hotSeat={hotSeat}.");

        if (transcript.Operations is null)
            throw new ArgumentException("Transcript operations are required.");

        // Snapshot caller-owned input and stage the replacement list before touching
        // the live service. This prevents concurrent caller mutation and keeps the
        // post-adoption transcript swap allocation-free.
        var operations = transcript.Operations.ToList();
        using var replay = createReplay(transcript);
        beginReplay(replay);
        try
        {
            restoreStartingCollection(replay, operations);
            for (var index = 0; index < operations.Count; index++)
            {
                var operation = operations[index]
                    ?? throw new ArgumentException($"Transcript operation {index} is null.");
                replayOperation(replay, operation, index);
            }

            var digest = getReplayDigest(replay)
                ?? throw new InvalidOperationException("Transcript did not reach a battle session.");
            if (!string.Equals(digest, transcript.Digest, StringComparison.Ordinal))
                throw new InvalidOperationException("Transcript digest mismatch: reconstructed battle differs from the recording.");

            // Materialize the response while the candidate is still isolated. A projection
            // failure must not occur after the live session and archive have been adopted.
            var candidateState = snapshotCandidate(replay);
            adoptSession(replay);
            replaceTranscript(operations);
            return candidateState;
        }
        finally
        {
            endReplay(replay);
        }
    }
}

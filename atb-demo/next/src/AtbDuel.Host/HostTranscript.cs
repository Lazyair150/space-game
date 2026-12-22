using AtbDuel.Authority;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Owns the host's accepted-command transcript and its replay. Import drives the same public
/// preparation, handoff and intent operations as live play (never private session fields),
/// verifies the reconstructed kernel digest and only then replaces the live session.
/// </summary>
internal sealed class HostTranscript
{
    private readonly List<HostTranscriptOperation> _operations = [];

    /// <summary>True while importing a transcript: suppresses further recording and AI turns.</summary>
    public bool Suppress { get; private set; }

    public IReadOnlyList<HostTranscriptOperation> Operations => _operations.ToArray();

    public void BeginReplay()
    {
        Suppress = true;
        _operations.Clear();
    }

    public void EndReplay()
    {
        Suppress = false;
    }

    public void RecordPrep(HostPreparationOperation operation, HostPreparationRequest request)
    {
        if (Suppress)
        {
            return;
        }

        var tag = operation switch
        {
            HostPreparationOperation.SetSlot => "prep.setSlot",
            HostPreparationOperation.ClearSlot => "prep.clearSlot",
            HostPreparationOperation.Lock => "prep.lock",
            _ => null,
        };
        if (tag is null)
        {
            return;
        }

        _operations.Add(new HostTranscriptOperation(
            tag,
            SlotIndex: request.SlotIndex,
            Selection: request.Selection));
    }

    public void RecordIntent(PlayerSide seat, IntentKind kind, ActionPlan? plan, int? unitId, int? newTarget)
    {
        if (Suppress)
        {
            return;
        }

        _operations.Add(new HostTranscriptOperation(
            "intent",
            Seat: seat,
            Kind: kind,
            Plan: plan,
            UnitId: unitId,
            NewTarget: newTarget));
    }

    public void RecordHandoff()
    {
        if (Suppress)
        {
            return;
        }

        _operations.Add(new HostTranscriptOperation("handoff"));
    }

    public HostTranscriptDto Export(HostContentRuntime content, ulong seed, bool hotSeat, AuthoritySession session)
    {
        var meta = content.ToMeta();
        return new HostTranscriptDto(
            LocalDuelService.TranscriptFormat,
            AtbDuelApi.Version,
            meta.ContentVersion,
            content.ContentHash,
            seed,
            hotSeat,
            Operations,
            session.ExportReplayDigest());
    }

    public void Replay(LocalDuelService live, HostTranscriptDto transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);

        var replay = new LocalDuelService(live.Content, fixtureMode: false, hotSeat: transcript.HotSeat, initialSeed: transcript.Seed);
        replay.BeginReplay();
        try
        {
            for (var index = 0; index < transcript.Operations.Count; index++)
            {
                var operation = transcript.Operations[index]
                    ?? throw new ArgumentException($"Transcript operation {index} is null.");
                ReplayOperation(replay, operation, index);
            }

            var digest = replay.BattleSession?.ExportReplayDigest()
                ?? throw new InvalidOperationException("Transcript did not reach a battle session.");
            if (!string.Equals(digest, transcript.Digest, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Transcript digest mismatch: reconstructed battle differs from the recording.");
            }

            live.AdoptSessionFrom(replay);
            _operations.Clear();
            _operations.AddRange(transcript.Operations);
            EndReplay();
        }
        catch
        {
            replay.Dispose();
            EndReplay();
            throw;
        }
    }

    private static void ReplayOperation(LocalDuelService replay, HostTranscriptOperation operation, int index)
    {
        switch (operation.Op)
        {
            case "prep.setSlot":
                RequireAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.SetSlot,
                        Revision = replay.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                        Selection = operation.Selection,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.clearSlot":
                RequireAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.ClearSlot,
                        Revision = replay.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.lock":
                RequireAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.Lock,
                        Revision = replay.PreparationRevision,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "handoff":
                if (replay.BattleSession is null)
                {
                    throw new InvalidOperationException($"Transcript operation {index} (handoff) precedes battle start.");
                }

                replay.Handoff();
                break;
            case "intent":
                if (operation.Kind is not { } kind)
                {
                    throw new InvalidOperationException($"Transcript intent operation {index} is missing kind.");
                }

                if (replay.BattleSession is null)
                {
                    if (kind != IntentKind.BeginBattle)
                    {
                        throw new InvalidOperationException($"Transcript operation {index} requires a started battle.");
                    }

                    var began = replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.BeginBattle,
                        Revision = replay.PreparationRevision,
                    });
                    RequireAccepted(began.Accepted && began.Ack?.Accepted == true, operation, index);
                    break;
                }

                if (operation.Seat is not { } recordedSeat)
                {
                    throw new InvalidOperationException($"Transcript intent operation {index} is missing seat.");
                }

                var ack = replay.SubmitForSeat(recordedSeat, new HostIntentRequest
                {
                    Kind = kind,
                    Plan = operation.Plan,
                    UnitId = operation.UnitId,
                    NewTarget = operation.NewTarget,
                }).Ack;
                RequireAccepted(ack.Accepted, operation, index);
                break;
            default:
                throw new ArgumentException($"Unknown transcript operation '{operation.Op}' at {index}.");
        }
    }

    private static void RequireAccepted(bool accepted, HostTranscriptOperation operation, int index)
    {
        if (!accepted)
        {
            throw new InvalidOperationException($"Transcript operation {index} ({operation.Op}) was rejected during replay.");
        }
    }
}

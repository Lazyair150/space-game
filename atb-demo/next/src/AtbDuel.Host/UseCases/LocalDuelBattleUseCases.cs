using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Battle command application workflows. Authority remains the rule-state owner;
/// this layer binds host identity, transcript effects, draft lifecycle and response snapshots.
/// </summary>
internal static class LocalDuelBattleUseCases
{
    public static HostIntentResponse Submit(
        AuthoritySession session,
        PlayerSide seat,
        bool hotSeat,
        PlayerSide activeSeat,
        HostIntentRequest request,
        HostTranscript transcript,
        IDictionary<string, HostIntentReceipt> receipts,
        Func<string> nextIntentId,
        Action<string?> replaceDraftId,
        Action driveAi,
        Func<HostStateDto> snapshot)
    {
        if (hotSeat && seat != activeSeat)
            throw new InvalidOperationException($"Hot-seat authority is assigned to {activeSeat}, not {seat}.");

        var commandId = request.CommandId;
        var fingerprint = string.IsNullOrWhiteSpace(commandId) ? null : HostIntentReceipt.Of(seat, request);
        if (commandId is not null && receipts.TryGetValue(commandId, out var prior))
        {
            var replayAck = string.Equals(prior.Fingerprint, fingerprint, StringComparison.Ordinal)
                ? prior.Ack with { Replayed = true }
                : new IntentAck
                {
                    IntentId = prior.Ack.IntentId,
                    Accepted = false,
                    Reject = AuthorityRejectCode.DuplicateConflict,
                    Revision = session.Revision,
                    Replayed = true,
                };
            return new HostIntentResponse(replayAck, snapshot());
        }

        var envelope = new IntentEnvelope
        {
            IntentId = nextIntentId(),
            ApiVersion = AtbDuelApi.Version,
            Kind = request.Kind,
            ExpectedRevision = session.Revision,
            PlayerSlot = seat,
            Plan = request.Plan,
            UnitId = request.UnitId,
            NewTarget = request.NewTarget,
        };
        var ack = session.SubmitIntent(seat, envelope);
        if (ack.Accepted)
        {
            if (fingerprint is not null)
                receipts[commandId!] = new HostIntentReceipt(seat, fingerprint, ack);
            transcript.RecordIntent(seat, request.Kind, request.Plan, request.UnitId, request.NewTarget);
            replaceDraftId(null);
            if (!hotSeat && !transcript.Suppress)
                driveAi();
        }

        return new HostIntentResponse(ack, snapshot());
    }

    public static HostDraftResponse ApplyDraft(
        HostDraftRequest request,
        AuthoritySession session,
        PlayerSide activeSeat,
        string? currentDraftId,
        Action<string?> replaceDraftId,
        Func<HostDraftOperation, ActionDraftResult, HostDraftResponse> mapResult,
        Func<HostDraftOperation, HostDraftRejectCode, HostDraftResponse> reject,
        Func<HostDraftOperation, string, HostDraftResponse> confirm,
        Func<HostStateDto> snapshot)
    {
        if (request.Operation is not { } operation)
            throw new ArgumentException("A draft operation is required.", nameof(request));

        var draftId = request.DraftId ?? currentDraftId;
        if (operation != HostDraftOperation.Open && string.IsNullOrWhiteSpace(draftId))
            return reject(operation, HostDraftRejectCode.MalformedRequest);

        switch (operation)
        {
            case HostDraftOperation.Open:
                return mapResult(operation, session.OpenActionDraft(activeSeat));

            case HostDraftOperation.AppendStep:
                // 空步骤由 Authority 判定为 MalformedStep；Host 不再提前改写拒绝码。
                return mapResult(operation, session.TryAppendActionDraftStep(activeSeat, draftId!, request.Step!));

            case HostDraftOperation.Rollback:
                if (request.Depth is not { } depth)
                    return reject(operation, HostDraftRejectCode.MalformedRequest);
                return mapResult(operation, session.RollbackActionDraft(activeSeat, draftId!, depth));

            case HostDraftOperation.Cancel:
                var cancelled = session.CancelActionDraft(activeSeat, draftId!);
                if (cancelled.Accepted)
                    replaceDraftId(null);
                return mapResult(operation, cancelled);

            case HostDraftOperation.View:
                var view = session.GetActionDraftView(activeSeat, draftId!);
                if (view is null)
                    return reject(operation, HostDraftRejectCode.DraftNotOpen);
                replaceDraftId(view.DraftId);
                return new HostDraftResponse(operation, true, null, null, null, snapshot());

            case HostDraftOperation.Confirm:
                return confirm(operation, draftId!);

            default:
                throw new ArgumentOutOfRangeException(nameof(request), operation, "Unknown draft operation.");
        }
    }
    public static HostDraftResponse ConfirmDraft(
        HostDraftOperation operation,
        string draftId,
        AuthoritySession session,
        PlayerSide activeSeat,
        bool hotSeat,
        HostTranscript transcript,
        Func<string> nextIntentId,
        Action<string?> replaceDraftId,
        Func<HostDraftOperation, HostDraftRejectCode, HostDraftResponse> reject,
        Action driveAi,
        Func<HostStateDto> snapshot)
    {
        var view = session.GetActionDraftView(activeSeat, draftId);
        if (view is null)
            return reject(operation, HostDraftRejectCode.DraftNotOpen);

        replaceDraftId(view.DraftId);
        if (view.Depth == 0)
            return reject(operation, HostDraftRejectCode.EmptyDraft);

        var ack = session.ConfirmActionDraft(
            activeSeat,
            draftId,
            intentId: nextIntentId(),
            expectedRevision: session.Revision);
        if (ack.Accepted)
        {
            transcript.RecordIntent(
                activeSeat,
                IntentKind.SubmitPlan,
                new ActionPlan { Steps = view.Steps.ToArray() },
                unitId: null,
                newTarget: null);
            replaceDraftId(null);
            if (!hotSeat && !transcript.Suppress)
                driveAi();
        }

        return new HostDraftResponse(operation, ack.Accepted, null, null, ack, snapshot());
    }

}

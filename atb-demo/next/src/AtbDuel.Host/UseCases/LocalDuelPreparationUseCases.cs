using AtbDuel.Authority;
using AtbDuel.Characters;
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
    public static HostPreparationResponse ApplyPreparation(
        HostPreparationRequest request,
        PreparationSession? preparation,
        bool hotSeat,
        PlayerCharacterCollectionStore characterCollection,
        HostTranscript transcript,
        Func<HostStateDto> snapshot,
        Func<HostPreparationOperation, PreparationRejectCode, HostPreparationResponse> reject,
        Action<AuthoritySession> replaceSession,
        Action<PlayerSide> replaceActiveSeat,
        Action<PreparationSession?> replacePreparation,
        Action<string?> replaceDraftId,
        Action<string?> replaceAiNote,
        Func<HostIntentRequest, HostIntentResponse> submit)
    {
        if (request.Operation is not { } operation)
            throw new ArgumentException("A preparation operation is required.", nameof(request));

        var revision = request.Revision
            ?? throw new ArgumentException("A preparation revision is required.", nameof(request));
        if (preparation is null)
            return new HostPreparationResponse(operation, false, PreparationRejectCode.AlreadyConsumed, null, snapshot());

        if (operation == HostPreparationOperation.BeginBattle)
        {
            if (revision != preparation.Revision)
                return reject(operation, PreparationRejectCode.StaleRevision);

            var compiled = preparation.Compile();
            if (!compiled.Accepted || compiled.Session is null)
                return reject(operation, compiled.Reject);

            replaceSession(compiled.Session);
            replaceActiveSeat(PlayerSide.Player0);
            if (!hotSeat)
                compiled.Session.RebindController(PlayerSide.Player1, new BaselineAiController("pve-ai-p1"));

            replacePreparation(null);
            replaceDraftId(null);
            replaceAiNote(null);
            var ack = submit(new HostIntentRequest { Kind = IntentKind.BeginBattle }).Ack;
            return new HostPreparationResponse(operation, ack.Accepted, PreparationRejectCode.None, ack, snapshot());
        }

        var seat = preparation.Stage switch
        {
            PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
            PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
            _ => PlayerSide.Player0,
        };
        PreparationCommandResult result;
        switch (operation)
        {
            case HostPreparationOperation.SetSlot:
                if (request.SlotIndex is not { } setSlot || request.Selection is null)
                    throw new ArgumentException("SetSlot requires a slot index and selection.", nameof(request));
                if (revision != preparation.Revision)
                    return reject(operation, PreparationRejectCode.StaleRevision);

                // Reject stale commands before creating a character or normalizing equipment.
                if (revision != preparation.Revision)
                    return reject(operation, PreparationRejectCode.StaleRevision);

                var selection = request.Selection;
                PlayerOwnedCharacterProfile ownedCharacter;
                if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId))
                {
                    ownedCharacter = characterCollection.Create(seat, selection.RoleId, null);
                    selection = selection with { CharacterInstanceId = ownedCharacter.CharacterInstanceId };
                    preparation.RegisterCharacterProfile(seat, ownedCharacter.CharacterInstanceId, ownedCharacter.RoleId, ownedCharacter.Profile!);
                }
                else if (!characterCollection.TryGet(seat, selection.CharacterInstanceId, out ownedCharacter))
                {
                    return reject(operation, PreparationRejectCode.UnknownCharacter);
                }

                if (!string.Equals(ownedCharacter.RoleId, selection.RoleId, StringComparison.Ordinal))
                    return reject(operation, PreparationRejectCode.CharacterRoleMismatch);

                // Armor normalization may create inventory individuals. Keep it staged in memory
                // until Authority accepts SetSlot; rejected candidates must leave no inventory
                // records or stale Authority profile registrations behind.
                var previousArmorInventory = characterCollection.GetArmorInventory(seat);
                selection = characterCollection.PrepareLoadout(seat, selection, persist: false);
                var createdArmorIds = (selection.ArmorInstanceIds ?? [])
                    .Where(id => !previousArmorInventory.Contains(new ArmorInstanceId(id)))
                    .ToArray();
                var authorityAccepted = false;
                var candidateRolledBack = false;

                void RollbackArmorCandidate()
                {
                    if (candidateRolledBack)
                        return;
                    foreach (var armorId in createdArmorIds)
                        preparation.UnregisterArmorProfile(seat, armorId);
                    characterCollection.RestoreArmorInventory(seat, previousArmorInventory);
                    candidateRolledBack = true;
                }

                try
                {
                    foreach (var armorInstanceId in selection.ArmorInstanceIds ?? [])
                    {
                        if (!characterCollection.GetArmorInventory(seat).TryGet(new ArmorInstanceId(armorInstanceId), out var armor))
                            throw new InvalidOperationException($"Prepared armor '{armorInstanceId}' disappeared before Authority registration.");
                        preparation.RegisterArmorProfile(seat, armor.Id.Value, armor.Definition, armor.Profile);
                    }

                    result = preparation.SetSlot(seat, revision, setSlot, selection);
                    authorityAccepted = result.Accepted;
                    if (result.Accepted)
                    {
                        characterCollection.SaveSkillInventory(seat, preparation.GetSkillInventory(seat));
                        characterCollection.SaveLoadout(seat, preparation.GetSelection(seat, setSlot));
                    }
                    else
                    {
                        RollbackArmorCandidate();
                    }
                }
                catch
                {
                    if (!authorityAccepted)
                        RollbackArmorCandidate();
                    throw;
                }
                break;

            case HostPreparationOperation.ClearSlot:
                if (request.SlotIndex is not { } clearSlot)
                    throw new ArgumentException("ClearSlot requires a slot index.", nameof(request));

                string? clearedCharacterId = null;
                try
                {
                    clearedCharacterId = preparation.GetSelection(seat, clearSlot).CharacterInstanceId;
                }
                catch (InvalidOperationException)
                {
                    clearedCharacterId = null;
                }

                result = preparation.ClearSlot(seat, revision, clearSlot);
                if (result.Accepted && !string.IsNullOrWhiteSpace(clearedCharacterId))
                    characterCollection.ClearLoadout(seat, clearedCharacterId);
                break;

            case HostPreparationOperation.SetPosition:
                if (request.SlotIndex is not { } positionSlot || request.Cell is not { } cell)
                    throw new ArgumentException("SetPosition requires a slot index and battlefield cell.", nameof(request));
                result = preparation.SetPosition(seat, revision, positionSlot, cell);
                break;

            case HostPreparationOperation.ConfigureSkillOrders:
                if (string.IsNullOrWhiteSpace(request.SkillInstanceId) || request.SkillOrders is null)
                    throw new ArgumentException("ConfigureSkillOrders requires a skill instance id and order list.", nameof(request));
                result = preparation.ConfigureSkillOrders(seat, revision, request.SkillInstanceId, request.SkillOrders);
                if (result.Accepted)
                    characterCollection.SaveSkillInventory(seat, preparation.GetSkillInventory(seat));
                break;

            case HostPreparationOperation.Lock:
                result = preparation.Lock(seat, revision);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(request), operation, "Unknown preparation operation.");
        }

        if (result.Accepted)
        {
            var normalizedSelection = operation == HostPreparationOperation.SetSlot && request.SlotIndex is { } recordedSlot
                ? preparation.GetSelection(seat, recordedSlot)
                : null;
            transcript.RecordPrep(operation, request, normalizedSelection);
        }

        return new HostPreparationResponse(operation, result.Accepted, result.Reject, null, snapshot());
    }

}

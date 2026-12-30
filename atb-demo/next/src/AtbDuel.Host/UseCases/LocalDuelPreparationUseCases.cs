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
        PlayerOwnedCharacterProfile? createdCharacter = null;
        ArmorInstance[] createdArmorInstances = [];
        switch (operation)
        {
            case HostPreparationOperation.SetSlot:
                if (request.SlotIndex is not { } setSlot || request.Selection is null)
                    throw new ArgumentException("SetSlot requires a slot index and selection.", nameof(request));
                // Reject stale commands before creating a character or normalizing equipment.
                if (revision != preparation.Revision)
                    return reject(operation, PreparationRejectCode.StaleRevision);

                // Capture before creating/registering any candidate. LocalDuelService holds
                // the aggregate lock through this checkpoint, archive write and rollback.
                var authorityCheckpoint = preparation.CaptureCheckpoint();
                var previousArmorInventory = characterCollection.GetArmorInventory(seat);
                string? createdCharacterId = null;
                var rolledBack = false;

                void RollbackCandidate()
                {
                    if (rolledBack)
                        return;
                    preparation.RestoreCheckpoint(authorityCheckpoint);
                    characterCollection.RestoreArmorInventory(seat, previousArmorInventory);
                    if (createdCharacterId is not null)
                        characterCollection.RemoveUncommittedCharacter(createdCharacterId);
                    rolledBack = true;
                }

                try
                {
                    var selection = request.Selection;
                    PlayerOwnedCharacterProfile ownedCharacter;
                    if (string.IsNullOrWhiteSpace(selection.CharacterInstanceId))
                    {
                        ownedCharacter = characterCollection.Create(seat, selection.RoleId, null, persist: false);
                        createdCharacter = ownedCharacter;
                        createdCharacterId = ownedCharacter.CharacterInstanceId;
                        selection = selection with { CharacterInstanceId = createdCharacterId };
                        preparation.RegisterCharacterProfile(seat, createdCharacterId, ownedCharacter.RoleId, ownedCharacter.Profile!);
                    }
                    else if (!characterCollection.TryGet(seat, selection.CharacterInstanceId, out ownedCharacter))
                    {
                        RollbackCandidate();
                        return reject(operation, PreparationRejectCode.UnknownCharacter);
                    }

                    if (!string.Equals(ownedCharacter.RoleId, selection.RoleId, StringComparison.Ordinal))
                    {
                        RollbackCandidate();
                        return reject(operation, PreparationRejectCode.CharacterRoleMismatch);
                    }

                    // Armor individuals remain staged in memory until the one archive
                    // replacement commits the accepted Authority composition and inventories.
                    selection = characterCollection.PrepareLoadout(seat, selection, persist: false);
                    createdArmorInstances = characterCollection.GetArmorInventory(seat).Instances
                        .Where(armor => !previousArmorInventory.TryGet(armor.Id, out _))
                        .ToArray();
                    foreach (var armorInstanceId in selection.ArmorInstanceIds ?? [])
                    {
                        if (!characterCollection.GetArmorInventory(seat).TryGet(new ArmorInstanceId(armorInstanceId), out var armor))
                            throw new InvalidOperationException($"Prepared armor '{armorInstanceId}' disappeared before Authority registration.");
                        preparation.RegisterArmorProfile(seat, armor.Id.Value, armor.Definition, armor.Profile);
                    }

                    // 被本槽位换下的角色个体：它离开阵容后必须释放自己的
                    // 武器、防具与技能安装，实例才回到可用池。
                    var displacedCharacterId = preparation.GetDeployedCharacterId(seat, setSlot);

                    result = preparation.SetSlot(seat, revision, setSlot, selection);
                    if (result.Accepted)
                    {
                        characterCollection.SaveLoadout(
                            seat,
                            preparation.GetSelection(seat, setSlot),
                            preparation.GetSkillInventory(seat),
                            displacedCharacterId);
                    }
                    else
                    {
                        RollbackCandidate();
                    }
                }
                catch
                {
                    RollbackCandidate();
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

                var clearCheckpoint = preparation.CaptureCheckpoint();
                result = preparation.ClearSlot(seat, revision, clearSlot);
                if (result.Accepted && !string.IsNullOrWhiteSpace(clearedCharacterId))
                {
                    try
                    {
                        characterCollection.ClearLoadout(seat, clearedCharacterId);
                    }
                    catch
                    {
                        preparation.RestoreCheckpoint(clearCheckpoint);
                        throw;
                    }
                }
                break;

            case HostPreparationOperation.SetPosition:
                if (request.SlotIndex is not { } positionSlot || request.Cell is not { } cell)
                    throw new ArgumentException("SetPosition requires a slot index and battlefield cell.", nameof(request));
                result = preparation.SetPosition(seat, revision, positionSlot, cell);
                break;

            case HostPreparationOperation.ConfigureSkillOrders:
                if (string.IsNullOrWhiteSpace(request.SkillInstanceId) || request.SkillOrders is null)
                    throw new ArgumentException("ConfigureSkillOrders requires a skill instance id and order list.", nameof(request));
                var skillCheckpoint = preparation.CaptureCheckpoint();
                result = preparation.ConfigureSkillOrders(seat, revision, request.SkillInstanceId, request.SkillOrders);
                if (result.Accepted)
                {
                    try
                    {
                        characterCollection.SaveSkillInventory(seat, preparation.GetSkillInventory(seat));
                    }
                    catch
                    {
                        preparation.RestoreCheckpoint(skillCheckpoint);
                        throw;
                    }
                }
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
            if (createdCharacter is not null)
                transcript.RecordCharacterCreate(seat, createdCharacter);
            foreach (var armor in createdArmorInstances)
                transcript.RecordArmorCreate(seat, armor);
            transcript.RecordPrep(operation, request, normalizedSelection);
        }

        return new HostPreparationResponse(operation, result.Accepted, result.Reject, null, snapshot());
    }

}

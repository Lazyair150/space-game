using AtbDuel.Authority;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Character-collection application use cases. LocalDuelService owns the lock and supplies the
/// active-session ports; this class owns validation, mutation ordering, rollback and transcript
/// recording for character-individual commands.
/// </summary>
internal static class LocalDuelCharacterUseCases
{
    public static HostWriteResponse CreateCharacter(
        HostCharacterCreateRequest request,
        PreparationSession? preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscript transcript,
        Func<PlayerSide> activeSeat,
        Func<HostStateDto> snapshot)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        if (preparation is null || preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
            throw new InvalidOperationException("Characters can only be added to the active player's collection during preparation.");
        if (request.Revision is not { } revision || revision != preparation.Revision)
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var checkpoint = preparation.CaptureCheckpoint();
        var created = collection.Create(owner, request.RoleId, request.Name, persist: false);
        try
        {
            preparation.RegisterCharacterProfile(owner, created.CharacterInstanceId, created.RoleId, created.Profile!);
            // Commit the character inventory and its Authority profile as one archive replacement.
            collection.SavePendingChanges();
        }
        catch
        {
            collection.RemoveUncommittedCharacter(created.CharacterInstanceId);
            preparation.RestoreCheckpoint(checkpoint);
            throw;
        }

        // Skill instances belong to the seat inventory; creating a character never duplicates them.
        transcript.RecordCharacterCreate(owner, created);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse UpdateCharacterProfile(
        HostCharacterProfileUpdateRequest request,
        PreparationSession? preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscript transcript,
        Func<PlayerSide> activeSeat,
        Func<HostStateDto> snapshot)
    {
        if (preparation is null || preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
            throw new InvalidOperationException("Character profiles can only be edited during preparation.");
        if (request.Revision is not { } revision || revision != preparation.Revision)
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        if (string.IsNullOrWhiteSpace(request.CharacterInstanceId)
            || !collection.TryGet(owner, request.CharacterInstanceId, out var character))
            throw new InvalidOperationException("The target character does not belong to the active player's collection.");
        if (preparation.IsCharacterDeployed(owner, request.CharacterInstanceId))
            throw new InvalidOperationException("Remove the character from the active lineup before editing its intrinsic profile.");

        var previousProfile = character.Profile
            ?? throw new InvalidOperationException("The stored character profile is missing; the collection archive requires migration.");
        var requestedProfile = request.Profile
            ?? throw new ArgumentException("A character instance profile is required.", nameof(request));
        // Authority 先、库存档案后；任一步失败都回滚另一侧，避免跨层状态分叉（TX-02）。
        var checkpoint = preparation.CaptureCheckpoint();
        preparation.RegisterCharacterProfile(owner, character.CharacterInstanceId, character.RoleId, requestedProfile);
        PlayerOwnedCharacterProfile updated;
        try
        {
            updated = collection.UpdateProfile(owner, request.CharacterInstanceId, requestedProfile);
        }
        catch
        {
            preparation.RestoreCheckpoint(checkpoint);
            throw;
        }
        preparation.AdvanceRevisionForExternalMutation();
        transcript.RecordCharacterProfileUpdate(updated.CharacterInstanceId, previousProfile, updated.Profile!);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostCharacterTransferResponse TransferCharacter(
        HostCharacterTransferRequest request,
        PreparationSession? preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscript transcript,
        Func<PlayerSide> activeSeat,
        Func<HostStateDto> snapshot)
    {
        if (preparation is null || preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
            return new HostCharacterTransferResponse(false, "BattleStarted", snapshot());
        if (request.Revision is not { } revision || revision != preparation.Revision)
            return new HostCharacterTransferResponse(false, "StaleRevision", snapshot());
        if (string.IsNullOrWhiteSpace(request.CharacterInstanceId))
            return new HostCharacterTransferResponse(false, "MalformedRequest", snapshot());

        var source = activeSeat();
        var target = source == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
        var ownedBySource = collection.TryGet(source, request.CharacterInstanceId, out var sourceCharacter);
        var ownedByTarget = collection.TryGet(target, request.CharacterInstanceId, out var targetCharacter);
        if (!ownedBySource && !ownedByTarget)
            return new HostCharacterTransferResponse(false, "UnknownCharacter", snapshot());

        var transferredCharacter = sourceCharacter ?? targetCharacter!;
        if (ownedBySource && preparation.IsCharacterDeployed(source, request.CharacterInstanceId))
            return new HostCharacterTransferResponse(false, "CharacterDeployed", snapshot());
        if (ownedByTarget && !ownedBySource)
        {
            // Idempotent replay: the persisted collection may already contain this transfer.
            if (!preparation.IsCharacterDeployed(target, request.CharacterInstanceId))
            {
                try
                {
                    preparation.RegisterCharacterProfile(target, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
                }
                catch (InvalidOperationException) { /* The receiving seat may already be locked. */ }
            }
            if (transcript.Suppress)
                preparation.AdvanceRevisionForExternalMutation();
            return new HostCharacterTransferResponse(true, null, snapshot());
        }

        if (!preparation.UnregisterCharacterProfile(source, request.CharacterInstanceId))
            return new HostCharacterTransferResponse(false, "CharacterProfileMissing", snapshot());

        try
        {
            preparation.RegisterCharacterProfile(target, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
        }
        catch (InvalidOperationException)
        {
            preparation.RegisterCharacterProfile(source, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
            return new HostCharacterTransferResponse(false, "TargetSeatLocked", snapshot());
        }

        try
        {
            collection.TransferOwner(source, target, request.CharacterInstanceId);
        }
        catch
        {
            preparation.UnregisterCharacterProfile(target, request.CharacterInstanceId);
            preparation.RegisterCharacterProfile(source, request.CharacterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
            throw;
        }

        preparation.AdvanceRevisionForExternalMutation();
        transcript.RecordCharacterTransfer(source, target, request.CharacterInstanceId, sourceCharacter?.Loadout);
        return new HostCharacterTransferResponse(true, null, snapshot());
    }
}

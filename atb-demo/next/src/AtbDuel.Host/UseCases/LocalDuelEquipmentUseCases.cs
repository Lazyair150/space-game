using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Application use cases for weapon, armor and skill inventory commands.
/// LocalDuelService supplies the session lock and current session ports; this class owns
/// command validation, inventory/Authority synchronization and transcript sequencing.
/// </summary>
internal static class LocalDuelEquipmentUseCases
{
    private static PreparationSession RequirePreparation(PreparationSession? preparation, string operation)
    {
        if (preparation is null || preparation.Stage is not (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
            throw new InvalidOperationException($"{operation} can only be performed during preparation.");
        return preparation;
    }

    /// <summary>
    /// 修订过期是「输掉版本竞争」，不是请求错误：命令必须以拒绝态返回最新投影，
    /// 让客户端保留未保存的编辑内容并用当前修订号重试，而不是收到 409。
    /// </summary>
    private static bool IsStaleRevision(PreparationSession preparation, long? revision)
        => revision is not { } value || value != preparation.Revision;

    public static HostWriteResponse CreateWeaponInstance(HostWeaponInstanceCreateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Weapons");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var checkpoint = session.CaptureCheckpoint();
        var instance = collection.CreateWeaponInstance(owner, request.DefinitionId, persist: false);
        try
        {
            session.RegisterWeaponProfile(owner, instance.Id.Value, instance.Definition, instance.Profile);
            collection.SavePendingChanges();
        }
        catch
        {
            collection.RemoveWeaponInstance(owner, instance.Id, persist: false);
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordWeaponCreate(owner, instance);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Weapon profiles");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var id = new WeaponInstanceId(request.WeaponInstanceId);
        if (!collection.GetWeaponInventory(owner).TryGet(id, out var existing))
            throw new InvalidOperationException("The target weapon does not belong to the active player's inventory.");
        var previousProfile = existing.Profile;
        var checkpoint = session.CaptureCheckpoint();
        session.RegisterWeaponProfile(owner, existing.Id.Value, existing.Definition,
            request.Profile ?? throw new ArgumentException("A weapon individual profile is required.", nameof(request)));
        WeaponInstance updated;
        try
        {
            updated = collection.UpdateWeaponProfile(owner, id, request.Profile!);
        }
        catch
        {
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordWeaponProfileUpdate(owner, updated.Id.Value, previousProfile, updated.Profile);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Weapons");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var id = new WeaponInstanceId(request.WeaponInstanceId);
        if (!collection.GetWeaponInventory(owner).TryGet(id, out var instance))
            throw new InvalidOperationException("The selected weapon individual is not held by the active player's inventory.");
        var checkpoint = session.CaptureCheckpoint();
        session.UnregisterWeaponProfile(owner, id.Value);
        try
        {
            collection.RemoveWeaponInstance(owner, id);
        }
        catch
        {
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordWeaponDelete(owner, instance);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse CreateArmorInstance(HostArmorInstanceCreateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Armor");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var checkpoint = session.CaptureCheckpoint();
        var instance = collection.CreateArmorInstance(owner, request.DefinitionId, persist: false);
        try
        {
            session.RegisterArmorProfile(owner, instance.Id.Value, instance.Definition, instance.Profile);
            collection.SavePendingChanges();
        }
        catch
        {
            collection.RemoveArmorInstance(owner, instance.Id, persist: false);
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordArmorCreate(owner, instance);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse UpdateArmorProfile(HostArmorProfileUpdateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Armor profiles");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var id = new ArmorInstanceId(request.ArmorInstanceId);
        if (!collection.GetArmorInventory(owner).TryGet(id, out var existing))
            throw new InvalidOperationException("The target armor does not belong to the active player inventory.");
        var previous = existing.Profile;
        var checkpoint = session.CaptureCheckpoint();
        session.RegisterArmorProfile(owner, existing.Id.Value, existing.Definition,
            request.Profile ?? throw new ArgumentException("Armor profile is required.", nameof(request)));
        ArmorInstance updated;
        try
        {
            updated = collection.UpdateArmorProfile(owner, id, request.Profile!);
        }
        catch
        {
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordArmorProfileUpdate(owner, updated.Id.Value, previous, updated.Profile);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse DeleteArmorInstance(HostArmorInstanceDeleteRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Armor");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var id = new ArmorInstanceId(request.ArmorInstanceId);
        if (!collection.GetArmorInventory(owner).TryGet(id, out var instance))
            throw new InvalidOperationException("The selected armor is not held by the active player.");
        var checkpoint = session.CaptureCheckpoint();
        session.UnregisterArmorProfile(owner, id.Value);
        try
        {
            collection.RemoveArmorInstance(owner, id);
        }
        catch
        {
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordArmorDelete(owner, instance);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse CreateSkillInstance(HostSkillInstanceCreateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat,
        Func<HostStateDto> snapshot, IReadOnlyList<SkillDefinition> skillDefinitions)
    {
        var session = RequirePreparation(preparation, "Skill scrolls");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var definition = skillDefinitions.FirstOrDefault(skill =>
            string.Equals(skill.Id, request.DefinitionId, StringComparison.Ordinal));
        if (definition is null)
            throw new ArgumentException($"Unknown skill definition '{request.DefinitionId}'.", nameof(request));

        var library = collection.GetSkillInventory(owner);
        var instance = SkillInventoryFactory.CreateAdditionalInstance(definition, library);
        var updated = library.Add(instance);
        var checkpoint = session.CaptureCheckpoint();
        session.RegisterSkillInventory(owner, updated);
        try
        {
            collection.SaveSkillInventory(owner, updated);
        }
        catch
        {
            session.RestoreCheckpoint(checkpoint);
            throw;
        }
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordSkillCreate(owner, instance);
        return new HostWriteResponse(true, null, snapshot());
    }

    public static HostWriteResponse DeleteSkillInstance(HostSkillInstanceDeleteRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Skill scrolls");
        if (IsStaleRevision(session, request.Revision))
            return new HostWriteResponse(false, HostWriteResponse.StaleRevision, snapshot());

        var owner = activeSeat();
        var skillId = new SkillInstanceId(request.SkillInstanceId);
        var library = collection.GetSkillInventory(owner);
        if (!library.TryGet(skillId, out var instance)
            || !session.ContainsSkillInstance(owner, request.SkillInstanceId))
            throw new InvalidOperationException("The selected skill scroll is not held by the active player's inventory and preparation state.");

        // Authority is the first state transition. The collection store internally
        // rolls back inventory, character installations, weapon slots and registry if
        // its archive replacement fails; restore the Authority checkpoint as well.
        var checkpoint = session.CaptureCheckpoint();
        var result = session.RemoveSkillInstance(owner, request.Revision!.Value, request.SkillInstanceId);
        if (!result.Accepted)
            throw new InvalidOperationException($"Skill scroll removal was rejected: {result.Reject}");
        try
        {
            collection.RemoveSkillInstance(owner, skillId);
        }
        catch
        {
            session.RestoreCheckpoint(checkpoint);
            throw;
        }

        transcript.RecordSkillDelete(owner, instance);
        return new HostWriteResponse(true, null, snapshot());
    }
}

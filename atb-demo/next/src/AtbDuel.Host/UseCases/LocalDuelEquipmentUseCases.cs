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

    private static void RequireRevision(PreparationSession preparation, long? revision)
    {
        if (revision is not { } value || value != preparation.Revision)
            throw new InvalidOperationException("Preparation revision is stale.");
    }

    public static HostStateDto CreateWeaponInstance(HostWeaponInstanceCreateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Weapons");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var instance = collection.CreateWeaponInstance(owner, request.DefinitionId);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordWeaponCreate(owner, instance);
        return snapshot();
    }

    public static HostStateDto UpdateWeaponProfile(HostWeaponProfileUpdateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Weapon profiles");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var id = new WeaponInstanceId(request.WeaponInstanceId);
        if (!collection.GetWeaponInventory(owner).TryGet(id, out var existing))
            throw new InvalidOperationException("The target weapon does not belong to the active player's inventory.");
        var previousProfile = existing.Profile;
        var updated = collection.UpdateWeaponProfile(owner, id, request.Profile
            ?? throw new ArgumentException("A weapon individual profile is required.", nameof(request)));
        session.RegisterWeaponProfile(owner, updated.Id.Value, updated.Definition, updated.Profile);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordWeaponProfileUpdate(owner, updated.Id.Value, previousProfile, updated.Profile);
        return snapshot();
    }

    public static HostStateDto DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Weapons");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var id = new WeaponInstanceId(request.WeaponInstanceId);
        if (!collection.GetWeaponInventory(owner).TryGet(id, out var instance))
            throw new InvalidOperationException("The selected weapon individual is not held by the active player's inventory.");
        collection.RemoveWeaponInstance(owner, id);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordWeaponDelete(owner, instance);
        return snapshot();
    }

    public static HostStateDto CreateArmorInstance(HostArmorInstanceCreateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Armor");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var instance = collection.CreateArmorInstance(owner, request.DefinitionId);
        session.RegisterArmorProfile(owner, instance.Id.Value, instance.Definition, instance.Profile);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordArmorCreate(owner, instance);
        return snapshot();
    }

    public static HostStateDto UpdateArmorProfile(HostArmorProfileUpdateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Armor profiles");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var id = new ArmorInstanceId(request.ArmorInstanceId);
        if (!collection.GetArmorInventory(owner).TryGet(id, out var existing))
            throw new InvalidOperationException("The target armor does not belong to the active player inventory.");
        var previous = existing.Profile;
        var updated = collection.UpdateArmorProfile(owner, id, request.Profile
            ?? throw new ArgumentException("Armor profile is required.", nameof(request)));
        session.RegisterArmorProfile(owner, updated.Id.Value, updated.Definition, updated.Profile);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordArmorProfileUpdate(owner, updated.Id.Value, previous, updated.Profile);
        return snapshot();
    }

    public static HostStateDto DeleteArmorInstance(HostArmorInstanceDeleteRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Armor");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var id = new ArmorInstanceId(request.ArmorInstanceId);
        if (!collection.GetArmorInventory(owner).TryGet(id, out var instance))
            throw new InvalidOperationException("The selected armor is not held by the active player.");
        collection.RemoveArmorInstance(owner, id);
        session.UnregisterArmorProfile(owner, id.Value);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordArmorDelete(owner, instance);
        return snapshot();
    }

    public static HostStateDto CreateSkillInstance(HostSkillInstanceCreateRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat,
        Func<HostStateDto> snapshot, IReadOnlyList<SkillDefinition> skillDefinitions)
    {
        var session = RequirePreparation(preparation, "Skill scrolls");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var definition = skillDefinitions.FirstOrDefault(skill =>
            string.Equals(skill.Id, request.DefinitionId, StringComparison.Ordinal));
        if (definition is null)
            throw new ArgumentException($"Unknown skill definition '{request.DefinitionId}'.", nameof(request));

        var library = collection.GetSkillInventory(owner);
        var instance = SkillInventoryFactory.CreateAdditionalInstance(definition, library);
        var updated = library.Add(instance);
        collection.SaveSkillInventory(owner, updated);
        session.RegisterSkillInventory(owner, updated);
        session.AdvanceRevisionForExternalMutation();
        transcript.RecordSkillCreate(owner, instance);
        return snapshot();
    }

    public static HostStateDto DeleteSkillInstance(HostSkillInstanceDeleteRequest request, PreparationSession? preparation,
        PlayerCharacterCollectionStore collection, HostTranscript transcript, Func<PlayerSide> activeSeat, Func<HostStateDto> snapshot)
    {
        var session = RequirePreparation(preparation, "Skill scrolls");
        RequireRevision(session, request.Revision);
        var owner = activeSeat();
        var skillId = new SkillInstanceId(request.SkillInstanceId);
        var library = collection.GetSkillInventory(owner);
        if (!library.TryGet(skillId, out var instance)
            || !session.ContainsSkillInstance(owner, request.SkillInstanceId))
            throw new InvalidOperationException("The selected skill scroll is not held by the active player's inventory and preparation state.");

        // Persist the seat inventory first. If Authority rejects the removal, restore the instance.
        collection.RemoveSkillInstance(owner, skillId);
        var result = session.RemoveSkillInstance(owner, request.Revision!.Value, request.SkillInstanceId);
        if (!result.Accepted)
        {
            collection.SaveSkillInventory(owner, collection.GetSkillInventory(owner).Add(instance));
            throw new InvalidOperationException($"Skill scroll removal was rejected after persistence: {result.Reject}");
        }

        transcript.RecordSkillDelete(owner, instance);
        return snapshot();
    }
}

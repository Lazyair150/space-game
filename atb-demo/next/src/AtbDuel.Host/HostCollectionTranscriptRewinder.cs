using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 把回放候选库存逆向还原到转录开始前的状态。
/// 这里只处理库存操作的逆序语义，不创建会话、不执行正向转录，也不接触实时库存。
/// </summary>
internal static class HostCollectionTranscriptRewinder
{
    public static void RewindToTranscriptStart(
        PlayerCharacterCollectionStore collection,
        IReadOnlyList<HostTranscriptOperation> operations)
    {
        // Characters created inside the transcript do not exist in a fresh target collection;
        // their reverse operations appear before creation in reverse order and must be skipped.
        var transcriptCreatedCharacters = operations
            .Where(operation => operation.Op == "collection.character.create")
            .Select(operation => operation.CharacterInstanceId)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        foreach (var operation in operations.Reverse())
        {
            if (operation.Op == "collection.character.create")
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript character creation is missing its owner seat.");
                var id = operation.CharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript character creation is missing its individual id.");
                if (collection.TryGet(owner, id, out _))
                    collection.RemoveTranscriptCreatedCharacter(id);
            }
            else if (operation.Op == "collection.transfer")
            {
                var from = operation.FromSeat
                    ?? throw new InvalidOperationException("Transcript character transfer is missing its source seat.");
                var to = operation.ToSeat
                    ?? throw new InvalidOperationException("Transcript character transfer is missing its target seat.");
                var characterId = operation.CharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript character transfer is missing its individual id.");
                if (from == to)
                    throw new InvalidOperationException("Transcript character transfer must change seats.");

                if (collection.TryGet(to, characterId, out _))
                {
                    collection.TransferOwner(to, from, characterId);
                    if (operation.Selection is { } previousComposition)
                        collection.SaveLoadout(from, previousComposition);
                }
                else if (!collection.TryGet(from, characterId, out _) && !transcriptCreatedCharacters.Contains(characterId))
                    throw new InvalidOperationException($"Transcript character '{characterId}' is not owned by either transfer seat.");
            }
            else if (operation.Op == "collection.weapon.delete")
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its owner seat.");
                var instanceId = operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its instance id.");
                var definitionId = operation.WeaponDefinitionId
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its definition id.");
                var library = collection.GetWeaponInventory(owner);
                if (!library.TryGet(new WeaponInstanceId(instanceId), out var existing))
                    collection.CreateWeaponInstance(owner, definitionId, instanceId, operation.WeaponSkillSlotInstanceIds);
                else if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Transcript weapon '{instanceId}' has a conflicting definition while rewinding.");
            }
            else if (operation.Op == "collection.profile.update")
            {
                var characterId = operation.CharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript character profile update is missing its character id.");
                var previousProfile = operation.PreviousCharacterProfile
                    ?? throw new InvalidOperationException("Transcript character profile update is missing its previous profile.");
                var owner = collection.TryGet(PlayerSide.Player0, characterId, out _)
                    ? PlayerSide.Player0
                    : collection.TryGet(PlayerSide.Player1, characterId, out _)
                        ? PlayerSide.Player1
                        : (PlayerSide?)null;
                if (owner is { } profileOwner)
                    collection.UpdateProfile(profileOwner, characterId, previousProfile);
                else if (!transcriptCreatedCharacters.Contains(characterId))
                    throw new InvalidOperationException($"Transcript character '{characterId}' is not present while rewinding its profile.");
            }

            else if (operation.Op == "collection.armor.create")
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript armor creation is missing its owner seat.");
                var id = operation.ArmorInstanceId
                    ?? throw new InvalidOperationException("Transcript armor creation is missing its instance id.");
                var armorId = new ArmorInstanceId(id);
                collection.RemoveTranscriptCreatedArmor(owner, armorId);
            }
            else if (operation.Op == "collection.armor.delete")
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor deletion is missing its owner seat.");
                var id = operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor deletion is missing its instance id.");
                var definitionId = operation.ArmorDefinitionId ?? throw new InvalidOperationException("Transcript armor deletion is missing its definition id.");
                if (!collection.GetArmorInventory(owner).Contains(new ArmorInstanceId(id)))
                {
                    var restored = collection.CreateArmorInstance(owner, definitionId, id);
                    if (operation.ArmorProfile is { } profile) collection.UpdateArmorProfile(owner, restored.Id, profile);
                }
            }
            else if (operation.Op == "collection.armor.profile.update")
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor profile update is missing its owner seat.");
                var id = new ArmorInstanceId(operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor profile update is missing its instance id."));
                var previous = operation.PreviousArmorProfile ?? throw new InvalidOperationException("Transcript armor profile update is missing its previous profile.");
                collection.UpdateArmorProfile(owner, id, previous);
            }
            else if (operation.Op == "collection.weapon.profile.update")
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon profile update is missing its owner seat.");
                var weaponId = new WeaponInstanceId(operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon profile update is missing its weapon id."));
                var previousProfile = operation.PreviousWeaponProfile
                    ?? throw new InvalidOperationException("Transcript weapon profile update is missing its previous profile.");
                collection.UpdateWeaponProfile(owner, weaponId, previousProfile);
            }
            else if (operation.Op == "collection.skill.create")
            {
                var owner = operation.Seat ?? ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
                var instance = operation.SkillInstance
                    ?? throw new InvalidOperationException("Transcript skill creation is missing its instance snapshot.");
                if (!string.Equals(operation.SkillInstanceId, instance.Id.Value, StringComparison.Ordinal))
                    throw new InvalidOperationException("Transcript skill creation identity does not match its instance snapshot.");
                var library = collection.GetSkillInventory(owner);
                if (!library.Contains(instance.Id))
                    throw new InvalidOperationException($"Transcript-created skill scroll '{instance.Id}' is not present in the final collection.");
                collection.RemoveSkillInstance(owner, instance.Id);
            }
            else if (operation.Op == "collection.skill.delete")
            {
                var owner = operation.Seat ?? ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
                var instance = operation.SkillInstance
                    ?? throw new InvalidOperationException("Transcript skill deletion is missing its instance snapshot.");
                if (!string.Equals(operation.SkillInstanceId, instance.Id.Value, StringComparison.Ordinal))
                    throw new InvalidOperationException("Transcript skill deletion identity does not match its instance snapshot.");
                var library = collection.GetSkillInventory(owner);
                if (library.Contains(instance.Id))
                    throw new InvalidOperationException($"Transcript-deleted skill scroll '{instance.Id}' cannot be restored because it is already present.");
                collection.SaveSkillInventory(owner, library.Add(instance.Validate()));
            }
            else if (operation.Op == "collection.skill.transfer")
            {
                var source = operation.SourceCharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its source character.");
                var target = operation.TargetCharacterInstanceId
                    ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its target character.");
                var skillId = new SkillInstanceId(operation.SkillInstanceId
                    ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its scroll identity."));
                var owner = ResolveLegacySkillOwner(collection, source);
                if (!collection.TryGet(owner, target, out _) || !collection.GetSkillInventory(owner).Contains(skillId))
                    throw new InvalidOperationException($"Legacy transcript skill scroll '{skillId}' is not present in the shared seat inventory.");
            }
        }
    }

    public static PlayerSide ResolveLegacySkillOwner(PlayerCharacterCollectionStore collection, string? characterId)
    {
        if (!string.IsNullOrWhiteSpace(characterId))
        {
            if (collection.TryGet(PlayerSide.Player0, characterId, out _)) return PlayerSide.Player0;
            if (collection.TryGet(PlayerSide.Player1, characterId, out _)) return PlayerSide.Player1;
        }
        throw new InvalidOperationException("A legacy skill transcript operation cannot resolve its player-seat owner.");
    }
}

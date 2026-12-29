using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 转录回放经此窄接口访问会话协调器，不复制会话、准备或库存状态。
/// 实现由 LocalDuelService 显式提供，确保只有回放路径能推进这些内部状态。
/// </summary>
internal interface IHostReplayTarget
{
    HostConceptSelection Concepts { get; set; }
    HostContentRuntime Content { get; }
    PlayerCharacterCollectionStore Collection { get; set; }
    PreparationSession? Preparation { get; set; }
    AuthoritySession? Session { get; }
    bool HotSeat { get; }
    PlayerSide ActiveSeat { get; }
    long PreparationRevision { get; }
    PlayerSide ActivePreparationSeat();
    PreparationSession CreatePreparation();
    void RestoreSkillInventories(PreparationSession? preparation, PlayerCharacterCollectionStore collection);
    HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request);
    HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request);
    HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request);
    HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request);
    HostPreparationResponse ApplyPreparation(HostPreparationRequest request);
    HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request);
    HostStateDto Handoff();
}

/// <summary>
/// 转录重放与概念切换后的准备重建。候选库存与准备会话始终与实时状态隔离，
/// 所有命令均经 IHostReplayTarget 的公开用例入口回放；摘要验证成功后才由协调器接管。
/// </summary>
internal static class LocalDuelTranscriptReplayer
{
    public static PreparationSession RebuildPreparation(
        IHostReplayTarget target,
        HostConceptSelection selection,
        IReadOnlyList<HostTranscriptOperation> operations)
    {
        var previous = target.Concepts;
        target.Concepts = selection;
        try
        {
            // 在与实时库存隔离、且已回退到命令转录起点的副本上重建。
            // 如果重放被拒绝，实时库存仍保持最终状态。
            using var candidateCollection = target.Collection.CreateIsolatedCopy(target.Content.Document);
            HostCollectionTranscriptRewinder.RewindToTranscriptStart(candidateCollection, operations);
            var candidate = target.CreatePreparation();
            target.RestoreSkillInventories(candidate, candidateCollection);
            foreach (var operation in operations)
            {
                var seat = StageSeat(candidate.Stage);
                switch (operation.Op)
                {
                    case "concept.select":
                        break;
                    case "collection.character.create":
                        ReplayCharacterCreate(candidate, candidateCollection, operation, StageSeat(candidate.Stage));
                        break;
                    case "collection.character.create":
                        ReplayCharacterCreate(candidate, candidateCollection, operation);
                        break;
                    case "collection.transfer":
                        ReplayCharacterTransfer(
                            candidate,
                            candidateCollection,
                            operation.FromSeat ?? throw new InvalidOperationException("Character transfer is missing its source seat."),
                            operation.ToSeat ?? throw new InvalidOperationException("Character transfer is missing its target seat."),
                            operation.CharacterInstanceId ?? throw new InvalidOperationException("Character transfer is missing its individual id."));
                        break;
                    case "collection.profile.update":
                        ReplayCharacterProfileUpdate(candidate, candidateCollection, operation);
                        break;
                    case "collection.weapon.profile.update":
                        ReplayWeaponProfileUpdate(candidate, candidateCollection, operation);
                        break;
                    case "collection.armor.create":
                    case "collection.armor.delete":
                    case "collection.armor.profile.update":
                        ReplayArmorOperation(candidate, candidateCollection, operation);
                        break;
                    case "collection.skill.create":
                        ReplayCreateSkillInstance(candidate, candidateCollection, operation);
                        break;
                    case "collection.skill.delete":
                        ReplayDeleteSkillInstance(candidate, candidateCollection, operation);
                        break;
                    case "collection.skill.transfer":
                        ReplaySkillInstanceTransfer(candidate, candidateCollection, operation);
                        break;
                    case "prep.setSlot":
                        RequireReplay(candidate.SetSlot(seat, candidate.Revision, operation.SlotIndex!.Value, operation.Selection!).Accepted);
                        break;
                    case "prep.clearSlot":
                        RequireReplay(candidate.ClearSlot(seat, candidate.Revision, operation.SlotIndex!.Value).Accepted);
                        break;
                    case "prep.setPosition":
                        RequireReplay(candidate.SetPosition(seat, candidate.Revision, operation.SlotIndex!.Value, operation.Cell!.Value).Accepted);
                        break;
                    case "prep.configureSkillOrders":
                        RequireReplay(candidate.ConfigureSkillOrders(seat, candidate.Revision, operation.SkillInstanceId!, operation.SkillOrders!).Accepted);
                        break;
                    case "prep.lock":
                        RequireReplay(candidate.Lock(seat, candidate.Revision).Accepted);
                        break;
                }
            }
            return candidate;
        }
        finally
        {
            target.Concepts = previous;
        }
    }


    private static void ReplayWeaponProfileUpdate(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var weaponId = new WeaponInstanceId(operation.WeaponInstanceId
            ?? throw new InvalidOperationException("Transcript weapon profile update is missing its weapon id."));
        var profile = operation.WeaponProfile
            ?? throw new InvalidOperationException("Transcript weapon profile update is missing its profile.");
        var owner = operation.Seat ?? StageSeat(preparation.Stage);
        var updated = collection.UpdateWeaponProfile(owner, weaponId, profile);
        preparation.RegisterWeaponProfile(owner, weaponId.Value, updated.Definition, updated.Profile);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayArmorOperation(PreparationSession preparation, PlayerCharacterCollectionStore collection, HostTranscriptOperation operation)
    {
        var owner = operation.Seat ?? StageSeat(preparation.Stage);
        var rawId = operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor operation is missing its instance id.");
        var id = new ArmorInstanceId(rawId);
        switch (operation.Op)
        {
            case "collection.armor.create":
            {
                var definitionId = operation.ArmorDefinitionId ?? throw new InvalidOperationException("Transcript armor creation is missing its definition id.");
                if (!collection.GetArmorInventory(owner).TryGet(id, out var existing))
                {
                    var created = collection.CreateArmorInstance(owner, definitionId, rawId);
                    preparation.RegisterArmorProfile(owner, created.Id.Value, created.Definition, created.Profile);
                }
                else if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal)) throw new InvalidOperationException("Transcript armor creation conflicts with an existing instance.");
                break;
            }
            case "collection.armor.delete":
                collection.RemoveArmorInstance(owner, id);
                preparation.UnregisterArmorProfile(owner, id.Value);
                break;
            case "collection.armor.profile.update":
            {
                var profile = operation.ArmorProfile ?? throw new InvalidOperationException("Transcript armor profile update is missing its profile.");
                var updated = collection.UpdateArmorProfile(owner, id, profile);
                preparation.RegisterArmorProfile(owner, updated.Id.Value, updated.Definition, updated.Profile);
                break;
            }
        }
        preparation.AdvanceRevisionForExternalMutation();
    }
    private static void ReplayCharacterCreate(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation,
        PlayerSide expectedOwner)
    {
        var owner = operation.Seat
            ?? throw new InvalidOperationException("Transcript character creation is missing its owner seat.");
        var instanceId = operation.CharacterInstanceId
            ?? throw new InvalidOperationException("Transcript character creation is missing its instance id.");
        var roleId = operation.CharacterRoleId
            ?? throw new InvalidOperationException("Transcript character creation is missing its role id.");
        var name = operation.CharacterName
            ?? throw new InvalidOperationException("Transcript character creation is missing its name.");
        var expectedProfile = operation.CharacterProfile
            ?? throw new InvalidOperationException("Transcript character creation is missing its initial profile.");
        if (owner != expectedOwner)
            throw new InvalidOperationException("Transcript character creation does not match the authoritative active seat.");

        PlayerOwnedCharacterProfile created;
        if (collection.TryGet(owner, instanceId, out var existing))
        {
            if (!string.Equals(existing.RoleId, roleId, StringComparison.Ordinal)
                || !string.Equals(existing.Name, name, StringComparison.Ordinal)
                || existing.Profile != expectedProfile)
                throw new InvalidOperationException($"Transcript character '{instanceId}' conflicts with an existing individual.");
            created = existing;
        }
        else
        {
            created = collection.Create(owner, roleId, name, persist: false, instanceId: instanceId);
            if (created.Profile != expectedProfile)
                throw new InvalidOperationException($"Transcript character '{instanceId}' initial profile differs from its recorded definition.");
        }

        preparation.RegisterCharacterProfile(owner, instanceId, roleId, expectedProfile);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayCharacterCreate(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var owner = operation.Seat
            ?? throw new InvalidOperationException("Transcript character creation is missing its owner seat.");
        if (owner != StageSeat(preparation.Stage))
            throw new InvalidOperationException("Transcript character creation does not match the authoritative preparation seat.");
        var instanceId = operation.CharacterInstanceId
            ?? throw new InvalidOperationException("Transcript character creation is missing its instance id.");
        var roleId = operation.CharacterRoleId
            ?? throw new InvalidOperationException("Transcript character creation is missing its role id.");
        var name = operation.CharacterName
            ?? throw new InvalidOperationException("Transcript character creation is missing its name.");
        var expectedProfile = operation.CharacterProfile
            ?? throw new InvalidOperationException("Transcript character creation is missing its initial profile.");

        PlayerOwnedCharacterProfile created;
        if (collection.TryGet(owner, instanceId, out var existing))
        {
            if (!string.Equals(existing.RoleId, roleId, StringComparison.Ordinal)
                || !string.Equals(existing.Name, name, StringComparison.Ordinal)
                || existing.Profile != expectedProfile)
                throw new InvalidOperationException($"Transcript character '{instanceId}' conflicts with an existing individual.");
            created = existing;
        }
        else
        {
            created = collection.Create(owner, roleId, name, persist: false, instanceId: instanceId);
            if (created.Profile != expectedProfile)
                throw new InvalidOperationException($"Transcript character '{instanceId}' initial profile differs from its recorded definition.");
        }

        preparation.RegisterCharacterProfile(owner, instanceId, roleId, expectedProfile);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayCharacterProfileUpdate(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var characterId = operation.CharacterInstanceId
            ?? throw new InvalidOperationException("Transcript character profile update is missing its character id.");
        var profile = operation.CharacterProfile
            ?? throw new InvalidOperationException("Transcript character profile update is missing its profile.");
        var owner = StageSeat(preparation.Stage);
        var updated = collection.UpdateProfile(owner, characterId, profile);
        preparation.RegisterCharacterProfile(owner, characterId, updated.RoleId, updated.Profile!);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayCharacterTransfer(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        PlayerSide from,
        PlayerSide to,
        string characterInstanceId)
    {
        if (from == to)
            throw new InvalidOperationException("A character transfer must target the other seat.");
        if (from != StageSeat(preparation.Stage))
            throw new InvalidOperationException("Character transfer source does not match the preparation stage.");
        if (!collection.TryGet(from, characterInstanceId, out var transferredCharacter))
            throw new InvalidOperationException($"Transferred character '{characterInstanceId}' is not in the recorded source seat.");
        if (preparation.IsCharacterDeployed(from, characterInstanceId))
            throw new InvalidOperationException($"Deployed character '{characterInstanceId}' cannot be transferred.");
        if (!preparation.UnregisterCharacterProfile(from, characterInstanceId))
            throw new InvalidOperationException($"Transferred character '{characterInstanceId}' has no source-seat profile.");
        try
        {
            preparation.RegisterCharacterProfile(to, characterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
        }
        catch
        {
            preparation.RegisterCharacterProfile(from, characterInstanceId, transferredCharacter.RoleId, transferredCharacter.Profile!);
            throw;
        }

        collection.TransferOwner(from, to, characterInstanceId);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static PlayerSide StageSeat(PreparationStage stage) => stage switch
    {
        PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
        PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
        _ => PlayerSide.Player0,
    };

    private static void RequireReplay(bool accepted)
    {
        if (!accepted)
            throw new InvalidOperationException("Accepted preparation commands cannot be replayed under the new concepts.");
    }

    /// <summary>
    /// 将隔离的回放库存回退到转录中角色与技能库存变更发生之前的状态。
    /// 预检期间绝不修改实时库存。
    /// </summary>
    public static void RestoreStartingCollectionState(
        IHostReplayTarget target,
        IReadOnlyList<HostTranscriptOperation> operations)
    {
        HostCollectionTranscriptRewinder.RewindToTranscriptStart(target.Collection, operations);
        target.Preparation = target.CreatePreparation();
        target.RestoreSkillInventories(target.Preparation, target.Collection);
    }

    private static void ReplayCreateSkillInstance(IHostReplayTarget target, HostTranscriptOperation operation)
        => ReplayCreateSkillInstance(
            target.Preparation ?? throw new InvalidOperationException("Skill scroll creation replay requires an active preparation."),
            target.Collection,
            operation);

    private static void ReplayCreateSkillInstance(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var owner = operation.Seat
            ?? HostCollectionTranscriptRewinder.ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
        var instance = operation.SkillInstance
            ?? throw new InvalidOperationException("Transcript skill creation is missing its instance snapshot.");
        if (!string.Equals(operation.SkillInstanceId, instance.Id.Value, StringComparison.Ordinal))
            throw new InvalidOperationException("Transcript skill creation identity does not match its instance snapshot.");

        var library = collection.GetSkillInventory(owner);
        if (library.Contains(instance.Id))
            throw new InvalidOperationException($"Transcript skill scroll '{instance.Id}' already exists in the seat inventory.");
        var updated = library.Add(instance.Validate());
        collection.SaveSkillInventory(owner, updated);
        preparation.RegisterSkillInventory(owner, updated);
        preparation.AdvanceRevisionForExternalMutation();
    }

    private static void ReplayDeleteSkillInstance(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var owner = operation.Seat
            ?? HostCollectionTranscriptRewinder.ResolveLegacySkillOwner(collection, operation.CharacterInstanceId);
        var skillId = operation.SkillInstanceId
            ?? throw new InvalidOperationException("Transcript skill deletion is missing its instance id.");
        var result = preparation.RemoveSkillInstance(owner, preparation.Revision, skillId);
        if (!result.Accepted)
            throw new InvalidOperationException($"Transcript skill deletion was rejected: {result.Reject}");
        collection.RemoveSkillInstance(owner, new SkillInstanceId(skillId));
    }

    private static void ReplaySkillInstanceTransfer(
        PreparationSession preparation,
        PlayerCharacterCollectionStore collection,
        HostTranscriptOperation operation)
    {
        var source = operation.SourceCharacterInstanceId
            ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its source character.");
        var target = operation.TargetCharacterInstanceId
            ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its target character.");
        var skillId = operation.SkillInstanceId
            ?? throw new InvalidOperationException("Transcript legacy skill transfer is missing its scroll identity.");
        var owner = operation.Seat ?? HostCollectionTranscriptRewinder.ResolveLegacySkillOwner(collection, source);
        if (!collection.TryGet(owner, target, out _)
            || !collection.GetSkillInventory(owner).Contains(new SkillInstanceId(skillId)))
            throw new InvalidOperationException($"Legacy transcript skill transfer '{skillId}' cannot be resolved in the seat inventory.");
        // 旧版按角色划分的移交只改变原有库存归属键。Schema 6 已将两侧库存合并为席位库存，
        // 因此回放该操作时不再执行库存实体迁移。
        // 
    }

    public static void ReplayTranscriptOperation(
        IHostReplayTarget target,
        HostTranscriptOperation operation,
        int index)
    {
        switch (operation.Op)
        {
            case "concept.select":
                var ids = operation.Concepts
                    ?? throw new InvalidOperationException($"Transcript concept operation {index} is missing concept ids.");
                var selected = HostConceptCatalog.Resolve(
                    new HostConceptSelectionRequest
                    {
                        Battlefield = ids.GetValueOrDefault(HostConceptCatalog.BattlefieldSlot),
                        PhaseGraph = ids.GetValueOrDefault(HostConceptCatalog.PhaseGraphSlot),
                        Tempo = ids.GetValueOrDefault(HostConceptCatalog.TempoSlot),
                        Visibility = ids.GetValueOrDefault(HostConceptCatalog.VisibilitySlot),
                        RuleSet = ids.GetValueOrDefault(HostConceptCatalog.RuleSetSlot),
                        Protocol = ids.GetValueOrDefault(HostConceptCatalog.ProtocolSlot),
                    },
                    target.Concepts,
                    out var unknownSlot,
                    out var unknownId);
                if (selected is null)
                {
                    throw new InvalidOperationException(
                        $"Transcript concept operation {index} references unknown concept '{unknownId}' for '{unknownSlot}'.");
                }

                RequireTranscriptOperationAccepted(
                    target.ApplyConcepts(new HostConceptSelectionRequest
                    {
                        Revision = target.PreparationRevision,
                        Battlefield = ids.GetValueOrDefault(HostConceptCatalog.BattlefieldSlot),
                        PhaseGraph = ids.GetValueOrDefault(HostConceptCatalog.PhaseGraphSlot),
                        Tempo = ids.GetValueOrDefault(HostConceptCatalog.TempoSlot),
                        Visibility = ids.GetValueOrDefault(HostConceptCatalog.VisibilitySlot),
                        RuleSet = ids.GetValueOrDefault(HostConceptCatalog.RuleSetSlot),
                        Protocol = ids.GetValueOrDefault(HostConceptCatalog.ProtocolSlot),
                    }).Accepted,
                    operation,
                    index);
                break;
            case "collection.character.create":
                ReplayCharacterCreate(
                    target.Preparation ?? throw new InvalidOperationException("Transcript character creation requires preparation."),
                    target.Collection,
                    operation);
                break;
            case "collection.weapon.create":
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon creation is missing its owner seat.");
                var instanceId = operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon creation is missing its instance id.");
                var definitionId = operation.WeaponDefinitionId
                    ?? throw new InvalidOperationException("Transcript weapon creation is missing its definition id.");
                var library = target.Collection.GetWeaponInventory(owner);
                if (library.TryGet(new WeaponInstanceId(instanceId), out var existing))
                {
                    if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                        throw new InvalidOperationException($"Transcript weapon '{instanceId}' already exists with a different definition.");
                }
                else
                {
                    target.Collection.CreateWeaponInstance(owner, definitionId, instanceId, operation.WeaponSkillSlotInstanceIds);
                }
                target.Preparation?.AdvanceRevisionForExternalMutation();
                break;
            }
            case "collection.weapon.delete":
            {
                var owner = operation.Seat
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its owner seat.");
                var instanceId = operation.WeaponInstanceId
                    ?? throw new InvalidOperationException("Transcript weapon deletion is missing its instance id.");
                target.Collection.RemoveWeaponInstance(owner, new WeaponInstanceId(instanceId));
                target.Preparation?.AdvanceRevisionForExternalMutation();
                break;
            }
            case "collection.armor.create":
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor creation is missing its owner seat.");
                var id = operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor creation is missing its instance id.");
                var definitionId = operation.ArmorDefinitionId ?? throw new InvalidOperationException("Transcript armor creation is missing its definition id.");
                if (target.Collection.GetArmorInventory(owner).TryGet(new ArmorInstanceId(id), out var existing))
                {
                    if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                        throw new InvalidOperationException("Transcript armor creation conflicts with an existing instance.");
                }
                else
                {
                    var created = target.Collection.CreateArmorInstance(owner, definitionId, id);
                    target.Preparation?.RegisterArmorProfile(owner, created.Id.Value, created.Definition, created.Profile);
                }
                target.Preparation?.AdvanceRevisionForExternalMutation();
                break;
            }
            case "collection.armor.delete":
            {
                var owner = operation.Seat ?? throw new InvalidOperationException("Transcript armor deletion is missing its owner seat.");
                var id = new ArmorInstanceId(operation.ArmorInstanceId ?? throw new InvalidOperationException("Transcript armor deletion is missing its instance id."));
                target.Collection.RemoveArmorInstance(owner, id);
                target.Preparation?.UnregisterArmorProfile(owner, id.Value);
                target.Preparation?.AdvanceRevisionForExternalMutation();
                break;
            }
            case "collection.armor.profile.update":
                if (operation.Seat is not { } armorSeat || armorSeat != target.ActivePreparationSeat()) throw new InvalidOperationException("Transcript armor profile update does not match the active seat.");
                var armorProfile = operation.ArmorProfile ?? throw new InvalidOperationException("Transcript armor profile update is missing its profile.");
                var updatedArmor = target.Collection.UpdateArmorProfile(armorSeat, new ArmorInstanceId(operation.ArmorInstanceId ?? ""), armorProfile);
                target.Preparation?.RegisterArmorProfile(armorSeat, updatedArmor.Id.Value, updatedArmor.Definition, updatedArmor.Profile);
                target.Preparation?.AdvanceRevisionForExternalMutation(); break;
            case "collection.skill.create":
                ReplayCreateSkillInstance(target, operation);
                break;
            case "collection.skill.delete":
                ReplayDeleteSkillInstance(
                    target.Preparation ?? throw new InvalidOperationException("Skill deletion replay requires preparation."),
                    target.Collection,
                    operation);
                break;
            case "collection.skill.transfer":
                ReplaySkillInstanceTransfer(
                    target.Preparation ?? throw new InvalidOperationException("Skill transfer replay requires preparation."),
                    target.Collection,
                    operation);
                break;
            case "collection.profile.update":
                // The profile-update use case returns the resulting state and throws on rejection.
                // Unlike response DTOs for preparation/transfer, HostStateDto has no Accepted flag.
                target.UpdateCharacterProfile(new HostCharacterProfileUpdateRequest
                {
                    Revision = target.PreparationRevision,
                    CharacterInstanceId = operation.CharacterInstanceId ?? "",
                    Profile = operation.CharacterProfile,
                });
                break;
            case "collection.weapon.profile.update":
                if (operation.Seat is not { } weaponProfileSeat || weaponProfileSeat != target.ActivePreparationSeat())
                    throw new InvalidOperationException($"Transcript weapon profile update {index} does not match the authoritative active seat.");
                // The profile-update use case returns the resulting state and throws on rejection.
                target.UpdateWeaponProfile(new HostWeaponProfileUpdateRequest
                {
                    Revision = target.PreparationRevision,
                    WeaponInstanceId = operation.WeaponInstanceId ?? "",
                    Profile = operation.WeaponProfile,
                });
                break;
            case "collection.transfer":
                if (operation.FromSeat is not { } transferSource || transferSource != target.ActivePreparationSeat())
                    throw new InvalidOperationException($"Transcript character transfer {index} does not match the authoritative active source seat.");
                var expectedTransferTarget = transferSource == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
                if (operation.ToSeat != expectedTransferTarget)
                    throw new InvalidOperationException($"Transcript character transfer {index} does not target the opposite seat.");
                RequireTranscriptOperationAccepted(
                    target.TransferCharacter(new HostCharacterTransferRequest
                    {
                        Revision = target.PreparationRevision,
                        CharacterInstanceId = operation.CharacterInstanceId ?? "",
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.setSlot":
                RequireTranscriptOperationAccepted(
                    target.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.SetSlot,
                        Revision = target.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                        Selection = operation.Selection,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.clearSlot":
                RequireTranscriptOperationAccepted(
                    target.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.ClearSlot,
                        Revision = target.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.setPosition":
                RequireTranscriptOperationAccepted(
                    target.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.SetPosition,
                        Revision = target.PreparationRevision,
                        SlotIndex = operation.SlotIndex,
                        Cell = operation.Cell,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.configureSkillOrders":
                RequireTranscriptOperationAccepted(
                    target.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.ConfigureSkillOrders,
                        Revision = target.PreparationRevision,
                        SkillInstanceId = operation.SkillInstanceId,
                        SkillOrders = operation.SkillOrders,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.lock":
                RequireTranscriptOperationAccepted(
                    target.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.Lock,
                        Revision = target.PreparationRevision,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "handoff":
                if (!target.HotSeat || target.Session is null)
                {
                    throw new InvalidOperationException(
                        $"Transcript operation {index} (handoff) is invalid outside an active hot-seat battle.");
                }

                var previousSeat = target.ActiveSeat;
                target.Handoff();
                if (target.ActiveSeat == previousSeat)
                {
                    throw new InvalidOperationException(
                        $"Transcript operation {index} (handoff) does not match the authoritative pending seat.");
                }

                break;
            case "intent":
                if (operation.Kind is not { } kind)
                {
                    throw new InvalidOperationException($"Transcript intent operation {index} is missing kind.");
                }

                if (operation.Seat is not { } recordedSeat)
                {
                    throw new InvalidOperationException(
                        $"Transcript intent operation {index} is missing seat.");
                }

                if (target.HotSeat && recordedSeat != target.ActiveSeat)
                {
                    throw new InvalidOperationException(
                        $"Transcript intent operation {index} uses seat {recordedSeat} while hot-seat authority is assigned to {target.ActiveSeat}.");
                }

                if (target.Session is null)
                {
                    if (kind != IntentKind.BeginBattle)
                    {
                        throw new InvalidOperationException(
                            $"Transcript operation {index} requires a started battle.");
                    }

                    var began = target.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.BeginBattle,
                        Revision = target.PreparationRevision,
                    });
                    RequireTranscriptOperationAccepted(
                        began.Accepted && began.Ack?.Accepted == true,
                        operation,
                        index);
                    break;
                }

                var ack = target.SubmitForSeat(recordedSeat, new HostIntentRequest
                {
                    Kind = kind,
                    Plan = operation.Plan,
                    UnitId = operation.UnitId,
                    NewTarget = operation.NewTarget,
                }).Ack;
                RequireTranscriptOperationAccepted(ack.Accepted, operation, index);
                break;
            default:
                throw new ArgumentException(
                    $"Unknown transcript operation '{operation.Op}' at {index}.");
        }
    }

    private static void RequireTranscriptOperationAccepted(
        bool accepted,
        HostTranscriptOperation operation,
        int index)
    {
        if (!accepted)
        {
            throw new InvalidOperationException(
                $"Transcript operation {index} ({operation.Op}) was rejected during replay.");
        }
    }}

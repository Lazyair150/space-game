using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 保存并序列化已接受的 Host 命令。该类型只管理转录数据，不执行回放，
/// 也不负责 Host 会话生命周期。
/// </summary>
internal sealed class HostTranscript
{
    private List<HostTranscriptOperation> _operations = [];

    /// <summary>Host 正在回放时为 true；此时不得重复记录已接受命令。</summary>
    public bool Suppress { get; private set; }

    public IReadOnlyList<HostTranscriptOperation> Operations => _operations.ToArray();

    public void BeginReplay()
    {
        Suppress = true;
        _operations.Clear();
    }

    public void EndReplay() => Suppress = false;

    /// <summary>
    /// Replace the transcript with a pre-materialized list. The caller stages the list
    /// before the live-session commit so adoption only performs a non-allocating reference swap.
    /// </summary>
    public void ReplaceOperations(List<HostTranscriptOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        _operations = operations;
    }

    public void RecordPrep(HostPreparationOperation operation, HostPreparationRequest request, PreparationSlotSelection? normalizedSelection = null)
    {
        if (Suppress)
        {
            return;
        }

        var tag = operation switch
        {
            HostPreparationOperation.SetSlot => "prep.setSlot",
            HostPreparationOperation.ClearSlot => "prep.clearSlot",
            HostPreparationOperation.SetPosition => "prep.setPosition",
            HostPreparationOperation.ConfigureSkillOrders => "prep.configureSkillOrders",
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
            Selection: normalizedSelection ?? request.Selection,
            Cell: request.Cell,
            SkillInstanceId: request.SkillInstanceId,
            SkillOrders: request.SkillOrders));
    }

    public void RecordCharacterTransfer(PlayerSide from, PlayerSide to, string characterInstanceId, PreparationSlotSelection? previousComposition = null)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.transfer",
                CharacterInstanceId: characterInstanceId,
                FromSeat: from,
                ToSeat: to,
                Selection: previousComposition));
        }
    }

    public void RecordCharacterCreate(PlayerSide owner, PlayerOwnedCharacterProfile character)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.character.create",
                Seat: owner,
                CharacterInstanceId: character.CharacterInstanceId,
                CharacterRoleId: character.RoleId,
                CharacterName: character.Name,
                CharacterProfile: character.Profile));
        }
    }

    public void RecordCharacterProfileUpdate(
        string characterInstanceId,
        CharacterInstanceProfile previousProfile,
        CharacterInstanceProfile profile)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.profile.update",
                CharacterInstanceId: characterInstanceId,
                CharacterProfile: profile,
                PreviousCharacterProfile: previousProfile));
        }
    }


    public void RecordWeaponProfileUpdate(
        PlayerSide owner,
        string weaponInstanceId,
        WeaponInstanceProfile previousProfile,
        WeaponInstanceProfile profile)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.weapon.profile.update",
                Seat: owner,
                WeaponInstanceId: weaponInstanceId,
                WeaponProfile: profile,
                PreviousWeaponProfile: previousProfile));
        }
    }

    public void RecordWeaponCreate(PlayerSide owner, WeaponInstance instance)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.weapon.create",
                Seat: owner,
                WeaponInstanceId: instance.Id.Value,
                WeaponDefinitionId: instance.Definition.Id));
        }
    }

    public void RecordWeaponDelete(PlayerSide owner, WeaponInstance instance)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.weapon.delete",
                Seat: owner,
                WeaponInstanceId: instance.Id.Value,
                WeaponDefinitionId: instance.Definition.Id,
                WeaponSkillSlotInstanceIds: instance.Skills.Slots.Select(slot => slot.InstalledSkillId?.Value).ToArray()));
        }
    }

    public void RecordArmorCreate(PlayerSide owner, ArmorInstance instance)
    {
        if (!Suppress)
            _operations.Add(new HostTranscriptOperation("collection.armor.create", Seat: owner,
                ArmorInstanceId: instance.Id.Value, ArmorDefinitionId: instance.Definition.Id));
    }

    public void RecordArmorDelete(PlayerSide owner, ArmorInstance instance)
    {
        if (!Suppress)
            _operations.Add(new HostTranscriptOperation("collection.armor.delete", Seat: owner,
                ArmorInstanceId: instance.Id.Value, ArmorDefinitionId: instance.Definition.Id, ArmorProfile: instance.Profile));
    }

    public void RecordArmorProfileUpdate(PlayerSide owner, string armorInstanceId,
        ArmorInstanceProfile previousProfile, ArmorInstanceProfile profile)
    {
        if (!Suppress)
            _operations.Add(new HostTranscriptOperation("collection.armor.profile.update", Seat: owner,
                ArmorInstanceId: armorInstanceId, ArmorProfile: profile, PreviousArmorProfile: previousProfile));
    }

    public void RecordSkillCreate(PlayerSide owner, SkillInstance instance)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.skill.create",
                SkillInstanceId: instance.Id.Value,
                SkillInstance: instance,
                Seat: owner));
        }
    }

    public void RecordSkillDelete(PlayerSide owner, SkillInstance instance)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.skill.delete",
                SkillInstanceId: instance.Id.Value,
                SkillInstance: instance,
                Seat: owner));
        }
    }

    public void RecordSkillTransfer(string sourceCharacterInstanceId, string targetCharacterInstanceId, string skillInstanceId)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation(
                "collection.skill.transfer",
                SkillInstanceId: skillInstanceId,
                SourceCharacterInstanceId: sourceCharacterInstanceId,
                TargetCharacterInstanceId: targetCharacterInstanceId));
        }
    }

    public void RecordConcepts(IReadOnlyDictionary<string, string> ids)
    {
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation("concept.select", Concepts: ids));
        }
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
        if (!Suppress)
        {
            _operations.Add(new HostTranscriptOperation("handoff"));
        }
    }

    public HostTranscriptDto Export(
        string format,
        string apiVersion,
        string contentVersion,
        string contentHash,
        ulong seed,
        bool hotSeat,
        string digest)
        => new(
            format,
            apiVersion,
            contentVersion,
            contentHash,
            seed,
            hotSeat,
            Operations,
            digest);
}

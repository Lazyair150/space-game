using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

public sealed partial class PreparationSession
{
    /// <summary>
    /// 保存一个阵容槽位：角色个体、两个武器个体（允许使用相同模板，
    /// 但不允许重复使用同一武器个体）、生产器/工作台，以及安装在
    /// 角色/当前武器/备用武器槽位中的具体技能个体。若技能已安装在
    /// 同一席位的其他槽位，则会立即从原槽位移出。
    /// </summary>
    public PreparationCommandResult SetSlot(
        PlayerSide seat,
        long expectedRevision,
        int slotIndex,
        PreparationSlotSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        if (!_roles.TryGetValue(selection.RoleId ?? string.Empty, out var role))
        {
            return Reject(PreparationRejectCode.UnknownRole);
        }

        var seatIndex = SeatIndex(seat);
        var characterInstanceId = selection.CharacterInstanceId?.Trim();
        if (string.IsNullOrWhiteSpace(characterInstanceId))
        {
            return Reject(PreparationRejectCode.UnknownCharacter);
        }
        var effectiveRole = _characterProfiles[seatIndex].TryGetValue(characterInstanceId, out var profile)
            ? profile.ApplyTo(role)
            : role;

        // 武器 ID 为空是合法状态：角色在该槽位不装备武器。
        // 非空 ID 必须能解析到已知模板，并符合该角色个体可编辑的
        // 武器类别限制。候选投影也会呈现相同规则。
        var current = FindWeapon(selection.CurrentWeaponId, out var currentWeaponReject);
        if (currentWeaponReject is not null)
        {
            return Reject(currentWeaponReject.Value);
        }
        if (current is not null
            && !effectiveRole.WeaponCategories.Contains(current.Category, StringComparer.Ordinal))
        {
            return Reject(PreparationRejectCode.WeaponNotAllowed);
        }

        var reserve = FindWeapon(selection.ReserveWeaponId, out var reserveWeaponReject);
        if (reserveWeaponReject is not null)
        {
            return Reject(reserveWeaponReject.Value);
        }
        if (reserve is not null
            && !effectiveRole.WeaponCategories.Contains(reserve.Category, StringComparer.Ordinal))
        {
            return Reject(PreparationRejectCode.WeaponNotAllowed);
        }

        if (!PreparationLoadoutValidator.TryResolveLoadout(_content, effectiveRole, selection, out var producers, out var workbenches))
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        string? currentWeaponInstanceId = current is null
            ? null
            : string.IsNullOrWhiteSpace(selection.CurrentWeaponInstanceId)
                ? $"weapon:{Guid.NewGuid():N}"
                : selection.CurrentWeaponInstanceId.Trim();
        string? reserveWeaponInstanceId = reserve is null
            ? null
            : string.IsNullOrWhiteSpace(selection.ReserveWeaponInstanceId)
                ? $"weapon:{Guid.NewGuid():N}"
                : selection.ReserveWeaponInstanceId.Trim();
        if (currentWeaponInstanceId is not null
            && reserveWeaponInstanceId is not null
            && string.Equals(currentWeaponInstanceId, reserveWeaponInstanceId, StringComparison.Ordinal))
        {
            return Reject(PreparationRejectCode.DuplicateWeapon);
        }

        var deployments = _deployments[seatIndex];
        for (var i = 0; i < deployments.Length; i++)
        {
            if (i == slotIndex || deployments[i] is not { } otherId)
            {
                continue;
            }

            if (string.Equals(otherId, characterInstanceId, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateCharacter);
            }

            var other = _compositions[seatIndex][otherId];
            // 角色模板是可重复使用的原型，不是唯一阵容身份。不同角色个体
            // 可以引用同一个角色模板；只有重复使用同一角色个体才会被拒绝。
            if (WeaponsClash(other, currentWeaponInstanceId) || WeaponsClash(other, reserveWeaponInstanceId))
            {
                return Reject(PreparationRejectCode.DuplicateWeapon);
            }
        }

        // 本槽位原有的角色个体即将下线：它此前占用的武器、防具与技能安装
        // 必须在本次提交中一并释放。否则这些引用会变成没有宿主的幽灵组成，
        // 让后续角色永远无法装备同一实例（误报「已被其它角色装备」）。
        var displacedCharacterId = deployments[slotIndex];
        var displacedComposition = displacedCharacterId is not null
            && _compositions[seatIndex].TryGetValue(displacedCharacterId, out var existing)
            ? existing
            : null;

        static bool WeaponsClash(Composition other, string? instanceId)
            => instanceId is not null
               && (string.Equals(other.CurrentWeaponInstanceId, instanceId, StringComparison.Ordinal)
                   || string.Equals(other.ReserveWeaponInstanceId, instanceId, StringComparison.Ordinal));

        var armorInstanceIds = (selection.ArmorInstanceIds ?? []).ToArray();
        IReadOnlyList<string> armorIds;
        if (selection.ArmorInstanceIds is not null)
        {
            var resolvedArmorIds = new List<string>(armorInstanceIds.Length);
            var seenArmorInstances = new HashSet<string>(StringComparer.Ordinal);
            foreach (var instanceId in armorInstanceIds)
            {
                if (string.IsNullOrWhiteSpace(instanceId)
                    || !seenArmorInstances.Add(instanceId)
                    || !_armorProfiles[seatIndex].TryGetValue(instanceId, out var armorProfile))
                    return Reject(PreparationRejectCode.UnknownArmor);
                resolvedArmorIds.Add(armorProfile.Definition.Id);
            }
            armorIds = resolvedArmorIds;
        }
        else
        {
            armorIds = selection.ArmorIds ?? effectiveRole.Defaults?.ArmorIds ?? [];
        }

        var seenArmors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var armorId in armorIds)
        {
            if (string.IsNullOrWhiteSpace(armorId))
            {
                return Reject(PreparationRejectCode.UnknownArmor);
            }
            if (!seenArmors.Add(armorId))
            {
                return Reject(PreparationRejectCode.DuplicateArmor);
            }
            if (!_armors.ContainsKey(armorId))
            {
                return Reject(PreparationRejectCode.UnknownArmor);
            }
        }

        if (!PreparationSkillAssignmentValidator.TryResolve(
                _skillInventories[seatIndex],
                effectiveRole,
                current,
                reserve,
                selection,
                out var characterSkillIds,
                out var currentWeaponSkillIds,
                out var reserveWeaponSkillIds,
                out var skillReject))
        {
            return Reject(skillReject);
        }

        // 同一席位库存中的一个技能个体，只能安装到一个角色或武器
        // 槽位中；不能通过分配给另一个宿主来复制同一技能实例。
        // 占用口径只统计仍然在编的角色个体：正在被本槽位换下的角色会在
        // 本次提交中释放其全部安装，因此不构成冲突。
        var installedElsewhere = _compositions[seatIndex].Values
            .Where(item => !string.Equals(item.CharacterInstanceId, characterInstanceId, StringComparison.Ordinal))
            .Where(item => displacedComposition is null
                || !string.Equals(item.CharacterInstanceId, displacedComposition.CharacterInstanceId, StringComparison.Ordinal))
            .SelectMany(item => item.AllSkillIds)
            .ToHashSet();
        if (characterSkillIds.Concat(currentWeaponSkillIds).Concat(reserveWeaponSkillIds)
            .Any(installedElsewhere.Contains))
            return Reject(PreparationRejectCode.SkillAlreadyInstalled);
        var armorInstalledElsewhere = _compositions[seatIndex].Values
            .Where(item => !string.Equals(item.CharacterInstanceId, characterInstanceId, StringComparison.Ordinal))
            .Where(item => displacedComposition is null
                || !string.Equals(item.CharacterInstanceId, displacedComposition.CharacterInstanceId, StringComparison.Ordinal))
            .SelectMany(item => item.ArmorInstanceIds)
            .ToHashSet(StringComparer.Ordinal);
        if (armorInstanceIds.Any(armorInstalledElsewhere.Contains))
            return Reject(PreparationRejectCode.DuplicateArmor);

        _compositions[seatIndex][characterInstanceId] = new Composition(
            characterInstanceId,
            role.Id,
            current?.Id,
            reserve?.Id,
            currentWeaponInstanceId,
            reserveWeaponInstanceId,
            producers,
            workbenches,
            characterSkillIds,
            currentWeaponSkillIds,
            reserveWeaponSkillIds,
            armorIds,
            armorInstanceIds);
        _deployments[seatIndex][slotIndex] = characterInstanceId;

        // 被换下的角色个体离开阵容：删除它残留的组成关系，
        // 使其武器、防具与技能安装立即回到可用池。
        if (displacedComposition is not null
            && !string.Equals(displacedComposition.CharacterInstanceId, characterInstanceId, StringComparison.Ordinal))
        {
            _compositions[seatIndex].Remove(displacedComposition.CharacterInstanceId);
        }

        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }
}

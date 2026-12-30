using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

public sealed partial class PreparationSession
{

    /// <summary>席位开始准备草稿前，恢复该席位的完整库存。</summary>
    public void RestoreSkillInventory(PlayerSide seat, SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex].Any(id => id is not null))
            throw new InvalidOperationException("Skill inventory can only be restored before the seat begins its draft.");
        var otherSeatIds = _skillInventories[1 - seatIndex].Instances.Select(instance => instance.Id).ToHashSet();
        if (inventory.Instances.Any(instance => otherSeatIds.Contains(instance.Id)))
            throw new InvalidOperationException("A skill instance identity cannot be owned by more than one seat.");
        _skillInventories[seatIndex] = inventory;
    }

    /// <summary>旧数据迁移适配器：将原先按角色划分的技能库合并为一个席位库存。</summary>
    public void RestoreSkillLibraries(PlayerSide seat, IReadOnlyDictionary<string, SkillLibrary> libraries)
    {
        ArgumentNullException.ThrowIfNull(libraries);
        var instances = libraries.Values.SelectMany(library => library.Instances)
            .GroupBy(instance => instance.Id).Select(group => group.First()).ToArray();
        RestoreSkillInventory(seat, new SkillLibrary(instances));
    }

    /// <summary>席位处于准备阶段时，注册一个角色个体已持久化的本体 Profile。</summary>
    public void RegisterCharacterProfile(
        PlayerSide seat,
        string characterInstanceId,
        string roleId,
        CharacterInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a profile.", nameof(characterInstanceId));
        if (!_roles.TryGetValue(roleId, out var role))
            throw new ArgumentException($"Unknown role template '{roleId}'.", nameof(roleId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Character profiles can only be registered while the seat is drafting.");
        var normalized = profile.Validate(
            role,
            _content.Shapes,
            _content.WeaponCategories.Select(category => category.Id).ToArray());
        _characterProfiles[seatIndex][characterInstanceId] = normalized;
    }


    /// <summary>注册席位库存中一个可编辑武器个体的 Profile，供准备编译使用。</summary>
    public void RegisterWeaponProfile(
        PlayerSide seat,
        string weaponInstanceId,
        WeaponDefinition definition,
        WeaponInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(weaponInstanceId))
            throw new ArgumentException("A weapon instance id is required for a profile.", nameof(weaponInstanceId));
        if (!_weapons.TryGetValue(definition.Id, out var known) || !ContentDefinitionFingerprint.StructurallyEqual(known, definition))
            throw new ArgumentException($"Unknown weapon definition '{definition.Id}'.", nameof(definition));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Weapon profiles can only be registered while the seat is drafting.");
        _weaponProfiles[seatIndex][weaponInstanceId] = profile.Validate(definition);
    }


    /// <summary>注册席位库存中一个防具个体的 Profile，供准备编译使用。</summary>
    public void RegisterArmorProfile(
        PlayerSide seat,
        string armorInstanceId,
        ArmorDefinition definition,
        ArmorInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(armorInstanceId))
            throw new ArgumentException("An armor instance id is required for a profile.", nameof(armorInstanceId));
        if (!_armors.TryGetValue(definition.Id, out var known) || !ContentDefinitionFingerprint.StructurallyEqual(known, definition))
            throw new ArgumentException($"Unknown armor definition '{definition.Id}'.", nameof(definition));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Armor profiles can only be registered while the seat is drafting.");

        var otherSeatIndex = 1 - seatIndex;
        if (_armorProfiles[otherSeatIndex].ContainsKey(armorInstanceId))
            throw new InvalidOperationException($"Armor instance '{armorInstanceId}' is already registered to the other seat.");
        if (_armorProfiles[seatIndex].TryGetValue(armorInstanceId, out var existing)
            && !ContentDefinitionFingerprint.StructurallyEqual(existing.Definition, definition))
        {
            throw new ArgumentException(
                $"Armor instance '{armorInstanceId}' cannot be rebound to a different armor definition.",
                nameof(definition));
        }

        _armorProfiles[seatIndex][armorInstanceId] = new ArmorProfileRegistration(definition, profile.Validate(definition));
    }

    /// <summary>武器个体从席位库存删除时，释放该席位对其身份与定义的注册。</summary>
    public bool UnregisterWeaponProfile(PlayerSide seat, string weaponInstanceId)
    {
        if (string.IsNullOrWhiteSpace(weaponInstanceId))
            throw new ArgumentException("A weapon instance id is required for a profile.", nameof(weaponInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Weapon profiles can only be removed while the seat is drafting.");
        if (_compositions[seatIndex].Values.Any(composition =>
            composition.CurrentWeaponInstanceId == weaponInstanceId
            || composition.ReserveWeaponInstanceId == weaponInstanceId))
        {
            throw new InvalidOperationException(
                $"Weapon instance '{weaponInstanceId}' cannot be unregistered while it is installed in a character composition.");
        }
        return _weaponProfiles[seatIndex].Remove(weaponInstanceId);
    }

    /// <summary>防具个体从席位库存删除时，释放该席位对其身份与定义的注册。</summary>
    public bool UnregisterArmorProfile(PlayerSide seat, string armorInstanceId)
    {
        if (string.IsNullOrWhiteSpace(armorInstanceId))
            throw new ArgumentException("An armor instance id is required for a profile.", nameof(armorInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Armor profiles can only be removed while the seat is drafting.");
        if (_compositions[seatIndex].Values.Any(composition =>
            composition.ArmorInstanceIds.Contains(armorInstanceId, StringComparer.Ordinal)))
        {
            throw new InvalidOperationException(
                $"Armor instance '{armorInstanceId}' cannot be unregistered while it is installed in a character composition.");
        }
        return _armorProfiles[seatIndex].Remove(armorInstanceId);
    }

    /// <summary>角色所有权移交时，从原席位移除该角色的 Profile 注册。</summary>
    public bool UnregisterCharacterProfile(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a profile.", nameof(characterInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Character profiles can only be removed while the seat is drafting.");
        return _characterProfiles[seatIndex].Remove(characterInstanceId);
    }

    /// <summary>席位处于准备阶段时，替换该席位拥有的技能库存。</summary>
    public void RegisterSkillInventory(PlayerSide seat, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Skill inventories can only be changed while the seat is drafting.");
        var otherIds = _skillInventories[1 - seatIndex].Instances.Select(instance => instance.Id).ToHashSet();
        if (library.Instances.Any(instance => otherIds.Contains(instance.Id)))
            throw new InvalidOperationException("A skill instance identity cannot be owned by more than one seat.");
        _skillInventories[seatIndex] = library;
    }

    /// <summary>旧调用方兼容适配器；技能库存归席位所有，不归某个角色所有。</summary>
    public void RegisterCharacterSkillLibrary(PlayerSide seat, string characterInstanceId, SkillLibrary library)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character context is required.", nameof(characterInstanceId));
        RegisterSkillInventory(seat, library);
    }

    /// <summary>角色移交不会转移或注销玩家独立拥有的技能库存。</summary>
    public bool UnregisterCharacterSkillLibrary(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character context is required.", nameof(characterInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Skill inventories can only be changed while the seat is drafting.");
        return true;
    }

    public bool IsCharacterDeployed(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            return false;
        var seatIndex = SeatIndex(seat);
        return _deployments[seatIndex].Any(id => string.Equals(id, characterInstanceId, StringComparison.Ordinal));
    }

    /// <summary>
    /// 返回某个阵容槽位当前占据的角色个体身份；槽位为空时返回 null。
    /// Host 用它识别被换下线的角色，从而同步释放该角色的组成关系。
    /// </summary>
    public string? GetDeployedCharacterId(PlayerSide seat, int slotIndex)
    {
        var seatIndex = SeatIndex(seat);
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex])
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        return _deployments[seatIndex][slotIndex];
    }

    public bool ContainsSkillInstance(PlayerSide seat, string skillInstanceId)
        => !string.IsNullOrWhiteSpace(skillInstanceId)
            && _skillInventories[SeatIndex(seat)].Contains(new SkillInstanceId(skillInstanceId));

    /// <summary>旧版适配器：报告技能是否属于席位库存，不将其解释为角色所有。</summary>
    public bool TryResolveSkillLibraryOwner(PlayerSide seat, string skillInstanceId, out string characterInstanceId)
    {
        characterInstanceId = string.Empty;
        return ContainsSkillInstance(seat, skillInstanceId);
    }
}

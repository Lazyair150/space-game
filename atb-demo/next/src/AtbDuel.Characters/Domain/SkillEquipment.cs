namespace AtbDuel.Characters;

/// <summary>一个具体战斗角色的稳定身份，与其引用的角色内容定义相互独立。</summary>
public readonly record struct RoleInstanceId(string Value)
{
    public override string ToString() => Value;
}

/// <summary>一个具体宿主上某个安装槽位的稳定地址。</summary>
public sealed record SkillSlotAddress(string OwnerInstanceId, string SlotId)
{
    public override string ToString() => $"{OwnerInstanceId}/{SlotId}";
}

public sealed record SkillSlotView(
    string Id,
    SkillKind Kind,
    SkillInstanceId? InstalledSkillId)
{
    /// <summary>已安装技能个体的身份句柄；槽位为空时为 null。</summary>
    public ConceptRef? Member => InstalledSkillId is { } id
        ? new ConceptRef(ConceptKind.Skill, id.Value)
        : null;
}

public enum SkillSlotRejectCode
{
    None = 0,
    SlotNotFound = 1,
    SlotOccupied = 2,
    SkillNotFound = 3,
    SkillKindMismatch = 4,
    SkillAlreadyInstalled = 5,
    SkillNotInstalled = 6,
}

public sealed record SkillSlotChangeResult(
    bool Accepted,
    SkillSlotRejectCode Reject,
    SkillSlotView? Slot,
    SkillSlotAddress? ExistingInstallation = null)
{
    public static SkillSlotChangeResult Rejected(
        SkillSlotRejectCode reject,
        SkillSlotView? slot = null,
        SkillSlotAddress? existing = null) =>
        new(false, reject, slot, existing);
}

/// <summary>
/// 席位级统一安装账本。同一席位内的所有角色槽位和武器槽位
/// 共用此注册表，因此一个 SkillInstanceId 最多只能安装在一个槽位中。
/// 在已占用槽位安装其他技能时，会先移出原实例；
/// 若安装的实例已在其他槽位，则由准备流程执行移动（先清除来源槽位）。
/// </summary>
public sealed class SkillInstallationRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<SkillInstanceId, SkillSlotAddress> _installations = [];

    public bool IsInstalled(SkillInstanceId skillId)
    {
        lock (_gate)
            return _installations.ContainsKey(skillId);
    }

    public bool TryGetInstallation(SkillInstanceId skillId, out SkillSlotAddress address)
    {
        lock (_gate)
            return _installations.TryGetValue(skillId, out address!);
    }

    internal bool TryInstall(SkillInstanceId skillId, SkillSlotAddress address, out SkillSlotAddress? existing)
    {
        lock (_gate)
        {
            if (_installations.TryGetValue(skillId, out var current))
            {
                existing = current;
                return false;
            }

            _installations.Add(skillId, address);
            existing = null;
            return true;
        }
    }

    internal bool TryUninstall(SkillInstanceId skillId, SkillSlotAddress address)
    {
        lock (_gate)
        {
            if (!_installations.TryGetValue(skillId, out var current) || current != address)
                return false;

            return _installations.Remove(skillId);
        }
    }
}

/// <summary>
/// 由一个具体角色或武器个体拥有的固定容量、类型受限的技能槽集合。
/// 一个技能个体在任意时刻只能处于一个位置：席位库存或
/// 某一个安装槽位。移动技能时会立即清除原槽位，绝不复制个体。
/// </summary>
public sealed class SkillSlotCollection
{
    private readonly object _gate = new();
    private readonly SkillSlotView[] _slots;

    public SkillSlotCollection(
        string ownerInstanceId,
        SkillKind acceptedKind,
        int capacity,
        SkillInstallationRegistry registry)
    {
        if (string.IsNullOrWhiteSpace(ownerInstanceId))
            throw new ArgumentException("A concrete owner instance id is required.", nameof(ownerInstanceId));
        if (capacity < 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Skill slot capacity cannot be negative.");

        OwnerInstanceId = ownerInstanceId;
        AcceptedKind = acceptedKind;
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _slots = Enumerable.Range(0, capacity)
            .Select(index => new SkillSlotView($"skill-slot:{index + 1}", acceptedKind, null))
            .ToArray();
    }

    public string OwnerInstanceId { get; }
    public SkillKind AcceptedKind { get; }
    public SkillInstallationRegistry Registry { get; }
    public int Capacity => _slots.Length;

    public IReadOnlyList<SkillSlotView> Slots
    {
        get
        {
            lock (_gate)
                return Array.AsReadOnly(_slots.ToArray());
        }
    }

    public SkillSlotChangeResult Install(int slotIndex, SkillInstanceId skillId, SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        lock (_gate)
        {
            if (!TryGetSlot(slotIndex, out var slot))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SlotNotFound);
            if (slot.InstalledSkillId is not null)
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SlotOccupied, slot);
            if (!inventory.TryGet(skillId, out var instance))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillNotFound, slot);
            if (instance.Kind != AcceptedKind)
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillKindMismatch, slot);

            var address = Address(slot);
            if (!Registry.TryInstall(skillId, address, out var existing))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillAlreadyInstalled, slot, existing);

            _slots[slotIndex] = slot with { InstalledSkillId = skillId };
            return new SkillSlotChangeResult(true, SkillSlotRejectCode.None, _slots[slotIndex]);
        }
    }

    /// <summary>原子替换槽位引用，同时保留新旧两个库存个体。</summary>
    public SkillSlotChangeResult Replace(int slotIndex, SkillInstanceId skillId, SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        lock (_gate)
        {
            if (!TryGetSlot(slotIndex, out var slot))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SlotNotFound);
            if (!inventory.TryGet(skillId, out var replacement))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillNotFound, slot);
            if (replacement.Kind != AcceptedKind)
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillKindMismatch, slot);
            if (slot.InstalledSkillId == skillId)
                return new SkillSlotChangeResult(true, SkillSlotRejectCode.None, slot);

            var address = Address(slot);
            if (!Registry.TryInstall(skillId, address, out var existing))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillAlreadyInstalled, slot, existing);

            if (slot.InstalledSkillId is { } previousId && !Registry.TryUninstall(previousId, address))
            {
                Registry.TryUninstall(skillId, address);
                throw new InvalidOperationException(
                    $"Skill installation ledger is inconsistent for '{previousId}' at '{address}'.");
            }

            _slots[slotIndex] = slot with { InstalledSkillId = skillId };
            return new SkillSlotChangeResult(true, SkillSlotRejectCode.None, _slots[slotIndex]);
        }
    }

    public SkillSlotChangeResult Uninstall(int slotIndex)
    {
        lock (_gate)
        {
            if (!TryGetSlot(slotIndex, out var slot))
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SlotNotFound);
            if (slot.InstalledSkillId is not { } skillId)
                return SkillSlotChangeResult.Rejected(SkillSlotRejectCode.SkillNotInstalled, slot);

            if (!Registry.TryUninstall(skillId, Address(slot)))
                throw new InvalidOperationException(
                    $"Skill installation ledger is inconsistent for '{skillId}' at '{Address(slot)}'.");

            _slots[slotIndex] = slot with { InstalledSkillId = null };
            return new SkillSlotChangeResult(true, SkillSlotRejectCode.None, _slots[slotIndex]);
        }
    }

    /// <summary>将安装引用解析回公开库存中对应的确切技能对象。</summary>
    public IReadOnlyList<SkillInstance> ResolveInstalled(SkillLibrary inventory)
        => ResolveInstallations(inventory).Select(installation => installation.Skill).ToArray();

    /// <summary>将已安装槽位解析为一等装配关系。</summary>
    public IReadOnlyList<SkillInstallation> ResolveInstallations(SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        lock (_gate)
        {
            var result = new List<SkillInstallation>();
            foreach (var slot in _slots)
            {
                if (slot.InstalledSkillId is not { } id)
                    continue;
                if (!inventory.TryGet(id, out var instance))
                    throw new InvalidOperationException(
                        $"Installed skill '{id}' is missing from the public inventory.");
                result.Add(new SkillInstallation(slot.Id, instance));
            }

            return Array.AsReadOnly(result.ToArray());
        }
    }

    private bool TryGetSlot(int index, out SkillSlotView slot)
    {
        if (index < 0 || index >= _slots.Length)
        {
            slot = null!;
            return false;
        }

        slot = _slots[index];
        return true;
    }

    private SkillSlotAddress Address(SkillSlotView slot) => new(OwnerInstanceId, slot.Id);
}

/// <summary>
/// 一个完整的战斗就绪角色个体。它组合角色模板属性、
/// 角色资源域、角色技能槽以及两个具体武器个体。
/// 两个武器槽可以引用同一模板的不同个体；
/// 但必须是不同个体，因为同一个武器个体不能同时占据两个槽位。
/// </summary>
public sealed class RoleInstance
{
    private readonly WeaponInstance? _weaponSlot1;
    private readonly WeaponInstance? _weaponSlot2;
    private int _currentWeaponInstanceOrdinal = 1;

    public RoleInstance(
        RoleInstanceId id,
        RoleCoreDefinition definition,
        CharacterDomain? resourceSystem,
        WeaponInstance? currentWeapon,
        WeaponInstance? reserveWeapon,
        SkillInstallationRegistry registry,
        IReadOnlyList<ArmorEquipment>? armors = null)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("Role instance id is required.", nameof(id));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        ResourceSystem = resourceSystem;
        ArgumentNullException.ThrowIfNull(registry);

        if (currentWeapon is not null && reserveWeapon is not null && currentWeapon.Id == reserveWeapon.Id)
            throw new ArgumentException("Current and reserve weapon slots must reference two distinct weapon individuals.");
        if (currentWeapon is not null && !ReferenceEquals(currentWeapon.Skills.Registry, registry)
            || reserveWeapon is not null && !ReferenceEquals(reserveWeapon.Skills.Registry, registry))
            throw new ArgumentException("Role and weapon skill slots must share one installation registry.", nameof(registry));
        Id = id;
        _weaponSlot1 = currentWeapon;
        _weaponSlot2 = reserveWeapon;
        Skills = new SkillSlotCollection(
            $"role:{id.Value}",
            SkillKind.Character,
            definition.SkillSlotCapacity,
            registry);
        Armors = FreezeArmorEquipment(armors);
    }

    private static IReadOnlyList<ArmorEquipment> FreezeArmorEquipment(IReadOnlyList<ArmorEquipment>? armors)
    {
        if (armors is not { Count: > 0 })
            return Array.Empty<ArmorEquipment>();

        var slots = new HashSet<string>(StringComparer.Ordinal);
        var instances = new HashSet<ArmorInstanceId>();
        var snapshot = new ArmorEquipment[armors.Count];
        for (var index = 0; index < armors.Count; index++)
        {
            var equipment = armors[index]
                ?? throw new ArgumentException("Role armor composition cannot contain a null relation.", nameof(armors));
            equipment.Validate();

            if (!slots.Add(equipment.SlotId))
                throw new ArgumentException($"Armor slot '{equipment.SlotId}' is assigned more than once.", nameof(armors));
            if (!instances.Add(equipment.Armor.Id))
                throw new ArgumentException($"Armor instance '{equipment.Armor.Id}' cannot be equipped more than once by the same role.", nameof(armors));

            snapshot[index] = equipment;
        }

        return Array.AsReadOnly(snapshot);
    }

    public RoleInstanceId Id { get; }
    public RoleCoreDefinition Definition { get; }

    /// <summary>角色拥有的资源域；角色未启用资源系统时为 null（合法缺席）。</summary>
    public CharacterDomain? ResourceSystem { get; }
    public SkillSlotCollection Skills { get; }

    /// <summary>以装配关系表示已穿戴的防具个体；集合为空表示未装备防具。</summary>
    public IReadOnlyList<ArmorEquipment> Armors { get; }
    public int CurrentWeaponInstanceOrdinal => _currentWeaponInstanceOrdinal;

    /// <summary>当前持有的武器；null 表示未装备武器（空武器槽，合法缺席）。</summary>
    public WeaponInstance? CurrentWeapon => WeaponAtOrdinal(_currentWeaponInstanceOrdinal);

    public WeaponInstance? ReserveWeapon => WeaponAtOrdinal(_currentWeaponInstanceOrdinal == 1 ? 2 : 1);

    /// <summary>切换装备引用，不重新创建任一武器或其已安装技能。</summary>
    public void SwitchWeapons()
    {
        if (_weaponSlot1 is null || _weaponSlot2 is null)
            return;
        SetCurrentWeaponOrdinal(_currentWeaponInstanceOrdinal == 1 ? 2 : 1);
    }

    /// <summary>根据权威战斗状态同步聚合对象的当前装备指针。</summary>
    public void SetCurrentWeaponOrdinal(int ordinal)
    {
        if (ordinal is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(ordinal), "Current weapon ordinal must be 1 or 2.");
        _currentWeaponInstanceOrdinal = ordinal;
    }

    /// <summary>按稳定的准备槽序号解析武器（1 为编译时当前武器，2 为备用武器）；槽位为空时返回 null。</summary>
    public WeaponInstance? WeaponAtOrdinal(int ordinal) => ordinal switch
    {
        1 => _weaponSlot1,
        2 => _weaponSlot2,
        _ => throw new ArgumentOutOfRangeException(nameof(ordinal), "Weapon instance ordinal must be 1 or 2."),
    };

    /// <summary>
    /// 可用技能由角色已安装技能与当前武器已安装技能组成。
    /// 备用武器技能仍保持安装关系，但在战斗中不可用。
    /// 返回的引用就是公开库存中的原始 SkillInstance 对象。
    /// </summary>
    public IReadOnlyList<SkillInstance> ResolveAvailableSkills(SkillLibrary inventory)
        => ResolveAvailableSkills(inventory, _currentWeaponInstanceOrdinal);

    /// <summary>武器在战斗中切换后，根据权威武器槽序号重新解析可用技能。</summary>
    public IReadOnlyList<SkillInstance> ResolveAvailableSkills(SkillLibrary inventory, int currentWeaponOrdinal)
    {
        var currentWeapon = WeaponAtOrdinal(currentWeaponOrdinal);
        var weaponSkills = currentWeapon is null
            ? []
            : currentWeapon.Skills.ResolveInstalled(inventory);
        var available = Skills.ResolveInstalled(inventory)
            .Concat(weaponSkills)
            .ToArray();
        return Array.AsReadOnly(available);
    }
}

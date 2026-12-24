namespace AtbDuel.Characters;

/// <summary>Stable identity of one concrete weapon, distinct from its shared content definition.</summary>
public readonly record struct WeaponInstanceId(string Value)
{
    public override string ToString() => Value;
}

/// <summary>Stable identity of one concrete combatant, distinct from its role content definition.</summary>
public readonly record struct RoleInstanceId(string Value)
{
    public override string ToString() => Value;
}

/// <summary>Stable address of one installation slot on one concrete owner.</summary>
public sealed record SkillSlotAddress(string OwnerInstanceId, string SlotId)
{
    public override string ToString() => $"{OwnerInstanceId}/{SlotId}";
}

public sealed record SkillSlotView(
    string Id,
    SkillKind Kind,
    SkillInstanceId? InstalledSkillId);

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
/// One seat-wide installation ledger. Every character slot and every weapon slot in the same
/// seat shares this registry, so a SkillInstanceId can be installed in at most one slot at a
/// time. Installing a different skill over an occupied slot moves the previous instance out;
/// installing an already-installed instance is a move handled by preparation (clear source).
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
/// Fixed-capacity, category-constrained skill slots owned by one concrete character or weapon
/// individual. A skill individual has exactly one location at a time: the seat inventory or a
/// single slot. Moving a skill clears its previous slot immediately and never duplicates it.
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
    internal SkillInstallationRegistry Registry { get; }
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

    /// <summary>Atomically replace a slot's reference while preserving both inventory instances.</summary>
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

    /// <summary>Resolve installed references back to the exact objects held by the public inventory.</summary>
    public IReadOnlyList<SkillInstance> ResolveInstalled(SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        lock (_gate)
        {
            var result = new List<SkillInstance>();
            foreach (var slot in _slots)
            {
                if (slot.InstalledSkillId is not { } id)
                    continue;
                if (!inventory.TryGet(id, out var instance))
                    throw new InvalidOperationException(
                        $"Installed skill '{id}' is missing from the public inventory.");
                result.Add(instance);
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
/// One concrete owned weapon individual: its immutable template definition plus its own skill
/// slots. Two different weapon individuals may reference the same WeaponDefinition (weapons may
/// repeat). The same weapon individual survives current/reserve switching; only the pointer moves.
/// </summary>
public sealed class WeaponInstance
{
    public WeaponInstance(
        WeaponInstanceId id,
        WeaponDefinition definition,
        SkillInstallationRegistry registry)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("Weapon instance id is required.", nameof(id));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Weapon definition id is required.", nameof(definition));
        if (definition.SkillSlotCapacity < 0)
            throw new ArgumentOutOfRangeException(nameof(definition), "Weapon skill slot capacity cannot be negative.");

        Id = id;
        Skills = new SkillSlotCollection(
            $"weapon:{id.Value}",
            SkillKind.Weapon,
            definition.SkillSlotCapacity,
            registry);
    }

    public WeaponInstanceId Id { get; }
    public WeaponDefinition Definition { get; }
    public SkillSlotCollection Skills { get; }
}

/// <summary>
/// One complete battle-ready character individual. It composes template attributes, the
/// character resource domain, character skill slots, and two concrete weapon individuals. The
/// two weapon slots may reference different individuals of the same template; they must be
/// distinct individuals because one weapon individual cannot occupy two slots at once.
/// </summary>
public sealed class RoleInstance
{
    private readonly WeaponInstance _weaponSlot1;
    private readonly WeaponInstance _weaponSlot2;
    private int _currentWeaponInstanceOrdinal = 1;

    public RoleInstance(
        RoleInstanceId id,
        RoleCoreDefinition definition,
        CharacterDomain resourceSystem,
        WeaponInstance currentWeapon,
        WeaponInstance reserveWeapon,
        SkillInstallationRegistry registry)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("Role instance id is required.", nameof(id));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        ResourceSystem = resourceSystem ?? throw new ArgumentNullException(nameof(resourceSystem));
        ArgumentNullException.ThrowIfNull(currentWeapon);
        ArgumentNullException.ThrowIfNull(reserveWeapon);
        ArgumentNullException.ThrowIfNull(registry);

        if (currentWeapon.Id == reserveWeapon.Id)
            throw new ArgumentException("Current and reserve weapon slots must reference two distinct weapon individuals.");
        if (!ReferenceEquals(currentWeapon.Skills.Registry, registry)
            || !ReferenceEquals(reserveWeapon.Skills.Registry, registry))
            throw new ArgumentException("Role and weapon skill slots must share one installation registry.", nameof(registry));
        Id = id;
        _weaponSlot1 = currentWeapon;
        _weaponSlot2 = reserveWeapon;
        Skills = new SkillSlotCollection(
            $"role:{id.Value}",
            SkillKind.Character,
            definition.SkillSlotCapacity,
            registry);
    }

    public RoleInstanceId Id { get; }
    public RoleCoreDefinition Definition { get; }
    public CharacterDomain ResourceSystem { get; }
    public SkillSlotCollection Skills { get; }
    public int CurrentWeaponInstanceOrdinal => _currentWeaponInstanceOrdinal;
    public WeaponInstance CurrentWeapon => WeaponAtOrdinal(_currentWeaponInstanceOrdinal);
    public WeaponInstance ReserveWeapon => WeaponAtOrdinal(_currentWeaponInstanceOrdinal == 1 ? 2 : 1);

    /// <summary>Switches equipment references without recreating either weapon or any installed skill.</summary>
    public void SwitchWeapons()
    {
        SetCurrentWeaponOrdinal(_currentWeaponInstanceOrdinal == 1 ? 2 : 1);
    }

    /// <summary>Synchronize the aggregate's active equipment pointer from authoritative battle state.</summary>
    public void SetCurrentWeaponOrdinal(int ordinal)
    {
        if (ordinal is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(ordinal), "Current weapon ordinal must be 1 or 2.");
        _currentWeaponInstanceOrdinal = ordinal;
    }

    /// <summary>Resolve a weapon by its stable preparation slot ordinal (1=current at compile, 2=reserve at compile).</summary>
    public WeaponInstance WeaponAtOrdinal(int ordinal) => ordinal switch
    {
        1 => _weaponSlot1,
        2 => _weaponSlot2,
        _ => throw new ArgumentOutOfRangeException(nameof(ordinal), "Weapon instance ordinal must be 1 or 2."),
    };

    /// <summary>
    /// Available skills are role-installed skills plus the current weapon's installed skills.
    /// Reserve weapon skills remain installed and preserved, but are not combat-available.
    /// Returned references are the exact SkillInstance objects in the public inventory.
    /// </summary>
    public IReadOnlyList<SkillInstance> ResolveAvailableSkills(SkillLibrary inventory)
    {
        var available = Skills.ResolveInstalled(inventory)
            .Concat(CurrentWeapon.Skills.ResolveInstalled(inventory))
            .ToArray();
        return Array.AsReadOnly(available);
    }

    /// <summary>Resolve availability against the authoritative weapon-slot ordinal after a battle-time switch.</summary>
    public IReadOnlyList<SkillInstance> ResolveAvailableSkills(SkillLibrary inventory, int currentWeaponOrdinal)
    {
        var currentWeapon = WeaponAtOrdinal(currentWeaponOrdinal);
        var available = Skills.ResolveInstalled(inventory)
            .Concat(currentWeapon.Skills.ResolveInstalled(inventory))
            .ToArray();
        return Array.AsReadOnly(available);
    }
}

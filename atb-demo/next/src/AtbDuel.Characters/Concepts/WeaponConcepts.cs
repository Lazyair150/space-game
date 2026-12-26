namespace AtbDuel.Characters;

/// <summary>Stable identity of one concrete weapon, distinct from its shared content definition.</summary>
public readonly record struct WeaponInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Weapon;

    public override string ToString() => Value;
}

/// <summary>
/// One concrete owned weapon individual: its immutable template definition, editable individual
/// profile and its own skill slots. Two individuals may share a template without sharing state.
/// </summary>
public sealed class WeaponInstance
{
    public WeaponInstance(
        WeaponInstanceId id,
        WeaponDefinition definition,
        SkillInstallationRegistry registry,
        WeaponInstanceProfile? profile = null)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("Weapon instance id is required.", nameof(id));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Weapon definition id is required.", nameof(definition));
        if (definition.SkillSlotCapacity < 0)
            throw new ArgumentOutOfRangeException(nameof(definition), "Weapon skill slot capacity cannot be negative.");

        Id = id;
        Profile = (profile ?? WeaponInstanceProfile.FromDefinition(definition)).Validate(definition);
        Skills = new SkillSlotCollection(
            $"weapon:{id.Value}",
            SkillKind.Weapon,
            definition.SkillSlotCapacity,
            registry);
    }

    public WeaponInstanceId Id { get; }
    public WeaponDefinition Definition { get; }
    public WeaponInstanceProfile Profile { get; private set; }
    public SkillSlotCollection Skills { get; }

    public void UpdateProfile(WeaponInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile.Validate(Definition);
    }
}

/// <summary>
/// One wielded-weapon composition declaration: a concrete weapon individual identity and its
/// shared template, placed in a named equipment slot. Declaration carries handles and templates
/// only; Authority materializes a live <see cref="WeaponInstance"/> when entering a match so the
/// same setup can be compiled repeatedly (for example when rebuilding draft branches).
/// </summary>
public sealed record WeaponEquipment(string SlotId, WeaponInstanceId WeaponId, WeaponDefinition Definition, WeaponInstanceProfile? Profile = null)
{
    public ConceptRef Member => ConceptRef.Of(WeaponId, Definition.Id);

    public WeaponEquipment Validate()
    {
        if (string.IsNullOrWhiteSpace(SlotId))
            throw new ArgumentException("Weapon equipment requires a slot id.", nameof(SlotId));
        if (string.IsNullOrWhiteSpace(WeaponId.Value))
            throw new ArgumentException("Weapon equipment requires a weapon instance identity.", nameof(WeaponId));
        if (Definition is null)
            throw new ArgumentException("Weapon equipment requires a weapon definition.", nameof(Definition));
        if (string.IsNullOrWhiteSpace(Definition.Id))
            throw new ArgumentException("Weapon definition identity is required.", nameof(Definition));
        _ = (Profile ?? WeaponInstanceProfile.FromDefinition(Definition)).Validate(Definition);
        return this;
    }
}

/// <summary>
/// The weapon composition of one character individual: two ordered weapon slots and a current
/// pointer into them. Absence is legal in every degree — neither slot, one slot, or two slots
/// referencing distinct individuals (the same template may appear in both slots). Switching
/// changes only the pointer; both weapon individuals and their installed skills stay intact.
/// </summary>
public sealed class WeaponComposition
{
    private readonly WeaponEquipment?[] _slots = new WeaponEquipment?[2];

    private WeaponComposition(WeaponEquipment? slot1, WeaponEquipment? slot2, int currentOrdinal)
    {
        if (slot1 is not null && slot2 is not null && slot1.WeaponId == slot2.WeaponId)
            throw new ArgumentException("Weapon slots must reference two distinct weapon individuals.");
        if (currentOrdinal is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(currentOrdinal), "Current weapon ordinal must be 1 or 2.");
        _slots[0] = slot1?.Validate();
        _slots[1] = slot2?.Validate();
        CurrentOrdinal = currentOrdinal;
    }

    public static WeaponComposition Empty { get; } = new(null, null, 1);

    public static WeaponComposition Of(
        WeaponEquipment? slot1,
        WeaponEquipment? slot2,
        int currentOrdinal = 1)
        => new(slot1, slot2, currentOrdinal);

    public static WeaponEquipment Slot(
        WeaponInstanceId id,
        WeaponDefinition definition,
        int ordinal = 1,
        WeaponInstanceProfile? profile = null)
        => new WeaponEquipment(SlotIdAt(ordinal), id, definition, profile).Validate();

    public static string SlotIdAt(int ordinal)
    {
        if (ordinal is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(ordinal), "Weapon slot ordinal must be 1 or 2.");
        return $"weapon-slot:{ordinal}";
    }

    public int CurrentOrdinal { get; }
    public WeaponEquipment? Slot1 => _slots[0];
    public WeaponEquipment? Slot2 => _slots[1];
    public IReadOnlyList<WeaponEquipment> Slots => Array.AsReadOnly(_slots.Where(item => item is not null).Select(item => item!).ToArray());

    public WeaponEquipment? WeaponAtOrdinal(int ordinal) => ordinal switch
    {
        1 => _slots[0],
        2 => _slots[1],
        _ => throw new ArgumentOutOfRangeException(nameof(ordinal), "Weapon slot ordinal must be 1 or 2."),
    };

    public WeaponEquipment? Current => WeaponAtOrdinal(CurrentOrdinal);
    public WeaponEquipment? Reserve => WeaponAtOrdinal(CurrentOrdinal == 1 ? 2 : 1);

    public WeaponComposition WithCurrentOrdinal(int ordinal)
        => new(_slots[0], _slots[1], ordinal);

    /// <summary>Moves the current pointer when both slots are filled; otherwise stays unchanged.</summary>
    public WeaponComposition Switch()
        => Slot1 is null || Slot2 is null
            ? this
            : WithCurrentOrdinal(CurrentOrdinal == 1 ? 2 : 1);
}


/// <summary>
/// Player-seat inventory of concrete weapon individuals. Definition identity is deliberately
/// not the inventory key: multiple owned weapons may share one template while retaining distinct
/// instance identities and independent skill-slot aggregates.
/// </summary>
public sealed class WeaponLibrary
{
    private readonly IReadOnlyDictionary<WeaponInstanceId, WeaponInstance> _instances;

    public WeaponLibrary(IEnumerable<WeaponInstance>? instances = null)
    {
        var map = new Dictionary<WeaponInstanceId, WeaponInstance>();
        foreach (var instance in instances ?? [])
        {
            if (instance is null)
                throw new ArgumentException("Weapon inventory cannot contain a null instance.", nameof(instances));
            if (!map.TryAdd(instance.Id, instance))
                throw new ArgumentException($"Duplicate weapon instance id '{instance.Id}'.", nameof(instances));
        }
        _instances = map;
    }

    public IReadOnlyCollection<WeaponInstance> Instances =>
        Array.AsReadOnly(_instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal).ToArray());

    public bool TryGet(WeaponInstanceId id, out WeaponInstance instance)
        => _instances.TryGetValue(id, out instance!);

    public WeaponLibrary Add(WeaponInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Weapon instance '{instance.Id}' already exists.");
        return new WeaponLibrary(_instances.Values.Append(instance));
    }

    public WeaponLibrary Replace(WeaponInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Weapon instance '{instance.Id}' does not exist.");
        return new WeaponLibrary(_instances.Values.Select(existing => existing.Id == instance.Id ? instance : existing));
    }

    public WeaponLibrary Remove(WeaponInstanceId id)
        => !_instances.ContainsKey(id)
            ? this
            : new WeaponLibrary(_instances.Values.Where(instance => instance.Id != id));

    public bool Contains(WeaponInstanceId id) => _instances.ContainsKey(id);
}

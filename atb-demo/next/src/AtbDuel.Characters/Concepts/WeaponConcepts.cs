namespace AtbDuel.Characters;

/// <summary>一个具体武器个体的稳定身份，与其共享内容定义相互独立。</summary>
public readonly record struct WeaponInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Weapon;

    public override string ToString() => Value;
}

/// <summary>
/// 一个具体且归属明确的武器个体：包含不可变模板定义、可编辑个体
/// Profile 和自身技能槽。两个个体可以共用模板，但不会共享状态。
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
        Profile = profile is null ? WeaponInstanceProfile.FromDefinition(definition) : profile.Validate(definition);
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
/// 一条持有武器的装配声明：包含具体武器个体身份及其
/// 共享模板，并将其放入指定装备槽。声明只携带身份句柄和模板，
/// Authority 在进入对局时才实例化运行时 <see cref="WeaponInstance"/>，从而使
/// 同一份准备配置可以重复编译（例如重建行动草稿分支）。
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
        if (Profile is not null)
            _ = Profile.Validate(Definition);
        return this;
    }
}

/// <summary>
/// 一个角色个体的武器装配：包含两个有序武器槽和一个当前武器
/// 指针。各种缺席状态均合法：两个槽都为空、仅一个槽有武器，或两个槽
/// 引用不同个体（两个槽可以引用同一模板）。切换武器只会
/// 改变当前指针；两个武器个体及其已安装技能均保持不变。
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

    /// <summary>两个武器槽均有装备时移动当前武器指针；否则保持不变。</summary>
    public WeaponComposition Switch()
        => Slot1 is null || Slot2 is null
            ? this
            : WithCurrentOrdinal(CurrentOrdinal == 1 ? 2 : 1);
}


/// <summary>
/// 按玩家席位管理的具体武器个体库存。库存键刻意不使用
/// 定义身份：多个武器个体可以引用同一模板，同时保留各自独立的
/// 个体身份和技能槽聚合对象。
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

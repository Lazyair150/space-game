namespace AtbDuel.Characters;

/// <summary>一个具体防具个体的稳定身份，与其共享模板相互独立。</summary>
public readonly record struct ArmorInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Armor;

    public override string ToString() => Value;
}

/// <summary>
/// 一个具体防具个体：拥有自身身份，并引用其遵循的共享模板。
/// 防具个体独立于任何穿戴者存在；穿戴关系由
/// <see cref="ArmorEquipment"/> 表达，绝不作为防具或穿戴者的本体字段。
/// </summary>
public sealed class ArmorInstance
{
    public ArmorInstance(ArmorInstanceId id, ArmorDefinition definition, ArmorInstanceProfile? profile = null)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("Armor instance identity is required.", nameof(id));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Armor definition identity is required.", nameof(definition));
        Id = id;
        Profile = profile is null ? ArmorInstanceProfile.FromDefinition(definition) : profile.Validate(definition);
    }

    public ArmorInstanceId Id { get; }

    public ArmorDefinition Definition { get; }

    public ArmorInstanceProfile Profile { get; private set; }

    public void UpdateProfile(ArmorInstanceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile.Validate(Definition);
    }
}


/// <summary>
/// 归玩家席位所有的防具个体集合。ArmorDefinition 是共享创建模板；
/// 此库存只持有稳定的 ArmorInstance 身份。
/// </summary>
public sealed class ArmorLibrary
{
    private readonly IReadOnlyDictionary<ArmorInstanceId, ArmorInstance> _instances;

    public ArmorLibrary(IEnumerable<ArmorInstance>? instances = null)
    {
        var map = new Dictionary<ArmorInstanceId, ArmorInstance>();
        foreach (var instance in instances ?? [])
        {
            if (instance is null)
                throw new ArgumentException("Armor inventory cannot contain a null instance.", nameof(instances));
            if (!map.TryAdd(instance.Id, instance))
                throw new ArgumentException($"Duplicate armor instance id '{instance.Id}'.", nameof(instances));
        }
        _instances = map;
    }

    public IReadOnlyCollection<ArmorInstance> Instances =>
        Array.AsReadOnly(_instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal).ToArray());

    public bool TryGet(ArmorInstanceId id, out ArmorInstance instance)
        => _instances.TryGetValue(id, out instance!);

    public ArmorLibrary Add(ArmorInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Armor instance '{instance.Id}' already exists.");
        return new ArmorLibrary(_instances.Values.Append(instance));
    }

    public ArmorLibrary Replace(ArmorInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Armor instance '{instance.Id}' does not exist.");
        return new ArmorLibrary(_instances.Values.Select(existing => existing.Id == instance.Id ? instance : existing));
    }

    public ArmorLibrary Remove(ArmorInstanceId id)
        => !_instances.ContainsKey(id)
            ? this
            : new ArmorLibrary(_instances.Values.Where(instance => instance.Id != id));

    public bool Contains(ArmorInstanceId id) => _instances.ContainsKey(id);
}

/// <summary>
/// 一条防具穿戴装配关系：穿戴者将一个防具个体放入指定的
/// 装备槽。穿戴者由装配关系的所有者隐含确定；成员只是
/// 身份句柄，不是防具属性的副本。
/// </summary>
public sealed record ArmorEquipment(string SlotId, ArmorInstance Armor)
{
    public ConceptRef Member => ConceptRef.Of(Armor.Id, Armor.Definition.Id);

    public ArmorEquipment Validate()
    {
        if (string.IsNullOrWhiteSpace(SlotId))
            throw new ArgumentException("Armor equipment requires a slot id.", nameof(SlotId));
        if (Armor is null)
            throw new ArgumentException("Armor equipment requires an armor individual.", nameof(Armor));
        return this;
    }
}

/// <summary>根据一个穿戴者的防具装配计算得到的防御总值。</summary>
public sealed record ArmorDefenseTotals(
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<int> ChannelResistanceBasisPoints);

/// <summary>
/// 从已装备防具组合推导防御总值的唯一来源。缺席是
/// 合法状态：空装配产生零甲池，通道抗性保持基线值 1.00。
/// </summary>
public static class ArmorComposition
{
    private const int MaxCombatInput = 1_000_000;

    public static ArmorDefenseTotals Evaluate(IReadOnlyList<ArmorEquipment>? equipped)
        => Evaluate(equipped, basePhysicalArmor: 0, baseMagicArmor: 0, baseChannelResistanceBasisPoints: null);

    /// <summary>
    /// Recomputes effective defense from character-owned base values and the current
    /// equipment composition. Base channel values are absolute resistance multipliers;
    /// armor entries add their bonuses to those values.
    /// </summary>
    public static ArmorDefenseTotals Evaluate(
        IReadOnlyList<ArmorEquipment>? equipped,
        int basePhysicalArmor,
        int baseMagicArmor,
        IReadOnlyList<int>? baseChannelResistanceBasisPoints)
    {
        if (basePhysicalArmor < 0 || basePhysicalArmor > MaxCombatInput)
            throw new ArgumentOutOfRangeException(nameof(basePhysicalArmor), $"Character physical armor must be between 0 and {MaxCombatInput}.");
        if (baseMagicArmor < 0 || baseMagicArmor > MaxCombatInput)
            throw new ArgumentOutOfRangeException(nameof(baseMagicArmor), $"Character magic armor must be between 0 and {MaxCombatInput}.");

        var resistances = baseChannelResistanceBasisPoints?.ToArray()
            ?? Enumerable.Repeat(DamageChannelRules.BaselineResistance, DamageChannelRules.MaxChannelCount).ToArray();
        if (resistances.Length != DamageChannelRules.MaxChannelCount || resistances.Any(value => value <= 0 || value > MaxCombatInput))
            throw new ArgumentException($"Base channel resistance must contain one value between 1 and {MaxCombatInput} for every damage channel.", nameof(baseChannelResistanceBasisPoints));

        var physical = basePhysicalArmor;
        var magic = baseMagicArmor;

        if (equipped is not null)
        {
            foreach (var item in equipped)
            {
                if (item is null)
                    throw new ArgumentException("Armor composition contains a null relation.", nameof(equipped));
                item.Validate();
                var profile = item.Armor.Profile;
                physical = checked(physical + profile.PhysicalArmor);
                magic = checked(magic + profile.MagicArmor);
                if (physical > MaxCombatInput || magic > MaxCombatInput)
                    throw new ArgumentOutOfRangeException(nameof(equipped), $"Composed armor pools must not exceed {MaxCombatInput}.");
                if (profile.ChannelResistances is null)
                {
                    continue;
                }

                foreach (var entry in profile.ChannelResistances)
                {
                    var channelIndex = (int)entry.Channel;
                    resistances[channelIndex] = checked(resistances[channelIndex] + entry.BonusBasisPoints);
                    if (resistances[channelIndex] > MaxCombatInput)
                        throw new ArgumentOutOfRangeException(nameof(equipped), $"Composed channel resistance must not exceed {MaxCombatInput}.");
                }
            }
        }

        return new ArmorDefenseTotals(physical, magic, Array.AsReadOnly(resistances));
    }

    /// <summary>第 n 件已穿戴防具的稳定确定性槽位 ID（从 1 开始）。</summary>
    public static string SlotIdAt(int index)
    {
        if (index < 1)
            throw new ArgumentOutOfRangeException(nameof(index), "Armor slot ordinals are 1-based.");
        return $"armor-slot:{index}";
    }
}

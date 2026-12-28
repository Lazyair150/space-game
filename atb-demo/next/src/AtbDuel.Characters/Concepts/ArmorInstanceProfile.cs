namespace AtbDuel.Characters;

/// <summary>
/// 由一个 ArmorInstance 拥有的可编辑防御属性。共享 ArmorDefinition 仍然是
/// 创建模板；编辑 Profile 不会修改该模板或其他防具个体。
/// </summary>
public sealed record ArmorInstanceProfile(
    string Name,
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<ChannelResistance>? ChannelResistances = null)
{
    public static ArmorInstanceProfile FromDefinition(ArmorDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new ArmorInstanceProfile(
            definition.Name,
            definition.PhysicalArmor,
            definition.MagicArmor,
            definition.ChannelResistances is null
                ? null
                : Array.AsReadOnly(definition.ChannelResistances.ToArray()));
    }

    public ArmorInstanceProfile Validate(ArmorDefinition template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (string.IsNullOrWhiteSpace(Name))
            throw new ArgumentException("Armor individual name is required.", nameof(Name));
        var errors = ContentValidation.Validate(ApplyTo(template));
        if (errors.Count > 0)
            throw new ArgumentException(string.Join("; ", errors.Select(error => error.Message)), nameof(ArmorInstanceProfile));
        return this with
        {
            Name = Name.Trim(),
            ChannelResistances = ChannelResistances is null
                ? null
                : Array.AsReadOnly(ChannelResistances.ToArray()),
        };
    }

    public ArmorDefinition ApplyTo(ArmorDefinition template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template with
        {
            Name = Name,
            PhysicalArmor = PhysicalArmor,
            MagicArmor = MagicArmor,
            ChannelResistances = ChannelResistances,
        };
    }
}

namespace AtbDuel.Characters;

/// <summary>
/// Editable defensive properties owned by one ArmorInstance. The shared ArmorDefinition remains
/// the creation template; a profile edit never mutates that template or another armor individual.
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
            definition.ChannelResistances?.ToArray());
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
            ChannelResistances = ChannelResistances?.ToArray(),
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

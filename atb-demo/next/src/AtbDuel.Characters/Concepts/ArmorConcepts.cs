namespace AtbDuel.Characters;

/// <summary>Stable identity of one concrete owned armor individual, distinct from its template.</summary>
public readonly record struct ArmorInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Armor;

    public override string ToString() => Value;
}

/// <summary>
/// One concrete armor individual: its own identity plus the shared template it follows.
/// The individual exists independently of any wearer; being worn is a composition relation
/// (<see cref="ArmorEquipment"/>), never a field on the armor or the wearer.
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
/// One worn-armor composition relation: a wearer wears an armor individual in a named
/// equipment slot. The wearer side is implied by the composition owner; the member is a
/// handle, not a copy of the armor's attributes.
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

/// <summary>Defense totals derived from one wearer's armor composition.</summary>
public sealed record ArmorDefenseTotals(
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<int> ChannelResistanceBasisPoints);

/// <summary>
/// Single source for deriving defense totals from an equipped-armor composition. Absence is
/// legal: an empty composition yields zero pools and baseline (1.00) channel resistance.
/// </summary>
public static class ArmorComposition
{
    public static ArmorDefenseTotals Evaluate(IReadOnlyList<ArmorEquipment>? equipped)
    {
        var physical = 0;
        var magic = 0;
        var resistances = new int[DamageChannelRules.MaxChannelCount];
        Array.Fill(resistances, DamageChannelRules.BaselineResistance);

        if (equipped is not null)
        {
            foreach (var item in equipped)
            {
                if (item is null)
                    throw new ArgumentException("Armor composition contains a null relation.", nameof(equipped));
                item.Validate();
                var profile = item.Armor.Profile;
                physical += profile.PhysicalArmor;
                magic += profile.MagicArmor;
                if (profile.ChannelResistances is null)
                {
                    continue;
                }

                foreach (var entry in profile.ChannelResistances)
                {
                    resistances[(int)entry.Channel] += entry.BonusBasisPoints;
                }
            }
        }

        return new ArmorDefenseTotals(physical, magic, resistances);
    }

    /// <summary>Stable, deterministic slot id for the n-th worn armor (1-based).</summary>
    public static string SlotIdAt(int index)
    {
        if (index < 1)
            throw new ArgumentOutOfRangeException(nameof(index), "Armor slot ordinals are 1-based.");
        return $"armor-slot:{index}";
    }
}

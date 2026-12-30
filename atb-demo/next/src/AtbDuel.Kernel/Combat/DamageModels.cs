namespace AtbDuel.Kernel;

/// <summary>
/// Kernel-side damage channel vocabulary. Mirrors the content-side channels; the Authority
/// composition layer maps content channels onto these values. Strike/Slash consume physical
/// armor; the jar-shape elemental channels (wood/fire/earth/metal/water) consume magic armor.
/// </summary>
internal enum CombatChannel
{
    Strike = 0,
    Slash = 1,
    Wood = 2,
    Fire = 3,
    Earth = 4,
    Metal = 5,
    Water = 6,
}

internal enum ArmorLayerKind
{
    Physical = 0,
    Magic = 1,
}

internal enum CombatWeaponKind
{
    Physical = 0,
    Magic = 1,
}

internal static class CombatChannelRules
{
    public const long Scale = 10000;
    public const int ChannelCount = 7;

    public static ArmorLayerKind LayerOf(CombatChannel channel)
        => channel is CombatChannel.Strike or CombatChannel.Slash
            ? ArmorLayerKind.Physical
            : ArmorLayerKind.Magic;

    public static int IndexOf(CombatChannel channel) => (int)channel;
}

internal sealed record WeaponPanelComponent(CombatChannel Channel, int Amount);

/// <summary>
/// Reusable attack recipe. It contains attacker-side panel/scaling rules, but no target data.
/// The action layer turns it into a concrete packet at the moment each segment is composed.
/// </summary>
internal sealed record AttackDamageProfile
{
    public AttackDamageProfile(
        IReadOnlyList<WeaponPanelComponent> panel,
        CombatWeaponKind attackKind,
        int attributeCoefficientBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (!Enum.IsDefined(typeof(CombatWeaponKind), attackKind))
            throw new ArgumentOutOfRangeException(nameof(attackKind), "Attack kind must be a defined weapon kind.");
        if (attributeCoefficientBasisPoints < 0)
            throw new ArgumentOutOfRangeException(
                nameof(attributeCoefficientBasisPoints), "Attribute coefficient cannot be negative.");

        var copied = panel.ToArray();
        if (copied.Any(component => component is null
            || component.Amount < 0
            || !Enum.IsDefined(typeof(CombatChannel), component.Channel)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(panel), "Attack panel components must use a valid channel and non-negative amount.");
        }

        Panel = Array.AsReadOnly(copied);
        AttackKind = attackKind;
        AttributeCoefficientBasisPoints = attributeCoefficientBasisPoints;
    }

    public IReadOnlyList<WeaponPanelComponent> Panel { get; }
    public CombatWeaponKind AttackKind { get; }
    public int AttributeCoefficientBasisPoints { get; }
}

/// <summary>Signed skill effect authored by content: positive is damage, negative is healing.</summary>
internal sealed record SkillEffectSpec(CombatChannel? Channel, int Amount);

/// <summary>Attacker attributes read when composing a concrete damage packet.</summary>
internal readonly record struct CombatantAttack(int PhysicalAttack, int MagicAttack);

/// <summary>
/// Immutable target-side defense snapshot. The action execution layer captures this immediately
/// before each target settlement; the calculator never receives or reads a UnitState.
/// </summary>
internal sealed record TargetDefenseState
{
    public TargetDefenseState(int physicalArmor, int magicArmor, IEnumerable<int> resistanceBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(resistanceBasisPoints);
        if (physicalArmor is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(physicalArmor), "Physical armor must be within 0..1,000,000.");
        if (magicArmor is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(magicArmor), "Magic armor must be within 0..1,000,000.");

        var resistances = resistanceBasisPoints.ToArray();
        if (resistances.Length != CombatChannelRules.ChannelCount
            || resistances.Any(value => value is < 1 or > 1_000_000))
        {
            throw new ArgumentOutOfRangeException(
                nameof(resistanceBasisPoints),
                $"Exactly {CombatChannelRules.ChannelCount} resistance values in 1..1,000,000 are required.");
        }

        PhysicalArmor = physicalArmor;
        MagicArmor = magicArmor;
        ResistanceBasisPoints = Array.AsReadOnly(resistances);
    }

    public int PhysicalArmor { get; }
    public int MagicArmor { get; }
    public IReadOnlyList<int> ResistanceBasisPoints { get; }
}

/// <summary>
/// One already-composed damage channel. RawDamageFixed is the amount before target resistance
/// and armor absorption, with CombatChannelRules.Scale fixed-point precision.
/// A null channel represents direct true HP damage.
/// </summary>
internal sealed record DamagePacketComponent(CombatChannel? Channel, long RawDamageFixed);

/// <summary>
/// Concrete result of attacker-side composition. It contains no weapon, skill, actor, target,
/// RNG, or mutable combat-state references. Healing is kept separate from damage channels.
/// </summary>
internal sealed record DamagePacket
{
    public DamagePacket(IEnumerable<DamagePacketComponent> components, int healing)
    {
        ArgumentNullException.ThrowIfNull(components);
        if (healing < 0)
            throw new ArgumentOutOfRangeException(nameof(healing), "Healing cannot be negative.");

        var copied = components.ToArray();
        if (copied.Any(component => component is null
            || component.RawDamageFixed < 0
            || (component.Channel is CombatChannel channel
                && !Enum.IsDefined(typeof(CombatChannel), channel))))
        {
            throw new ArgumentOutOfRangeException(nameof(components), "Damage packet components must use a valid channel and non-negative fixed-point damage.");
        }

        Components = Array.AsReadOnly(copied);
        Healing = healing;
    }

    public IReadOnlyList<DamagePacketComponent> Components { get; }
    public int Healing { get; }

    public static DamagePacket Empty { get; } = new([], 0);
}

/// <summary>
/// Converts attacker-side definitions into concrete, target-independent packets. Segment
/// multipliers are applied here so the settlement policy only sees final raw channel amounts.

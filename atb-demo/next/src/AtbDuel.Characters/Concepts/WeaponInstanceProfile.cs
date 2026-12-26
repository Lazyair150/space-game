namespace AtbDuel.Characters;

/// <summary>
/// Editable combat parameters owned by one WeaponInstance. Category and skill-slot capacity remain
/// template-structural in the first profile version; derived values are never stored independently.
/// </summary>
public sealed record WeaponInstanceProfile(
    string Name,
    int HitCount,
    int Range,
    WeaponTargetMode TargetMode,
    int TickModifier,
    IReadOnlyList<WeaponDamageComponent> DamagePanel,
    WeaponAttackKind AttackKind,
    int PhysicalCoefficientBasisPoints,
    int MagicCoefficientBasisPoints,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null)
{
    public static WeaponInstanceProfile FromDefinition(WeaponDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new WeaponInstanceProfile(
            definition.Name, definition.HitCount, definition.Range, definition.TargetMode,
            definition.TickModifier, definition.Panel.ToArray(), definition.AttackKind,
            definition.PhysicalCoefficientBasisPoints, definition.MagicCoefficientBasisPoints,
            definition.SegmentMultipliersBasisPoints?.ToArray());
    }

    public WeaponInstanceProfile Validate(WeaponDefinition template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (string.IsNullOrWhiteSpace(Name))
            throw new ArgumentException("Weapon individual name is required.", nameof(Name));
        if (DamagePanel is null)
            throw new ArgumentException("Weapon individual damage panel is required.", nameof(DamagePanel));
        var errors = ContentValidation.Validate(ApplyTo(template));
        if (errors.Count > 0)
            throw new ArgumentException(string.Join("; ", errors.Select(error => error.Message)), nameof(WeaponInstanceProfile));
        return this with
        {
            Name = Name.Trim(),
            DamagePanel = DamagePanel.ToArray(),
            SegmentMultipliersBasisPoints = SegmentMultipliersBasisPoints?.ToArray(),
        };
    }

    public WeaponDefinition ApplyTo(WeaponDefinition template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template with
        {
            Name = Name, HitCount = HitCount, Range = Range, TargetMode = TargetMode,
            TickModifier = TickModifier, DamagePanel = DamagePanel, AttackKind = AttackKind,
            PhysicalCoefficientBasisPoints = PhysicalCoefficientBasisPoints,
            MagicCoefficientBasisPoints = MagicCoefficientBasisPoints,
            SegmentMultipliersBasisPoints = SegmentMultipliersBasisPoints,
        };
    }
}

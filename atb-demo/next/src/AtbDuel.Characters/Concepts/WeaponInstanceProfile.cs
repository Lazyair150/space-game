namespace AtbDuel.Characters;

/// <summary>
/// 由一个 WeaponInstance 拥有的可编辑战斗参数。第一版 Profile 仍将武器类别和
/// 技能槽容量视为模板结构字段；派生值不会作为独立数据保存。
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
            definition.TickModifier, Array.AsReadOnly(definition.Panel.ToArray()), definition.AttackKind,
            definition.PhysicalCoefficientBasisPoints, definition.MagicCoefficientBasisPoints,
            definition.SegmentMultipliersBasisPoints is null
                ? null
                : Array.AsReadOnly(definition.SegmentMultipliersBasisPoints.ToArray()));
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
            DamagePanel = Array.AsReadOnly(DamagePanel.ToArray()),
            SegmentMultipliersBasisPoints = SegmentMultipliersBasisPoints is null
                ? null
                : Array.AsReadOnly(SegmentMultipliersBasisPoints.ToArray()),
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

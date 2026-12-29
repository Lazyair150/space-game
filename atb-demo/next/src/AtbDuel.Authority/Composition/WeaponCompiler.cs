using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single compilation point from the character-side weapon concepts (individual, equipment
/// composition, installed skill handles) to the kernel-facing weapon profile and projection DTO.
/// The kernel never receives the character aggregate: only the compiled profile plus stable
/// instance handles cross the boundary.
/// </summary>
internal static class WeaponCompiler
{
    /// <summary>
    /// Materializes fresh weapon individuals from a pure weapon composition declaration, sharing
    /// one skill installation registry with the role's character skill slots.
    /// </summary>
    public static (WeaponInstance? Slot1, WeaponInstance? Slot2) Materialize(
        WeaponComposition composition,
        SkillInstallationRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(registry);
        return (
            composition.Slot1 is { } slot1 ? new WeaponInstance(slot1.WeaponId, slot1.Definition, registry, slot1.Profile) : null,
            composition.Slot2 is { } slot2 ? new WeaponInstance(slot2.WeaponId, slot2.Definition, registry, slot2.Profile) : null);
    }

    /// <summary>Compiles one weapon individual plus its installed skill handles to a kernel profile.</summary>
    public static WeaponProfile? ToKernelProfile(WeaponInstance? weapon, SkillLibrary inventory)
    {
        if (weapon is null)
            return null;
        ArgumentNullException.ThrowIfNull(inventory);
        return ToKernelProfile(weapon.Profile.ApplyTo(weapon.Definition)) with
        {
            SkillIds = weapon.Skills.ResolveInstalled(inventory).Select(skill => skill.Id.Value).ToArray(),
        };
    }

    public static WeaponProfile ToKernelProfile(WeaponDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Weapon definition id is required.", nameof(definition));
        var validationErrors = ContentValidation.Validate(definition);
        if (validationErrors.Count > 0)
            throw new ArgumentException("Weapon definition failed content validation: " + string.Join("; ", validationErrors.Select(error => $"{error.Code} at {error.Path}")), nameof(definition));
        if (definition.Range < 0 || definition.HitCount < 1)
            throw new ArgumentOutOfRangeException(nameof(definition), "Weapon range/hit count is invalid.");

        return new WeaponProfile(
            definition.Id,
            definition.Category ?? string.Empty,
            definition.TickModifier,
            definition.TargetMode switch
            {
                WeaponTargetMode.Single => TargetMode.Single,
                WeaponTargetMode.Group => TargetMode.Group,
                WeaponTargetMode.Random => TargetMode.Random,
                _ => throw new ArgumentOutOfRangeException(nameof(definition), definition.TargetMode, "Unknown weapon attack mode."),
            },
            definition.HitCount,
            definition.BaseDamage,
            definition.Range,
            [],
            definition.DamagePanel is { Count: > 0 } panel
                ? panel.Select(component => new WeaponPanelComponent(
                    AuthoritySkillCatalog.ToKernelChannel(component.Channel), component.Amount)).ToArray()
                : null,
            definition.AttackKind == WeaponAttackKind.Magic ? CombatWeaponKind.Magic : CombatWeaponKind.Physical,
            definition.PhysicalCoefficientBasisPoints,
            definition.MagicCoefficientBasisPoints,
            definition.SegmentMultipliersBasisPoints,
            definition.CanSelectTargetsBehindUnits,
            AuthoritySkillCatalog.ToPattern(
                definition.Range, definition.PatternWidth, definition.EffectiveAffected, false,
                definition.CanSelectTargetsBehindUnits, definition.RequiresOccupant, definition.CenterAnchored))
        {
            AttributeGrade = definition.AttributeGrade?.ToString(),
        };
    }

    /// <summary>从内容定义单点编译到公开武器投影（经内核 profile，避免二次逐字段拷贝）。</summary>
    public static ProjectedWeapon ToProjectedWeapon(WeaponDefinition definition)
        => ToProjectedWeapon(ToKernelProfile(definition));

    /// <summary>
    /// Derives the read model directly from the compiled kernel profile. The profile is the single
    /// compiled image of the weapon template, so no second field-by-field copy of WeaponDefinition
    /// exists in the projection path.
    /// </summary>
    public static ProjectedWeapon ToProjectedWeapon(WeaponProfile? profile)
    {
        if (profile is null)
        {
            throw new ArgumentNullException(nameof(profile));
        }

        var panel = profile.DamagePanel is { Count: > 0 } components
            ? components.Select(component => new ProjectedWeaponDamageComponent(
                AuthoritySkillCatalog.ToProjectedChannel(component.Channel), component.Amount)).ToArray()
            : [];
        var mode = profile.AttackMode switch
        {
            TargetMode.Group => ProjectedSkillTargetMode.Group,
            TargetMode.Random => ProjectedSkillTargetMode.Random,
            _ => ProjectedSkillTargetMode.Single,
        };
        return new ProjectedWeapon
        {
            Id = profile.Id,
            CategoryId = profile.CategoryId,
            TickModifier = profile.TickModifier,
            DamagePerHit = profile.DamagePerHit,
            HitCount = profile.HitCount,
            Range = profile.Range,
            TargetMode = mode,
            MaxTargets = mode == ProjectedSkillTargetMode.Single ? 1 : 0,
            AttackKind = profile.EffectiveKind == CombatWeaponKind.Magic ? "Magic" : "Physical",
            DamagePanel = panel,
            BaseDamage = panel.Sum(component => component.Amount),
            PhysicalCoefficientBasisPoints = profile.PhysicalCoefficientBasisPoints,
            MagicCoefficientBasisPoints = profile.MagicCoefficientBasisPoints,
            SegmentMultipliersBasisPoints = profile.SegmentMultipliersBasisPoints,
            CanSelectTargetsBehindUnits = profile.CanSelectTargetsBehindUnits,
            PatternWidth = profile.Targeting.Width,
            Affected = AuthoritySkillCatalog.ToProjectedAffected(profile.Targeting.Affected),
            RequiresOccupant = profile.Targeting.RequiresOccupant,
            Blocker = AuthoritySkillCatalog.ToProjectedBlocker(profile.Targeting.Blocker),
            CenterAnchored = profile.Targeting.IsCenterAnchored,
            AttributeGrade = profile.AttributeGrade,
        };
    }
}

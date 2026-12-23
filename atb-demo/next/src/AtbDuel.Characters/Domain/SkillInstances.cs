namespace AtbDuel.Characters;

/// <summary>Stable identity of one learned/equipped skill, distinct from its shared definition.</summary>
public readonly record struct SkillInstanceId(string Value)
{
    public override string ToString() => Value;
}

/// <summary>The concrete owner of a skill instance. Weapon ownership is per weapon instance, not weapon type.</summary>
public sealed record SkillOwnerRef(SkillOwnerKind Kind, string OwnerId)
{
    public static SkillOwnerRef Character(string characterInstanceId) =>
        new(SkillOwnerKind.Character, RequireId(characterInstanceId));

    public static SkillOwnerRef Weapon(string weaponInstanceId) =>
        new(SkillOwnerKind.Weapon, RequireId(weaponInstanceId));

    /// <summary>Public inventory ownership. Installation is represented by a slot reference, never by mutating this owner.</summary>
    public static SkillOwnerRef PublicLibrary(string libraryId = "public") =>
        new(SkillOwnerKind.PublicLibrary, RequireId(libraryId));

    private static string RequireId(string value) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Owner id is required.") : value;
}

public enum SkillOwnerKind
{
    Character = 0,
    Weapon = 1,
    PublicLibrary = 2,
}

/// <summary>Installation category. It is independent of the inventory/library that owns the skill instance.</summary>
public enum SkillKind
{
    Weapon = 0,
    Character = 1,
}

/// <summary>Shared domain entity contract for every concrete skill instance.</summary>
public abstract record Skill(
    SkillInstanceId Id,
    string DefinitionId,
    SkillKind Kind,
    int Level);

/// <summary>
/// A skill instance is the owned runtime/content identity. Its definition supplies effect
/// semantics; its order plans are private to this instance and bind the instance to order definitions. The effective level is resolved per delivery from Jar demand.
/// </summary>
public sealed record SkillInstance(
    SkillInstanceId Id,
    string DefinitionId,
    SkillOwnerRef Owner,
    IReadOnlyList<SkillOrderPlanDefinition> OrderPlans,
    SkillKind? SkillType = null,
    int Level = 1)
    : Skill(Id, DefinitionId, SkillType ?? ResolveLegacyKind(Owner), Level)
{
    public SkillInstance Validate()
    {
        if (string.IsNullOrWhiteSpace(Id.Value))
            throw new ArgumentException("Skill instance id is required.", nameof(Id));
        if (string.IsNullOrWhiteSpace(DefinitionId))
            throw new ArgumentException("Skill definition id is required.", nameof(DefinitionId));
        ArgumentNullException.ThrowIfNull(Owner);
        if (string.IsNullOrWhiteSpace(Owner.OwnerId))
            throw new ArgumentException("Skill owner id is required.", nameof(Owner));
        if (Level < 1)
            throw new ArgumentOutOfRangeException(nameof(Level), "Skill level must be at least 1.");
        if (Owner.Kind == SkillOwnerKind.PublicLibrary && SkillType is null)
            throw new ArgumentException("A public-inventory skill must declare whether it is a character skill or weapon skill.", nameof(SkillType));
        ArgumentNullException.ThrowIfNull(OrderPlans);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var orderDefinitions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plan in OrderPlans)
        {
            if (plan is null || string.IsNullOrWhiteSpace(plan.Id) ||
                string.IsNullOrWhiteSpace(plan.OrderDefinitionId) || plan.Difficulty < 0)
                throw new ArgumentException("Every skill order plan requires an id, order definition and non-negative difficulty.", nameof(OrderPlans));
            if (!ids.Add(plan.Id))
                throw new ArgumentException($"Duplicate order plan id '{plan.Id}'.", nameof(OrderPlans));
            if (!orderDefinitions.Add(plan.OrderDefinitionId))
                throw new ArgumentException($"Order definition '{plan.OrderDefinitionId}' is bound more than once to skill instance '{Id}'.", nameof(OrderPlans));
            var profile = plan.EffectProfile;
            if (profile?.EffectMultiplier is <= 0
                || profile?.Value is <= 0
                || profile?.Range is < 0
                || profile?.MaxTargets is <= 0
                || (profile?.Effect is { } effect && !Enum.IsDefined(effect))
                || (profile?.TargetSide is { } side && !Enum.IsDefined(side))
                || (profile?.TargetMode is { } mode && !Enum.IsDefined(mode)))
                throw new ArgumentException($"Skill order plan '{plan.Id}' has an invalid effect profile.", nameof(OrderPlans));
        }

        // Preserve the exact SkillInstance object. Slot collections store only its id, and resolving
        // that id from SkillLibrary must return this same object rather than a validated clone.
        return this;
    }

    public SkillOrderPlanDefinition? FindPlan(string planId) =>
        OrderPlans.FirstOrDefault(plan => string.Equals(plan.Id, planId, StringComparison.Ordinal));

    private static SkillKind ResolveLegacyKind(SkillOwnerRef owner) => owner.Kind switch
    {
        SkillOwnerKind.Character => SkillKind.Character,
        SkillOwnerKind.Weapon => SkillKind.Weapon,
        SkillOwnerKind.PublicLibrary => throw new ArgumentException("Public-inventory skills must declare their SkillType.", nameof(owner)),
        _ => throw new ArgumentOutOfRangeException(nameof(owner)),
    };
}

/// <summary>
/// Immutable public skill inventory. It may contain character and weapon skills together;
/// each SkillInstance keeps its identity while installed slots hold references to that identity.
/// Owner metadata on legacy instances is retained for migration only and is not the installation relation.
/// </summary>
public sealed class SkillLibrary
{
    private readonly IReadOnlyDictionary<SkillInstanceId, SkillInstance> _instances;

    public SkillLibrary(IEnumerable<SkillInstance>? instances = null)
    {
        var map = new Dictionary<SkillInstanceId, SkillInstance>();
        foreach (var raw in instances ?? [])
        {
            var instance = raw.Validate();
            if (!map.TryAdd(instance.Id, instance))
                throw new ArgumentException($"Duplicate skill instance id '{instance.Id}'.", nameof(instances));
        }
        _instances = map;
    }

    public IReadOnlyCollection<SkillInstance> Instances =>
        Array.AsReadOnly(_instances.Values.OrderBy(item => item.Id.Value, StringComparer.Ordinal).ToArray());

    public bool TryGet(SkillInstanceId id, out SkillInstance instance) =>
        _instances.TryGetValue(id, out instance!);

    public SkillLibrary Add(SkillInstance instance)
    {
        instance.Validate();
        if (_instances.ContainsKey(instance.Id))
            throw new InvalidOperationException($"Skill instance '{instance.Id}' already exists.");
        return new SkillLibrary(_instances.Values.Append(instance));
    }

    /// <summary>Remove only an uninstalled inventory instance; installed slots keep a valid reference.</summary>
    public SkillLibrary Remove(SkillInstanceId id, SkillInstallationRegistry installations)
    {
        ArgumentNullException.ThrowIfNull(installations);
        if (installations.IsInstalled(id))
            throw new InvalidOperationException($"Skill instance '{id}' is still installed in a role or weapon slot.");
        return Remove(id);
    }

    public SkillLibrary Remove(SkillInstanceId id)
    {
        if (!_instances.ContainsKey(id))
            return this;
        return new SkillLibrary(_instances.Values.Where(instance => instance.Id != id));
    }

    /// <summary>Legacy filtered view. New equipment code should use SkillKind and slot references.</summary>
    public SkillLibrary ForOwner(SkillOwnerRef owner) =>
        new(_instances.Values.Where(instance => instance.Owner == owner));

    public bool Contains(SkillInstanceId id) => _instances.ContainsKey(id);
}

/// <summary>
/// Character-owned skills plus a live view of the currently equipped weapon's library.
/// Weapon skills are not copied into the character library and reserve weapon skills are
/// intentionally absent from this view.
/// </summary>
public sealed class CharacterSkillLibrary
{
    public CharacterSkillLibrary(SkillLibrary characterSkills, SkillLibrary? currentWeaponSkills)
    {
        CharacterSkills = characterSkills ?? throw new ArgumentNullException(nameof(characterSkills));
        CurrentWeaponSkills = currentWeaponSkills ?? new SkillLibrary();
        if (CharacterSkills.Instances.Any(skill => skill.Owner.Kind != SkillOwnerKind.Character))
            throw new ArgumentException("Character skill library may contain only character-owned instances.", nameof(characterSkills));
        if (CurrentWeaponSkills.Instances.Any(skill => skill.Owner.Kind != SkillOwnerKind.Weapon))
            throw new ArgumentException("Current weapon skill view may contain only weapon-owned instances.", nameof(currentWeaponSkills));
    }

    public SkillLibrary CharacterSkills { get; }
    public SkillLibrary CurrentWeaponSkills { get; }

    /// <summary>Read-only concatenated view; underlying SkillInstance references and identities are preserved.</summary>
    public IReadOnlyList<SkillInstance> Available =>
        Array.AsReadOnly(CharacterSkills.Instances.Concat(CurrentWeaponSkills.Instances).ToArray());
}

/// <summary>Resolves legacy difficulty keys for compatibility and effect levels from delivered Jar demand.</summary>
public static class SkillPowerTierResolver
{
    public static SkillPowerTierDefinition Resolve(SkillDefinition definition, int orderDifficulty)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (orderDifficulty < 0)
            throw new ArgumentOutOfRangeException(nameof(orderDifficulty));

        var tiers = definition.PowerTiers ?? [];
        var tier = tiers.SingleOrDefault(item => item.Difficulty == orderDifficulty);
        if (tier is null)
            throw new InvalidOperationException(
                $"Skill '{definition.Id}' has no authored power tier for order difficulty {orderDifficulty}.");
        return tier;
    }

    /// <summary>Choose the strongest tier whose authored Jar demand threshold is met by this order's actual requirements.</summary>
    /// <summary>Resolve a tier from the complete authored Jar recipe, counting empty and filled Jar requirements alike.</summary>
    public static SkillPowerTierDefinition? ResolveForResourceDemand(
        SkillDefinition definition,
        IEnumerable<OrderRequirement> requirements)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        return ResolveForResourceDemand(
            definition,
            requirements.Sum(requirement => (long)requirement.Count));
    }

    public static SkillPowerTierDefinition? ResolveForResourceDemand(SkillDefinition definition, long totalJars)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (totalJars < 0)
            throw new ArgumentOutOfRangeException(nameof(totalJars));
        return definition.PowerTiers?
            .Where(tier => tier.MinimumTotalJars <= totalJars)
            .OrderBy(tier => tier.Level > 0 ? tier.Level : tier.MinimumTotalJars)
            .ThenBy(tier => tier.MinimumTotalJars)
            .LastOrDefault();
    }

    public static int ResolveValue(SkillDefinition definition, SkillPowerTierDefinition tier)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(tier);
        var profile = tier.EffectProfile;
        if (profile?.Value is int explicitValue)
            return explicitValue;
        if (profile?.EffectMultiplier is decimal multiplier)
            return Math.Max(1, (int)Math.Round(definition.Value * multiplier, MidpointRounding.AwayFromZero));
        return tier.Value;
    }

    public static IReadOnlyList<string> Validate(SkillDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();
        var seen = new HashSet<int>();
        var seenLevels = new HashSet<int>();
        foreach (var tier in definition.PowerTiers ?? [])
        {
            if (tier is null || tier.Level < 0 || tier.Difficulty < 0 || tier.Value <= 0 || tier.MaxTargets <= 0 || tier.MinimumTotalJars <= 0)
            {
                errors.Add($"Skill '{definition.Id}' contains an invalid power tier.");
                continue;
            }
            var profile = tier.EffectProfile;
            if (profile?.EffectMultiplier is <= 0
                || profile?.Value is <= 0
                || profile?.Range is < 0
                || profile?.MaxTargets is <= 0
                || (profile?.Effect is { } effect && !Enum.IsDefined(effect))
                || (profile?.TargetSide is { } side && !Enum.IsDefined(side))
                || (profile?.TargetMode is { } mode && !Enum.IsDefined(mode)))
            {
                errors.Add($"Skill '{definition.Id}' contains an invalid effect profile for difficulty {tier.Difficulty}.");
                continue;
            }
            if (!seen.Add(tier.Difficulty))
                errors.Add($"Skill '{definition.Id}' declares difficulty {tier.Difficulty} more than once.");
            if (tier.Level > 0 && !seenLevels.Add(tier.Level))
                errors.Add($"Skill '{definition.Id}' declares level {tier.Level} more than once.");
        }

        var orderedLevels = (definition.PowerTiers ?? []).Where(tier => tier is not null && tier.Level > 0).OrderBy(tier => tier.Level).ToArray();
        for (var index = 1; index < orderedLevels.Length; index++)
        {
            if (orderedLevels[index].MinimumTotalJars <= orderedLevels[index - 1].MinimumTotalJars)
                errors.Add($"Skill '{definition.Id}' must require strictly more Jars for each higher level.");
        }
        return errors;
    }
}

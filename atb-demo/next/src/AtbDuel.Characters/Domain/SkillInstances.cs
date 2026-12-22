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

    private static string RequireId(string value) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Owner id is required.") : value;
}

public enum SkillOwnerKind
{
    Character = 0,
    Weapon = 1,
}

/// <summary>
/// A skill instance is the owned runtime/content identity. Its definition supplies effect
/// semantics; its order plans are private to this instance and may select explicit power tiers.
/// </summary>
public sealed record SkillInstance(
    SkillInstanceId Id,
    string DefinitionId,
    SkillOwnerRef Owner,
    IReadOnlyList<SkillOrderPlanDefinition> OrderPlans)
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
        }

        return this with { OrderPlans = Array.AsReadOnly(OrderPlans.ToArray()) };
    }

    public SkillOrderPlanDefinition? FindPlan(string planId) =>
        OrderPlans.FirstOrDefault(plan => string.Equals(plan.Id, planId, StringComparison.Ordinal));
}

/// <summary>
/// Immutable, owner-scoped skill library. Add/remove operations return a new library;
/// callers cannot mutate a shared weapon definition or another weapon's skill instances.
/// </summary>
public sealed class SkillLibrary
{
    private readonly IReadOnlyDictionary<SkillInstanceId, SkillInstance> _instances;

    public SkillLibrary(IEnumerable<SkillInstance>? instances = null)
    {
        var map = new Dictionary<SkillInstanceId, SkillInstance>();
        SkillOwnerRef? libraryOwner = null;
        foreach (var raw in instances ?? [])
        {
            var instance = raw.Validate();
            if (libraryOwner is not null && libraryOwner != instance.Owner)
                throw new ArgumentException("A SkillLibrary may contain instances from only one concrete owner.", nameof(instances));
            libraryOwner = instance.Owner;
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

    public SkillLibrary Remove(SkillInstanceId id)
    {
        if (!_instances.ContainsKey(id))
            return this;
        return new SkillLibrary(_instances.Values.Where(instance => instance.Id != id));
    }

    public SkillLibrary ForOwner(SkillOwnerRef owner) =>
        new(_instances.Values.Where(instance => instance.Owner == owner));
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

/// <summary>Resolves only an exact authored difficulty tier; no implicit scaling formula is applied.</summary>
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

    public static IReadOnlyList<string> Validate(SkillDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();
        var seen = new HashSet<int>();
        foreach (var tier in definition.PowerTiers ?? [])
        {
            if (tier is null || tier.Difficulty < 0 || tier.Value <= 0 || tier.MaxTargets <= 0 || tier.MinimumTotalJars <= 0)
            {
                errors.Add($"Skill '{definition.Id}' contains an invalid power tier.");
                continue;
            }
            if (!seen.Add(tier.Difficulty))
                errors.Add($"Skill '{definition.Id}' declares difficulty {tier.Difficulty} more than once.");
        }
        return errors;
    }
}

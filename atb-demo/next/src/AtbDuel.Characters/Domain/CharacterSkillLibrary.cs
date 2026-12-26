using System.Security.Cryptography;
using System.Text;

namespace AtbDuel.Characters;

/// <summary>
/// Factories and reconciliation for skill-scroll instances. A SkillInstanceId identifies the
/// scroll itself; ownership is the explicit membership relation in a player's seat SkillLibrary,
/// never a prefix encoded into the instance identity. Orders travel with the instance.
/// </summary>
public static class SkillInventoryFactory
{
    /// <summary>
    /// Creates deterministic starter-scroll identities for a newly granted seat inventory.
    /// The seat namespace is only an input for stable starter IDs; it is not stored as ownership
    /// metadata and is never used to infer the scroll's current holder.
    /// </summary>
    public static SkillLibrary BuildFresh(string grantNamespace, IEnumerable<SkillDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (string.IsNullOrWhiteSpace(grantNamespace))
            throw new ArgumentException("A starter grant namespace is required.", nameof(grantNamespace));

        var instances = definitions
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Select(definition => BuildStarterInstance(grantNamespace, definition))
            .ToArray();
        return new SkillLibrary(instances);
    }

    /// <summary>Compatibility overload for legacy callers that used a character identity as a grant namespace.</summary>
    public static SkillLibrary BuildFresh(CharacterInstanceId grantNamespace, IEnumerable<SkillDefinition> definitions)
        => BuildFresh(grantNamespace.Value, definitions);

    /// <summary>
    /// Keeps every valid scroll in this seat inventory, including same-definition instances.
    /// Ownership is established by the containing SkillLibrary, so legacy IDs that happen to
    /// contain an earlier character ID remain valid after migration.
    /// </summary>
    public static SkillLibrary Reconcile(
        IEnumerable<SkillDefinition> definitions,
        IEnumerable<SkillInstance>? existing)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var byDefinitionId = definitions.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
        var kept = new Dictionary<SkillInstanceId, SkillInstance>();
        foreach (var instance in existing ?? [])
        {
            if (instance is null
                || string.IsNullOrWhiteSpace(instance.Id.Value)
                || !byDefinitionId.TryGetValue(instance.DefinitionId, out var definition)
                || instance.Kind != definition.Kind)
            {
                continue;
            }

            if (!kept.TryAdd(instance.Id, instance.Validate()))
                throw new ArgumentException($"Duplicate skill instance identity '{instance.Id}' in one seat inventory.", nameof(existing));
        }

        return new SkillLibrary(kept.Values);
    }

    /// <summary>Creates a new scroll instance to be added to the active seat inventory.</summary>
    public static SkillInstance CreateAdditionalInstance(SkillDefinition definition, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(library);
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Skill definition identity is required.", nameof(definition));

        // Additional scrolls use random global IDs. The ID is unchanged when its holder changes.
        var instanceId = new SkillInstanceId($"skill:{Guid.NewGuid():N}");
        return new SkillInstance(instanceId, definition.Id, definition.Kind, []).Validate();
    }

    private static SkillInstance BuildStarterInstance(string grantNamespace, SkillDefinition definition)
    {
        var identityMaterial = Encoding.UTF8.GetBytes($"{grantNamespace}\0{definition.Id}");
        var digest = Convert.ToHexString(SHA256.HashData(identityMaterial)).ToLowerInvariant();
        return new SkillInstance(
            new SkillInstanceId($"skill:starter:{digest}"),
            definition.Id,
            definition.Kind,
            []).Validate();
    }
}


/// <summary>Compatibility facade for callers compiled against the former character-owned inventory name.</summary>
public static class CharacterSkillLibrary
{
    public static SkillLibrary BuildFresh(string grantNamespace, IEnumerable<SkillDefinition> definitions)
        => SkillInventoryFactory.BuildFresh(grantNamespace, definitions);

    public static SkillLibrary BuildFresh(CharacterInstanceId grantNamespace, IEnumerable<SkillDefinition> definitions)
        => SkillInventoryFactory.BuildFresh(grantNamespace, definitions);

    public static SkillLibrary Reconcile(IEnumerable<SkillDefinition> definitions, IEnumerable<SkillInstance> existing)
        => SkillInventoryFactory.Reconcile(definitions, existing);

    public static SkillInstance CreateAdditionalInstance(SkillDefinition definition, SkillLibrary existing)
        => SkillInventoryFactory.CreateAdditionalInstance(definition, existing);
}

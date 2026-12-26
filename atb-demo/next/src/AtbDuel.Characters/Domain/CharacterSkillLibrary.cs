using System.Security.Cryptography;
using System.Text;

namespace AtbDuel.Characters;

/// <summary>
/// Factories and reconciliation for skill-scroll instances. A SkillInstanceId identifies the
/// scroll itself; ownership is the explicit membership relation in a character's SkillLibrary,
/// never a prefix encoded into the instance identity. Orders travel with the instance.
/// </summary>
public static class CharacterSkillLibrary
{
    /// <summary>
    /// Creates deterministic starter-scroll identities for a newly granted inventory. The
    /// character ID is only an input namespace for stable replay; it is not stored in the ID and
    /// is never used to infer the scroll's current holder.
    /// </summary>
    public static SkillLibrary BuildFresh(CharacterInstanceId grantNamespace, IEnumerable<SkillDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (string.IsNullOrWhiteSpace(grantNamespace.Value))
            throw new ArgumentException("A starter grant namespace is required.", nameof(grantNamespace));

        var instances = definitions
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Select(definition => BuildStarterInstance(grantNamespace, definition))
            .ToArray();
        return new SkillLibrary(instances);
    }

    /// <summary>
    /// Keeps every valid scroll in this character's inventory, including transferred and
    /// same-definition instances. Ownership is established by the containing character library,
    /// so legacy IDs that happen to contain an earlier holder's character id remain valid.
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
                throw new ArgumentException($"Duplicate skill instance identity '{instance.Id}' in one character inventory.", nameof(existing));
        }

        return new SkillLibrary(kept.Values);
    }

    /// <summary>Creates a new, independently owned scroll for a definition.</summary>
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

    private static SkillInstance BuildStarterInstance(CharacterInstanceId grantNamespace, SkillDefinition definition)
    {
        var identityMaterial = Encoding.UTF8.GetBytes($"{grantNamespace.Value}\0{definition.Id}");
        var digest = Convert.ToHexString(SHA256.HashData(identityMaterial)).ToLowerInvariant();
        return new SkillInstance(
            new SkillInstanceId($"skill:starter:{digest}"),
            definition.Id,
            definition.Kind,
            []).Validate();
    }
}

namespace AtbDuel.Characters;

/// <summary>
/// Factories and reconciliation for skill-scroll instances. A SkillInstanceId identifies the
/// scroll itself; ownership is the explicit membership relation in a character's SkillLibrary,
/// never a prefix encoded into the instance identity. Orders travel with the instance.
/// </summary>
public static class CharacterSkillLibrary
{
    /// <summary>Creates the starter scrolls granted to a new character from the skill catalog.</summary>
    public static SkillLibrary BuildFresh(IEnumerable<SkillDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var instances = definitions
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Select(BuildInstance)
            .ToArray();
        return new SkillLibrary(instances);
    }

    /// <summary>
    /// Keeps every valid scroll in this character's inventory, including transferred and
    /// same-definition instances. Ownership is established by the containing character library,
    /// so legacy IDs that happen to contain an earlier owner's character id remain valid.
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

            kept.TryAdd(instance.Id, instance.Validate());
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

        // The identity is global to the scroll, not derived from its current holder. Moving the
        // scroll between character libraries therefore never changes its ID or order ownership.
        var instanceId = new SkillInstanceId($"skill:{Guid.NewGuid():N}");
        return new SkillInstance(instanceId, definition.Id, definition.Kind, []).Validate();
    }

    private static SkillInstance BuildInstance(SkillDefinition definition)
        => new SkillInstance(
            new SkillInstanceId($"skill:{Guid.NewGuid():N}"),
            definition.Id,
            definition.Kind,
            []).Validate();
}

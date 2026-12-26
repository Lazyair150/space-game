namespace AtbDuel.Characters;

/// <summary>
/// Ownership rule for skill individuals: a skill individual belongs to exactly one character
/// individual, and its identity is derived from that owner. A character's skill library holds one
/// concrete instance per skill definition it owns; order configurations live on those instances.
/// </summary>
public static class CharacterSkillLibrary
{
    public static SkillInstanceId InstanceIdFor(CharacterInstanceId characterId, string skillDefinitionId)
    {
        if (string.IsNullOrWhiteSpace(characterId.Value))
            throw new ArgumentException("Character instance identity is required.", nameof(characterId));
        if (string.IsNullOrWhiteSpace(skillDefinitionId))
            throw new ArgumentException("Skill definition identity is required.", nameof(skillDefinitionId));
        return new SkillInstanceId($"character:{characterId.Value}/skill:{skillDefinitionId}");
    }

    public static string InstancePrefix(CharacterInstanceId characterId) => $"character:{characterId.Value}/skill:";

    public static bool IsOwnedBy(SkillInstanceId instanceId, CharacterInstanceId characterId)
        => instanceId.Value.StartsWith(InstancePrefix(characterId), StringComparison.Ordinal);

    /// <summary>Fresh library: one empty-order instance per definition.</summary>
    public static SkillLibrary BuildFresh(CharacterInstanceId characterId, IEnumerable<SkillDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var instances = definitions
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Select(definition => BuildInstance(characterId, definition))
            .ToArray();
        return new SkillLibrary(instances);
    }

    /// <summary>
    /// Keeps valid owned instances (including their configured orders), adds one instance for each
    /// missing definition and drops foreign or unknown instances. Deterministic for a given input.
    /// </summary>
    public static SkillLibrary Reconcile(
        CharacterInstanceId characterId,
        IEnumerable<SkillDefinition> definitions,
        IEnumerable<SkillInstance>? existing)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var byDefinitionId = definitions.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
        var kept = new Dictionary<string, SkillInstance>(StringComparer.Ordinal);
        foreach (var instance in existing ?? [])
        {
            if (instance is null
                || !byDefinitionId.TryGetValue(instance.DefinitionId, out var definition)
                || instance.Kind != definition.Kind
                || !IsOwnedBy(instance.Id, characterId))
            {
                continue;
            }

            kept.TryAdd(definition.Id, instance.Validate());
        }

        var instances = new List<SkillInstance>(byDefinitionId.Count);
        foreach (var definition in byDefinitionId.Values.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            instances.Add(kept.TryGetValue(definition.Id, out var existingInstance)
                ? existingInstance
                : BuildInstance(characterId, definition));
        }

        return new SkillLibrary(instances);
    }

    private static SkillInstance BuildInstance(CharacterInstanceId characterId, SkillDefinition definition)
        => new SkillInstance(
            InstanceIdFor(characterId, definition.Id),
            definition.Id,
            definition.Kind,
            []).Validate();
}

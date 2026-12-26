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
    /// Keeps every valid owned instance (including multiple instances of the same definition and
    /// their independent orders), adds one starter instance only for definitions with no instance,
    /// and drops foreign or unknown instances. Existing instance identities are never collapsed.
    /// </summary>
    public static SkillLibrary Reconcile(
        CharacterInstanceId characterId,
        IEnumerable<SkillDefinition> definitions,
        IEnumerable<SkillInstance>? existing)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var byDefinitionId = definitions.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
        var kept = new Dictionary<SkillInstanceId, SkillInstance>();
        foreach (var instance in existing ?? [])
        {
            if (instance is null
                || !byDefinitionId.TryGetValue(instance.DefinitionId, out var definition)
                || instance.Kind != definition.Kind
                || !IsOwnedBy(instance.Id, characterId))
            {
                continue;
            }

            kept.TryAdd(instance.Id, instance.Validate());
        }

        var instances = kept.Values.ToList();
        foreach (var definition in byDefinitionId.Values.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            if (!instances.Any(instance => string.Equals(instance.DefinitionId, definition.Id, StringComparison.Ordinal)))
                instances.Add(BuildInstance(characterId, definition));
        }

        return new SkillLibrary(instances);
    }

    /// <summary>Creates another independent scroll for a definition already present in a library.</summary>
    public static SkillInstance CreateAdditionalInstance(
        CharacterInstanceId characterId,
        SkillDefinition definition,
        SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (string.IsNullOrWhiteSpace(characterId.Value))
            throw new ArgumentException("Character instance identity is required.", nameof(characterId));
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Skill definition identity is required.", nameof(definition));

        var baseId = InstanceIdFor(characterId, definition.Id).Value;
        var existingIds = library.Instances.Select(instance => instance.Id.Value).ToHashSet(StringComparer.Ordinal);
        var ordinal = 2;
        string candidate;
        do
        {
            candidate = $"{baseId}/instance:{ordinal++}";
        } while (existingIds.Contains(candidate));

        return new SkillInstance(
            new SkillInstanceId(candidate),
            definition.Id,
            definition.Kind,
            []).Validate();
    }

    private static SkillInstance BuildInstance(CharacterInstanceId characterId, SkillDefinition definition)
        => new SkillInstance(
            InstanceIdFor(characterId, definition.Id),
            definition.Id,
            definition.Kind,
            []).Validate();
}

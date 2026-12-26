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
    /// their independent orders), and drops foreign or unknown instances. Missing definitions are
    /// not silently recreated: inventory membership is player-owned state, not a mirror of catalog.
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

        return new SkillLibrary(kept.Values);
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

        // A deleted scroll's identity must never be recycled. An ordinal derived only from
        // the current inventory would reuse "/instance:2" after that instance was deleted,
        // allowing stale commands, replays or UI references to target a different scroll.
        var instanceId = new SkillInstanceId(
            $"{InstanceIdFor(characterId, definition.Id).Value}/instance:{Guid.NewGuid():N}");

        return new SkillInstance(
            instanceId,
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

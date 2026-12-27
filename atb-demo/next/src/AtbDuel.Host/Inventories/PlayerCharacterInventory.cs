namespace AtbDuel.Host;

/// <summary>
/// Owns player character individuals: stable instance identity, seat ownership, template binding,
/// intrinsic profile and the legacy loadout compatibility field. Composition is stored separately.
/// </summary>
internal sealed class PlayerCharacterInventory
{
    internal Dictionary<string, PlayerOwnedCharacterProfile> Records { get; } = new(StringComparer.Ordinal);

    public bool TryGet(string characterInstanceId, out PlayerOwnedCharacterProfile character)
        => Records.TryGetValue(characterInstanceId, out character!);

    public void Add(PlayerOwnedCharacterProfile character)
        => Records.Add(character.CharacterInstanceId, character);

    public bool TryAdd(PlayerOwnedCharacterProfile character)
        => Records.TryAdd(character.CharacterInstanceId, character);

    public void Replace(PlayerOwnedCharacterProfile character)
        => Records[character.CharacterInstanceId] = character;

    public bool Remove(string characterInstanceId)
        => Records.Remove(characterInstanceId);

    public void Clear() => Records.Clear();
}

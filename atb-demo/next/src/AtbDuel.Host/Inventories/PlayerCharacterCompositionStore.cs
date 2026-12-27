using AtbDuel.Authority;

namespace AtbDuel.Host;

/// <summary>
/// Owns the independent composition relation for each character individual. Equipment and skill
/// inventories own their instances; this store retains only stable instance references and slot data.
/// </summary>
internal sealed class PlayerCharacterCompositionStore
{
    internal Dictionary<string, PreparationSlotSelection> Selections { get; } = new(StringComparer.Ordinal);

    public bool TryGet(string characterInstanceId, out PreparationSlotSelection selection)
        => Selections.TryGetValue(characterInstanceId, out selection!);

    public void Save(string characterInstanceId, PreparationSlotSelection selection)
        => Selections[characterInstanceId] = selection;

    public void Add(string characterInstanceId, PreparationSlotSelection selection)
        => Selections.Add(characterInstanceId, selection);

    public bool TryAdd(string characterInstanceId, PreparationSlotSelection selection)
        => Selections.TryAdd(characterInstanceId, selection);

    public PreparationSlotSelection? GetOrDefault(string characterInstanceId)
        => Selections.GetValueOrDefault(characterInstanceId);

    public bool TryRemove(string characterInstanceId, out PreparationSlotSelection selection)
        => Selections.Remove(characterInstanceId, out selection!);

    public bool Remove(string characterInstanceId)
        => Selections.Remove(characterInstanceId);

    public void Clear() => Selections.Clear();
}

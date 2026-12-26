namespace AtbDuel.Characters;

/// <summary>How a resolved damage event is applied to armor pools and true HP.</summary>
public enum SettlementMode
{
    /// <summary>Standard: channel resistance, sequential armor absorption, overflow to true HP.</summary>
    ArmorAbsorption = 0,

    /// <summary>Direct HP: every channel damage bypasses armor and resistance and hits true HP.</summary>
    DirectHp = 1,
}

/// <summary>
/// Rule strategy concept: damage settlement. The kernel resolves weapon and skill effects
/// through the compiled policy; replacing this concept changes how damage lands without
/// touching action definitions or settlement flow.
/// </summary>
public sealed class SettlementDefinition
{
    public SettlementDefinition(string id, SettlementMode mode)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Settlement id is required.", nameof(id));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), $"Unknown settlement mode '{mode}'.");

        Id = id;
        Mode = mode;
    }

    public string Id { get; }
    public SettlementMode Mode { get; }

    public static SettlementDefinition Standard { get; } = new("armor-absorption", SettlementMode.ArmorAbsorption);

    public static SettlementDefinition DirectHp { get; } = new("direct-hp", SettlementMode.DirectHp);
}

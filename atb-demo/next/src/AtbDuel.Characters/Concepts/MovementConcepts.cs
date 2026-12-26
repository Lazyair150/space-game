namespace AtbDuel.Characters;

/// <summary>How survivors are arranged when a round ends.</summary>
public enum MovementMode
{
    /// <summary>Standard: compact survivors toward the enemy in front-first home order.</summary>
    CompactFrontFirst = 0,

    /// <summary>Hold positions: dead units are removed but survivors keep their cells.</summary>
    HoldPositions = 1,
}

/// <summary>
/// Rule strategy concept: round-end movement. The kernel's Compaction stage delegates to the
/// compiled policy; a hold policy is a legal absence of movement, not a missing rule.
/// </summary>
public sealed class MovementDefinition
{
    public MovementDefinition(string id, MovementMode mode)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Movement id is required.", nameof(id));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), $"Unknown movement mode '{mode}'.");

        Id = id;
        Mode = mode;
    }

    public string Id { get; }
    public MovementMode Mode { get; }

    public static MovementDefinition Standard { get; } = new("compact-front-first", MovementMode.CompactFrontFirst);

    public static MovementDefinition HoldPositions { get; } = new("hold-positions", MovementMode.HoldPositions);
}

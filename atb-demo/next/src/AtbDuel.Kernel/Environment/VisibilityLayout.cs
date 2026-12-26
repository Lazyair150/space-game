namespace AtbDuel.Kernel;

/// <summary>
/// Kernel runtime form of the visibility environment concept. Owns the initial public reveal
/// state of the current/reserve weapon slots, the reveal triggers and a deterministic
/// signature used by configuration digests and replay validation. Kernel flow asks this
/// layout at disclosure points instead of hard-coding reveal booleans in action code.
/// </summary>
internal sealed class VisibilityLayout
{
    public VisibilityLayout(
        string id,
        bool initialCurrentRevealed,
        bool initialReserveRevealed,
        bool revealOnSwitch,
        bool revealOnUse)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Visibility id is required.", nameof(id));

        Id = id;
        InitialCurrentRevealed = initialCurrentRevealed;
        InitialReserveRevealed = initialReserveRevealed;
        RevealOnSwitch = revealOnSwitch;
        RevealOnUse = revealOnUse;
        Signature = $"v1|{id}|c={(initialCurrentRevealed ? 1 : 0)}|r={(initialReserveRevealed ? 1 : 0)}|switch={(revealOnSwitch ? 1 : 0)}|use={(revealOnUse ? 1 : 0)}";
    }

    public string Id { get; }

    /// <summary>Whether the weapon in slot 1 (current) starts publicly revealed.</summary>
    public bool InitialCurrentRevealed { get; }

    /// <summary>Whether the weapon in slot 2 (reserve) starts publicly revealed.</summary>
    public bool InitialReserveRevealed { get; }

    /// <summary>Whether a prep.switch discloses the incoming and outgoing weapons.</summary>
    public bool RevealOnSwitch { get; }

    /// <summary>Whether a resolving weapon attack discloses the acting unit's current weapon.</summary>
    public bool RevealOnUse { get; }

    /// <summary>Deterministic identity of this disclosure configuration.</summary>
    public string Signature { get; }

    public bool InitiallyRevealed(int ordinal) => ordinal switch
    {
        1 => InitialCurrentRevealed,
        2 => InitialReserveRevealed,
        _ => throw new ArgumentOutOfRangeException(nameof(ordinal), "Weapon instance ordinal must be 1 or 2."),
    };

    public static VisibilityLayout Default { get; } = new(
        "standard",
        initialCurrentRevealed: true,
        initialReserveRevealed: false,
        revealOnSwitch: true,
        revealOnUse: true);
}

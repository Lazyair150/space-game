namespace AtbDuel.Characters;

/// <summary>
/// How a combatant without a current weapon behaves under the unarmed capability.
/// NoAttack makes the absence of a weapon a real absence: the basic attack action is
/// illegal instead of silently falling back to a fictional weapon.
/// </summary>
public enum UnarmedMode
{
    NoAttack = 0,
    BasicStrike = 1,
}

/// <summary>
/// Environment/rule concept: the unarmed strike capability granted when a unit has no
/// current weapon. Replacing this concept changes bare-handed combat without adding a
/// hidden weapon instance or editing the kernel action pipeline.
/// </summary>
public sealed record UnarmedDefinition
{
    public UnarmedDefinition(
        string id,
        UnarmedMode mode,
        int damagePerHit = 1,
        int range = 1,
        int hitCount = 1)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Unarmed concept id is required.", nameof(id));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), "Unknown unarmed mode.");
        if (damagePerHit < 0 || range < 0 || hitCount < 1)
            throw new ArgumentOutOfRangeException(nameof(damagePerHit), "Unarmed strike parameters are invalid.");

        Id = id;
        Mode = mode;
        DamagePerHit = mode == UnarmedMode.BasicStrike ? damagePerHit : 0;
        Range = mode == UnarmedMode.BasicStrike ? range : 0;
        HitCount = mode == UnarmedMode.BasicStrike ? hitCount : 0;
    }

    public string Id { get; }
    public UnarmedMode Mode { get; }
    public int DamagePerHit { get; }
    public int Range { get; }
    public int HitCount { get; }

    public static UnarmedDefinition Standard { get; } = new("unarmed-basic", UnarmedMode.BasicStrike, 1, 1, 1);

    /// <summary>No unarmed capability: a weaponless unit cannot perform the basic attack.</summary>
    public static UnarmedDefinition None { get; } = new("unarmed-none", UnarmedMode.NoAttack);

    public string Signature => $"{Id}:{Mode}:{DamagePerHit}:{Range}:{HitCount}";
}

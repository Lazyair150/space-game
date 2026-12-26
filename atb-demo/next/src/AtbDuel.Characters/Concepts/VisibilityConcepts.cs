namespace AtbDuel.Characters;

/// <summary>Which weapon identities of a unit are publicly known when a battle starts.</summary>
public enum InitialWeaponVisibility
{
    /// <summary>The current weapon is public; the reserve weapon stays hidden until the rules reveal it.</summary>
    CurrentOnly = 0,

    /// <summary>Both the current and reserve weapon identities are public from the start.</summary>
    All = 1,

    /// <summary>Neither weapon identity is public until a reveal rule discloses it.</summary>
    None = 2,
}

/// <summary>
/// Environment concept: visibility. Describes how information about weapon identities is
/// disclosed during an encounter: which weapon slots start out publicly known, whether a weapon
/// becomes public when it is used to attack, and whether switching weapons discloses the weapons
/// involved. The kernel stores the resulting reveal state on the battle and only asks this
/// concept when a reveal trigger occurs; projection then withholds identities that are still
/// unrevealed from non-owner views and event payloads. Replacing this concept changes disclosure
/// rules without changing kernel flow, command handling or projection code.
/// </summary>
public sealed class VisibilityDefinition
{
    public VisibilityDefinition(
        string id,
        InitialWeaponVisibility initialWeapons = InitialWeaponVisibility.CurrentOnly,
        bool revealOnSwitch = true,
        bool revealOnUse = true)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Visibility id is required.", nameof(id));
        if (!Enum.IsDefined(initialWeapons))
            throw new ArgumentOutOfRangeException(
                nameof(initialWeapons),
                $"Unknown initial weapon visibility '{initialWeapons}'.");

        Id = id;
        InitialWeapons = initialWeapons;
        RevealOnSwitch = revealOnSwitch;
        RevealOnUse = revealOnUse;
    }

    public string Id { get; }

    /// <summary>Public knowledge of weapon identities at battle start.</summary>
    public InitialWeaponVisibility InitialWeapons { get; }

    /// <summary>Whether switching weapons discloses the incoming and outgoing weapon identities.</summary>
    public bool RevealOnSwitch { get; }

    /// <summary>Whether attacking with the current weapon discloses that weapon's identity.</summary>
    public bool RevealOnUse { get; }

    /// <summary>Baseline disclosure: current weapons are public, reserves are hidden; use and switch reveal.</summary>
    public static VisibilityDefinition Standard { get; } =
        new("standard", InitialWeaponVisibility.CurrentOnly, revealOnSwitch: true, revealOnUse: true);
}

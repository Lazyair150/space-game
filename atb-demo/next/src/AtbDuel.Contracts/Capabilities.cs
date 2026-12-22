namespace AtbDuel.Contracts;

/// <summary>Stable ids of kernel capabilities required by baseline actions.</summary>
public static class CoreCapabilityIds
{
    public const string PrepSwap = "core.prep.swap";
    public const string PrepSwitch = "core.prep.switch";
    public const string CombatAttack = "core.combat.attack";
    public const string CombatUseSkill = "core.combat.use-skill";
    public const string CombatOrder = "core.combat.order";
}

public enum CapabilityAvailability
{
    Available = 0,
    Disabled = 1,
    Unregistered = 2,
}

public enum ModuleAvailability
{
    Available = 0,
    Disabled = 1,
    Unregistered = 2,
    MissingCapability = 3,
}

/// <summary>Read-only availability state of a capability; no behavior is implied when unavailable.</summary>
public sealed record CapabilityState
{
    public required string CapabilityId { get; init; }
    public required CapabilityAvailability Availability { get; init; }
}

/// <summary>Read-only availability state of a module kind (not module content or instance state).</summary>
public sealed record ModuleKindState
{
    public required string ModuleKind { get; init; }
    public required ModuleAvailability Availability { get; init; }
    public required IReadOnlyList<string> RequiredCapabilities { get; init; }
}

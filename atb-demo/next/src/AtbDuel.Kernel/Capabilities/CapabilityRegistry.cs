namespace AtbDuel.Kernel;

internal enum CapabilityAvailability
{
    Available = 0,
    Disabled = 1,
    Unregistered = 2,
}

internal enum ModuleAvailability
{
    Available = 0,
    Disabled = 1,
    Unregistered = 2,
    MissingCapability = 3,
}

/// <summary>Stable capability ids required by the baseline kernel actions.</summary>
internal static class KernelCapabilities
{
    public const string PrepSwap = "core.prep.swap";
    public const string PrepSwitch = "core.prep.switch";
    public const string CombatAttack = "core.combat.attack";
    public const string CombatUseSkill = "core.combat.use-skill";

    public static readonly IReadOnlyList<string> BaselineIds =
    [
        PrepSwap,
        PrepSwitch,
        CombatAttack,
        CombatUseSkill,
    ];
}

/// <summary>
/// Immutable capability availability registry. Registering, disabling or removing a capability
/// yields a new registry (no shared mutation); queries never invent behavior for missing entries.
/// </summary>
internal sealed class CapabilityRegistry
{
    private readonly Dictionary<string, bool> _enabledById;

    private CapabilityRegistry(Dictionary<string, bool> enabledById)
    {
        _enabledById = enabledById;
    }

    public static CapabilityRegistry Empty { get; } = new(new Dictionary<string, bool>(StringComparer.Ordinal));

    public static CapabilityRegistry Baseline { get; } = CreateBaseline();

    public IReadOnlyCollection<string> Ids =>
        _enabledById.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray();

    public CapabilityAvailability Query(string? capabilityId)
    {
        if (string.IsNullOrEmpty(capabilityId) || !_enabledById.TryGetValue(capabilityId, out var enabled))
        {
            return CapabilityAvailability.Unregistered;
        }

        return enabled ? CapabilityAvailability.Available : CapabilityAvailability.Disabled;
    }

    public bool IsAvailable(string? capabilityId) => Query(capabilityId) == CapabilityAvailability.Available;

    public CapabilityRegistry WithEnabled(string capabilityId) => WithState(capabilityId, enabled: true);

    public CapabilityRegistry WithDisabled(string capabilityId) => WithState(capabilityId, enabled: false);

    public CapabilityRegistry Without(string capabilityId)
    {
        ValidateId(capabilityId);
        var copy = Copy();
        copy.Remove(capabilityId);
        return new CapabilityRegistry(copy);
    }

    private CapabilityRegistry WithState(string capabilityId, bool enabled)
    {
        ValidateId(capabilityId);
        var copy = Copy();
        copy[capabilityId] = enabled;
        return new CapabilityRegistry(copy);
    }

    private Dictionary<string, bool> Copy() => new(_enabledById, StringComparer.Ordinal);

    private static CapabilityRegistry CreateBaseline()
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var id in KernelCapabilities.BaselineIds)
        {
            map[id] = true;
        }

        return new CapabilityRegistry(map);
    }

    private static void ValidateId(string capabilityId)
    {
        if (string.IsNullOrWhiteSpace(capabilityId))
        {
            throw new ArgumentException("Capability id is required.", nameof(capabilityId));
        }
    }
}

/// <summary>
/// Declarative module-kind availability (not module content or runtime state). Content/domain
/// layers own templates and instances; this registry only answers whether a kind is enabled and
/// has all required capabilities, so missing modules are rejected instead of simulated.
/// </summary>
internal sealed record ModuleKindRegistration(
    string ModuleKind,
    IReadOnlyList<string> RequiredCapabilities,
    bool Enabled = true);

internal sealed class ModuleKindRegistry
{
    private readonly Dictionary<string, ModuleKindRegistration> _modules;

    private ModuleKindRegistry(Dictionary<string, ModuleKindRegistration> modules)
    {
        _modules = modules;
    }

    public static ModuleKindRegistry Empty { get; } = new(new Dictionary<string, ModuleKindRegistration>(StringComparer.Ordinal));

    public IReadOnlyCollection<ModuleKindRegistration> Registrations =>
        _modules.Values.OrderBy(m => m.ModuleKind, StringComparer.Ordinal).ToArray();

    public ModuleKindRegistry With(ModuleKindRegistration registration)
    {
        if (registration is null)
        {
            throw new ArgumentNullException(nameof(registration));
        }

        ValidateId(registration.ModuleKind);
        if (registration.RequiredCapabilities is null)
        {
            throw new ArgumentException("Required capabilities list is required.", nameof(registration));
        }

        var required = registration.RequiredCapabilities
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (required.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Required capability ids must not be empty.", nameof(registration));
        }

        var normalized = registration with
        {
            RequiredCapabilities = required.Distinct(StringComparer.Ordinal).ToArray(),
        };
        var copy = Copy();
        if (!copy.TryAdd(normalized.ModuleKind, normalized))
        {
            throw new ArgumentException("Duplicate module kind: " + normalized.ModuleKind, nameof(registration));
        }

        return new ModuleKindRegistry(copy);
    }

    public ModuleKindRegistry WithEnabled(string moduleKind) => WithFlag(moduleKind, enabled: true);

    public ModuleKindRegistry WithDisabled(string moduleKind) => WithFlag(moduleKind, enabled: false);

    public ModuleKindRegistration? Find(string? moduleKind)
    {
        if (string.IsNullOrEmpty(moduleKind))
        {
            return null;
        }

        return _modules.TryGetValue(moduleKind, out var registration) ? registration : null;
    }

    public ModuleAvailability Query(string? moduleKind, CapabilityRegistry capabilities)
    {
        if (capabilities is null)
        {
            throw new ArgumentNullException(nameof(capabilities));
        }

        if (string.IsNullOrEmpty(moduleKind) || !_modules.TryGetValue(moduleKind, out var registration))
        {
            return ModuleAvailability.Unregistered;
        }

        if (!registration.Enabled)
        {
            return ModuleAvailability.Disabled;
        }

        foreach (var capabilityId in registration.RequiredCapabilities)
        {
            if (!capabilities.IsAvailable(capabilityId))
            {
                return ModuleAvailability.MissingCapability;
            }
        }

        return ModuleAvailability.Available;
    }

    private ModuleKindRegistry WithFlag(string moduleKind, bool enabled)
    {
        ValidateId(moduleKind);
        if (!_modules.TryGetValue(moduleKind, out var current))
        {
            throw new ArgumentException("Unknown module kind: " + moduleKind, nameof(moduleKind));
        }

        var copy = Copy();
        copy[moduleKind] = current with { Enabled = enabled };
        return new ModuleKindRegistry(copy);
    }

    private Dictionary<string, ModuleKindRegistration> Copy() => new(_modules, StringComparer.Ordinal);

    private static void ValidateId(string moduleKind)
    {
        if (string.IsNullOrWhiteSpace(moduleKind))
        {
            throw new ArgumentException("Module kind is required.", nameof(moduleKind));
        }
    }
}

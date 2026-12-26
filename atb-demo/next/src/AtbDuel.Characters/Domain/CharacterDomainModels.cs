namespace AtbDuel.Characters;

/// <summary>Stable character-domain identity assigned by the authority.</summary>
public readonly record struct CharacterDomainId(int Value);

/// <summary>Stable module-instance identity inside a character domain (ordinals stay stable once created).</summary>
public readonly record struct ModuleInstanceId(int Value);

public enum ModuleKind
{
    Producer = 0,
    Workbench = 1,
    Order = 2,
}

public abstract class ModuleInstance
{
    private protected ModuleInstance(ModuleInstanceId id, string definitionId)
    {
        Id = id;
        DefinitionId = definitionId;
    }

    public ModuleInstanceId Id { get; }

    public string DefinitionId { get; }

    public abstract ModuleKind Kind { get; }

    /// <summary>Assembly relation state: whether this instance is installed in the domain.</summary>
    public bool Installed { get; internal set; }

    /// <summary>Assembly relation state: whether an installed module participates in domain behavior.</summary>
    public bool Enabled { get; internal set; }
}

public sealed class ProducerModuleInstance : ModuleInstance
{
    internal ProducerModuleInstance(ModuleInstanceId id, ProducerModuleDefinition definition)
        : base(id, definition.DefinitionId)
    {
        Definition = definition;
    }

    public ProducerModuleDefinition Definition { get; }

    public override ModuleKind Kind => ModuleKind.Producer;

    /// <summary>Host-side production accumulation (ticks since the last completed cycle).</summary>
    public int ElapsedTicks { get; internal set; }

    /// <summary>Produced units waiting for delivery (bounded by the definition's buffer capacity).</summary>
    public int Buffered { get; internal set; }

    /// <summary>
    /// Last runtime reason this producer could not make progress. It suppresses duplicate
    /// diagnostics while the same blocking condition persists; a successful delivery clears it.
    /// </summary>
    public string? RuntimeBlockReason { get; internal set; }
}

public sealed class WorkbenchModuleInstance : ModuleInstance
{
    internal WorkbenchModuleInstance(ModuleInstanceId id, WorkbenchModuleDefinition definition)
        : base(id, definition.DefinitionId)
    {
        Definition = definition;
    }

    public WorkbenchModuleDefinition Definition { get; }

    public override ModuleKind Kind => ModuleKind.Workbench;

    /// <summary>Opaque backend handle when this workbench is active in the resource runtime.</summary>
    public BackendModuleHandle? Handle { get; internal set; }

    /// <summary>
    /// Runtime activation failure for a logically installed configuration. The configuration
    /// remains owned and visible even when the resource backend cannot activate its capabilities.
    /// </summary>
    public string? RuntimeBlockReason { get; internal set; }
}

public sealed class OrderModuleInstance : ModuleInstance
{
    internal OrderModuleInstance(ModuleInstanceId id, OrderModuleDefinition definition)
        : base(id, definition.DefinitionId)
    {
        Definition = definition;
    }

    public OrderModuleDefinition Definition { get; }

    public override ModuleKind Kind => ModuleKind.Order;
}

public enum AssemblyChangeKind
{
    Install = 0,
    Uninstall = 1,
    Enable = 2,
    Disable = 3,
}

/// <summary>
/// One committed assembly/config change fact. Not a game action: it carries no action or lock
/// cost, and its trigger source is deliberately undefined until DG3/Q4.
/// </summary>
public sealed record AssemblyChangeRecord(
    int Sequence,
    int AssemblyVersion,
    AssemblyChangeKind Kind,
    ModuleInstanceId ModuleId,
    ModuleKind ModuleKind);

public enum DomainRejectCode
{
    DomainFrozen = 0,
    ModuleNotFound = 1,
    ModuleAlreadyInstalled = 2,
    ModuleNotInstalled = 3,
    AssemblyStateUnchanged = 4,
    BackendRejected = 5,
    NotAnOrderModule = 6,
    ModuleUnavailable = 7,
    OrderInfeasible = 8,
    InvalidArgument = 9,
    OrderLifecycleRejected = 10,
    ConfigurationLocked = 11,
}

public sealed record AssemblyChangeResult(
    bool Accepted,
    DomainRejectCode? Reject,
    int AssemblyVersion,
    AssemblyChangeRecord? Record,
    string? Detail = null)
{
    public static AssemblyChangeResult Rejected(DomainRejectCode code, int version, string? detail = null)
        => new(false, code, version, null, detail);
}

/// <summary>Version stamp of a derived monitor readout (Q6 conservative default: not authority).</summary>
public readonly record struct ReadoutStamp(int WorldTick, int AssemblyVersion, int BackendVersion)
{
    /// <summary>Opaque deterministic token transported by the action plan; authority revalidates it.</summary>
    public string Token => FormattableString.Invariant($"{WorldTick}.{AssemblyVersion}.{BackendVersion}");

    public static bool TryParse(string? token, out ReadoutStamp stamp)
    {
        stamp = default;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var worldTick) ||
            !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var assemblyVersion) ||
            !int.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var backendVersion) ||
            worldTick < 0 || assemblyVersion < 1 || backendVersion < 0)
        {
            return false;
        }

        stamp = new ReadoutStamp(worldTick, assemblyVersion, backendVersion);
        return true;
    }
}

/// <summary>Readiness of an order action selected with a monitor readout token.</summary>
public enum OrderActionReadiness
{
    Feasible = 0,
    SelectionRequired = 1,
    NotFound = 2,
    Unavailable = 3,
    Infeasible = 4,
    ReadoutRequired = 5,
    ReadoutStale = 6,
}

public sealed record OrderActionPreviewResult(OrderActionReadiness Readiness, int TotalJars, int PlannerCost);

public sealed record OrderActionAttemptResult(OrderActionReadiness Readiness, OrderExecutionView? Execution);

/// <summary>
/// Replaceable order lifecycle policy (Q5 pending): decides whether an installed order may be
/// attempted and observes terminal outcomes. The default is stateless and applies no
/// repeat/consumption rule; custom policies can supply one without kernel changes.
/// </summary>
public interface IOrderLifecyclePolicy
{
    bool CanExecute(OrderModuleInstance order);

    void RecordOutcome(OrderModuleInstance order, OrderMacroOutcome outcome);
}

/// <summary>
/// Optional capability for transactional character-domain forks. Stateful policies must clone
/// their state so work performed on an abandoned branch can never leak back into the root.
/// </summary>
public interface IForkableOrderLifecyclePolicy : IOrderLifecyclePolicy
{
    IOrderLifecyclePolicy CreateFork();
}

/// <summary>Missing-state default for Q5: installed+enabled orders are executable; nothing is consumed.</summary>
public sealed class StatelessOrderLifecyclePolicy : IForkableOrderLifecyclePolicy
{
    public static StatelessOrderLifecyclePolicy Instance { get; } = new();

    public bool CanExecute(OrderModuleInstance order) => true;

    public void RecordOutcome(OrderModuleInstance order, OrderMacroOutcome outcome)
    {
    }

    public IOrderLifecyclePolicy CreateFork() => Instance;
}

public enum MonitorRefreshReason
{
    Initial = 0,
    AssemblyChanged = 1,
    WorldTickEnd = 2,
    OrderExecuted = 3,
    ResourceTransferred = 4,
}

/// <summary>
/// Derived order monitor readout: a cache of a backend solve, never a second authority.
/// Legality decisions must be re-checked against the backend at action time.
/// </summary>
public sealed record OrderMonitorReadout(
    ModuleInstanceId ModuleId,
    ReadoutStamp Stamp,
    bool Feasible,
    string? ErrorCode,
    int PlannerCost,
    int TotalJars,
    ExpectedResourceView? ExpectedResource = null);

public abstract record DomainEvent(int Sequence)
{
    /// <summary>
    /// Global id of the kernel event that caused this domain event; null for authority-rooted
    /// changes (for example configuration assembly). Gives domain events the same causal anchor
    /// as kernel events and state facts.
    /// </summary>
    public int? CauseEventId { get; init; }
}

public sealed record ProducerProducedEvent(
    int Sequence,
    ModuleInstanceId Module,
    int Amount,
    int Buffered) : DomainEvent(Sequence);

public sealed record ResourceDeliveredEvent(
    int Sequence,
    ModuleInstanceId Module,
    ProducerOutputKind OutputKind,
    ShapeId? Shape,
    LiquidKind Liquid,
    int Amount) : DomainEvent(Sequence);

public sealed record ProducerDeliveryBlockedEvent(
    int Sequence,
    ModuleInstanceId Module,
    int Buffered,
    string Reason) : DomainEvent(Sequence);

public sealed record WorkbenchRuntimeBlockedEvent(
    int Sequence,
    ModuleInstanceId Module,
    string Reason) : DomainEvent(Sequence);

public sealed record OrderMonitorRefreshedEvent(
    int Sequence,
    ModuleInstanceId Module,
    ReadoutStamp Stamp,
    bool Feasible,
    string? ErrorCode,
    MonitorRefreshReason Reason) : DomainEvent(Sequence);

public sealed record OrderMacroCompletedEvent(
    int Sequence,
    ModuleInstanceId Module,
    OrderMacroOutcome Outcome,
    int DeliveredJars,
    int TotalJars) : DomainEvent(Sequence);

/// <summary>
/// One stage transition observed at the order-macro boundary. It reports the embedded
/// scheduler's progression to the domain; it grants no authority and consumes no resource.
/// </summary>
public sealed record OrderStageTransitionedEvent(
    int Sequence,
    ModuleInstanceId Module,
    int SchedulerTick,
    OrderExecutionStageState State,
    int StageIndex,
    string StageName,
    bool StageOk,
    int DeliveredJars,
    int TotalJars) : DomainEvent(Sequence);

public sealed record AssemblyChangedDomainEvent(
    int Sequence,
    AssemblyChangeRecord Change) : DomainEvent(Sequence);

public sealed record DomainFrozenEvent(
    int Sequence,
    string Reason) : DomainEvent(Sequence);

public enum ResourceTransferDirection
{
    /// <summary>Resources left this domain for the counterpart.</summary>
    Outgoing = 0,
    /// <summary>Resources arrived in this domain from the counterpart.</summary>
    Incoming = 1,
}

/// <summary>
/// Owner-private record of one completed cross-domain resource transfer attached to prep.swap.
/// Both participants record the same kernel cause so their projections can be grouped causally.
/// MovedJars is null when the backend cannot expose a jar snapshot; it is never inferred from
/// liquid amounts or shape changes.
/// </summary>
public sealed record ResourceTransferredDomainEvent(
    int Sequence,
    CharacterDomainId Counterpart,
    ResourceTransferDirection Direction,
    int? MovedJars) : DomainEvent(Sequence);

public sealed record OrderMacroResult(
    bool Accepted,
    DomainRejectCode? Reject,
    string? DetailCode,
    OrderExecutionView? Execution);

/// <summary>Bootstrap configuration of one character domain.</summary>
/// <summary>One physical JAR placed in the character resource zone at battle bootstrap.</summary>
public sealed record CharacterInitialJar(ShapeId Shape, LiquidKind Liquid);

public sealed record CharacterDomainSetup(
    CharacterDomainId Id,
    RoleCoreDefinition Role,
    ShapeCatalog Shapes,
    IReadOnlyList<LiquidKind> ResourceAcceptedLiquids,
    int ResourceJarCapacity,
    int ResourceLiquidCapacity,
    LiquidKind InitialResourceLiquid,
    int InitialResourceLiquidCount,
    IReadOnlyList<CharacterInitialJar>? InitialJars = null)
{
    /// <summary>
    /// Defaults: capacities come from the public role attribute; accepted liquids default to
    /// both Yin and Yang. They are domain configuration, never a global restriction derived
    /// from the role's single shape/liquid (Q2).
    /// </summary>
    public static CharacterDomainSetup ForRole(
        CharacterDomainId id,
        RoleCoreDefinition role,
        ShapeCatalog shapes,
        IReadOnlyList<LiquidKind>? resourceAcceptedLiquids = null,
        int? resourceJarCapacity = null,
        int? resourceLiquidCapacity = null,
        LiquidKind initialResourceLiquid = LiquidKind.Empty,
        int initialResourceLiquidCount = 0,
        IReadOnlyList<CharacterInitialJar>? initialJars = null)
        => new(
            id,
            role,
            shapes,
            resourceAcceptedLiquids ?? [LiquidKind.Yin, LiquidKind.Yang],
            resourceJarCapacity ?? role.World?.ResourceZoneInitialCapacity
                ?? throw new InvalidOperationException($"Role '{role.Id}' has no resource world construct and cannot own a character domain."),
            resourceLiquidCapacity ?? role.World?.ResourceZoneInitialCapacity
                ?? throw new InvalidOperationException($"Role '{role.Id}' has no resource world construct and cannot own a character domain."),
            initialResourceLiquid,
            initialResourceLiquidCount,
            initialJars);
}

using AtbDuel.Characters;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace AtbDuel.V3Integration;

/// <summary>
/// Adapter between character-domain port calls and the v3 scheduler world (v3 API
/// 1.0.0-preview.24). All v3 types stay inside this project; the domain sees only
/// backend-neutral values, and the ATB kernel never references this project (ADR-0006).
/// </summary>
public sealed class V3DomainBackend : ICharacterDomainBackend
{
    private readonly V3WorldSession _session;
    private readonly Dictionary<ShapeId, string> _shapeNames;
    private readonly Dictionary<BackendModuleHandle, (V3Zone Slot, V3WorkbenchId Id)> _workbenches = [];
    private bool _disposed;

    public V3DomainBackend(CharacterDomainBackendSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(spec.Shapes);
        ArgumentNullException.ThrowIfNull(spec.Setup);
        V3IntegrationCompatibility.EnsureCurrentRuntimeCompatible();
        var shapes = spec.Shapes;
        var setup = spec.Setup;
        _shapeNames = shapes.Shapes.ToDictionary(s => s.Id, s => s.Name);

        var v3Shapes = shapes.Shapes
            .Select(s => new V3ShapeDefinition(shapes.OrdinalOf(s.Id), s.Name, s.Symbol, s.Color))
            .ToArray();
        var options = new V3WorldOptions(
            MainWorkbench: null,
            SecondaryWorkbench: null,
            InitialJars: null,
            InitialResourceLiquidType: ToV3Liquid(setup.InitialResourceLiquid),
            InitialResourceLiquidCount: setup.InitialResourceLiquidCount,
            ResourceJarCapacity: setup.ResourceJarCapacity,
            ResourceLiquidCapacity: setup.ResourceLiquidCapacity,
            ResourceAcceptedLiquids: setup.ResourceAcceptedLiquids.Select(ToV3Liquid).ToArray(),
            ShapeCatalog: v3Shapes);
        _session = V3WorldSession.Create(options);
    }

    public string BackendId => "v3-session";

    public ResourceView CaptureResource()
    {
        EnsureNotDisposed();
        var snapshot = _session.CaptureSnapshot();
        var resource = snapshot.Zones.Single(z => z.Zone == V3Zone.Resource);
        IReadOnlyList<ResourceLiquidStockView> stocks;
        if (resource.LiquidStocks is { } liquidStocks)
        {
            stocks = liquidStocks
                .Select(s => new ResourceLiquidStockView(FromV3Liquid(s.Type), s.Count, s.AvailableCount))
                .ToArray();
        }
        else if (resource.StoredLiquidType != V3Liquid.Empty || resource.StoredLiquidCount > 0)
        {
            stocks =
            [
                new ResourceLiquidStockView(
                    FromV3Liquid(resource.StoredLiquidType),
                    resource.StoredLiquidCount,
                    resource.AvailableLiquidCount),
            ];
        }
        else
        {
            stocks = [];
        }

        return new ResourceView(
            snapshot.Version,
            resource.Jars.Count,
            resource.JarCapacity,
            resource.LiquidCapacity,
            stocks);
    }

    public bool AddLiquid(LiquidKind liquid, int count)
    {
        EnsureNotDisposed();
        if (count <= 0 || liquid == LiquidKind.Empty)
        {
            return false;
        }

        return _session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), ToV3Liquid(liquid), count).Accepted;
    }

    public bool AddJar(ShapeId shape, LiquidKind liquid)
    {
        EnsureNotDisposed();
        if (!_shapeNames.TryGetValue(shape, out var shapeName))
        {
            return false;
        }

        return _session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType(shapeName, ToV3Liquid(liquid)),
            out _).Accepted;
    }

    public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
    {
        EnsureNotDisposed();
        ArgumentNullException.ThrowIfNull(definition);
        var slot = definition.Slot == WorkbenchSlot.Main ? V3Zone.Main : V3Zone.Secondary;
        if (_workbenches.Values.Any(entry => entry.Slot == slot))
        {
            // Check before creating: v3 workbench creation is a committed world mutation and
            // cannot be rolled back, so an occupied slot must not leave an orphan workbench.
            return new BackendModuleInstallResult(false, null, "SlotOccupied");
        }

        V3WorkbenchDefinition v3Definition;
        try
        {
            v3Definition = new V3WorkbenchDefinition(
                JarCapacity: definition.JarCapacity,
                LiquidCapacity: definition.LiquidCapacity,
                MainShapes: definition.MainShapes.Select(ShapeName).ToArray(),
                ExtraShapes: definition.ExtraShapes?.Select(ShapeName).ToArray() ?? [],
                AcceptedLiquids: definition.AcceptedLiquids.Select(ToV3Liquid).ToArray(),
                StoredLiquidType: ToV3Liquid(definition.StoredLiquidType),
                StoredLiquidCount: definition.StoredLiquidCount);
        }
        catch (ArgumentException)
        {
            return new BackendModuleInstallResult(false, null, "InvalidArgument");
        }

        V3WorkbenchId id;
        try
        {
            id = _session.CreateWorkbench(v3Definition);
        }
        catch (ArgumentException)
        {
            return new BackendModuleInstallResult(false, null, "InvalidArgument");
        }

        var attached = _session.AttachWorkbench(slot, id);
        if (!attached.Accepted)
        {
            return new BackendModuleInstallResult(false, null, attached.ErrorCode.ToString());
        }

        var handle = BackendModuleHandle.New();
        _workbenches[handle] = (slot, id);
        return new BackendModuleInstallResult(true, handle, null);
    }

    public bool RemoveWorkbench(BackendModuleHandle handle)
    {
        EnsureNotDisposed();
        if (!_workbenches.TryGetValue(handle, out var entry))
        {
            return false;
        }

        var detached = _session.DetachWorkbench(entry.Slot);
        if (!detached.Accepted)
        {
            return false;
        }

        _workbenches.Remove(handle);
        return true;
    }

    public OrderPreviewView PreviewOrder(OrderModuleDefinition definition)
    {
        EnsureNotDisposed();
        ArgumentNullException.ThrowIfNull(definition);
        var request = BuildOrderRequest(definition);
        var preview = _session.PreviewOrder(request);
        var error = preview.Feasible
            ? null
            : preview.ErrorCode == V3ErrorCode.None ? "NotFeasible" : preview.ErrorCode.ToString();
        // Forward the engine's authoritative future deltas verbatim as backend-neutral ints.
        // These are a read-only prediction from the same planning entry point as execution —
        // the adapter only "wires out" data it already computed; it invents no rule here.
        return new OrderPreviewView(
            preview.Feasible,
            error,
            preview.PlannerCost,
            preview.TotalJars,
            preview.WorldVersion,
            preview.LiquidConsumed,
            preview.LiquidRecovered,
            preview.LiquidTransferred,
            preview.SessionRevision);
    }

    public OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks)
    {
        EnsureNotDisposed();
        ArgumentNullException.ThrowIfNull(definition);
        if (maxSchedulerTicks < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSchedulerTicks));
        }

        var request = BuildOrderRequest(definition);
        var started = _session.StartOrder(request, out var handle);
        if (!started.Accepted)
        {
            return new OrderExecutionView(
                OrderMacroOutcome.NotStarted,
                started.ErrorCode.ToString(),
                0,
                0,
                0,
                0);
        }

        // v3's RunUntilIdle throws when the budget is exhausted, so bound the run
        // explicitly: each AdvanceTick is one scheduler round, and a still-active
        // execution after the last allowed round maps to LimitReached.
        var blocked = false;
        var terminal = false;
        for (var i = 0; i < maxSchedulerTicks; i++)
        {
            if (_session.TryGetExecution(handle, out var current)
                && current is not null
                && IsTerminal(current.State))
            {
                terminal = true;
                break;
            }

            var tick = _session.AdvanceTick();
            if (tick.Blocked)
            {
                blocked = true;
                break;
            }
        }

        if (!terminal && !blocked)
        {
            if (_session.TryGetExecution(handle, out var remaining)
                && remaining is not null
                && IsTerminal(remaining.State))
            {
                terminal = true;
            }
        }

        // A bounded or stuck macro must not leak an in-flight execution (locks, liquid
        // reservations, queue entries) into the next order attempt: v3 has no rollback,
        // so abort cleanly before returning LimitReached/Blocked. Committed physical
        // changes stay as they are (v3 failure does not roll back).
        if (!terminal)
        {
            var aborted = _session.AbortExecution(
                handle,
                blocked ? "SchedulerBlocked" : "SchedulerTickLimitReached");
            if (!aborted.Accepted)
            {
                return new OrderExecutionView(
                    OrderMacroOutcome.Faulted,
                    aborted.ErrorCode.ToString(),
                    0,
                    0,
                    0,
                    0);
            }
        }

        if (!_session.TryGetExecution(handle, out var execution) || execution is null)
        {
            return new OrderExecutionView(OrderMacroOutcome.Faulted, "ExecutionNotFound", 0, 0, 0, 0);
        }

        var outcome = blocked
            ? OrderMacroOutcome.Blocked
            : !terminal
                ? OrderMacroOutcome.LimitReached
                : MapOutcome(execution.State);
        var error = outcome switch
        {
            OrderMacroOutcome.Delivered => null,
            OrderMacroOutcome.Blocked => "Blocked",
            OrderMacroOutcome.LimitReached => "LimitReached",
            _ => execution.State.ToString(),
        };
        return new OrderExecutionView(
            outcome,
            error,
            execution.DeliveredJars,
            execution.TotalJars,
            execution.EventCount,
            execution.ActualCost);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _workbenches.Clear();
        _session.Dispose();
    }

    private V3OrderRequest BuildOrderRequest(OrderModuleDefinition definition)
    {
        var counts = new Dictionary<V3JarType, int>();
        if (definition.Requirements is not null)
        {
            foreach (var requirement in definition.Requirements)
            {
                var key = new V3JarType(ShapeName(requirement.Shape), ToV3Liquid(requirement.Liquid));
                counts[key] = counts.TryGetValue(key, out var existing) ? existing + requirement.Count : requirement.Count;
            }
        }

        var type = definition.Type == OrderType.A ? V3OrderType.A : V3OrderType.B;
        return new V3OrderRequest(type, counts);
    }

    private string ShapeName(ShapeId shape) =>
        _shapeNames.TryGetValue(shape, out var name)
            ? name
            : throw new ArgumentException("Shape is not registered in the backend catalog: " + shape, nameof(shape));

    private static bool IsTerminal(V3ExecutionState state) =>
        state is V3ExecutionState.Delivered or V3ExecutionState.Failed or V3ExecutionState.Aborted or V3ExecutionState.Faulted;

    private static OrderMacroOutcome MapOutcome(V3ExecutionState state) => state switch
    {
        V3ExecutionState.Delivered => OrderMacroOutcome.Delivered,
        V3ExecutionState.Failed => OrderMacroOutcome.Failed,
        V3ExecutionState.Aborted => OrderMacroOutcome.Aborted,
        V3ExecutionState.Faulted => OrderMacroOutcome.Faulted,
        _ => OrderMacroOutcome.Faulted,
    };

    private static V3Liquid ToV3Liquid(LiquidKind liquid) => liquid switch
    {
        LiquidKind.Empty => V3Liquid.Empty,
        LiquidKind.Yin => V3Liquid.Yin,
        LiquidKind.Yang => V3Liquid.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private static LiquidKind FromV3Liquid(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Empty => LiquidKind.Empty,
        V3Liquid.Yin => LiquidKind.Yin,
        V3Liquid.Yang => LiquidKind.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private void EnsureNotDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

/// <summary>Factory producing v3-backed character domain backends.</summary>
public sealed class V3DomainBackendFactory : ICharacterDomainBackendFactory
{
    public static V3DomainBackendFactory Default { get; } = new();

    public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec) => new V3DomainBackend(spec);
}

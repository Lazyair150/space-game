using System.Security.Cryptography;
using System.Text;
using AtbDuel.Characters;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;

namespace AtbDuel.V3Integration;

/// <summary>
/// Adapter between character-domain port calls and the embedded resource-world scheduler
/// (API 1.0.0-preview.25). All world types stay inside this project; the domain sees only
/// backend-neutral values, and the ATB kernel never references this project (ADR-0006).
/// The backend derives deterministic world/workbench/jar identities from its character
/// domain so that rebuilding a branch by replaying the same history yields identical
/// embedded identities (not only identical counts/readouts).
/// </summary>
public sealed class V3DomainBackend : IPreviewForkableCharacterDomainBackend, ICharacterDomainDetailSource,
    ICharacterDomainResourceTransferBackend
{
    private readonly V3WorldSession _session;
    private readonly CharacterDomainBackendSpec _spec;
    private readonly Dictionary<ShapeId, string> _shapeNames;
    private readonly Dictionary<BackendModuleHandle, (V3Zone Slot, V3WorkbenchId Id)> _workbenches = [];
    private readonly List<Action<V3DomainBackend>> _journal = [];
    private readonly Guid _worldId;
    private V3DomainBackend? _standby;
    private int _jarOrdinal;
    private int _workbenchOrdinal;
    private bool _replaying;
    private bool _disposed;

    public V3DomainBackend(CharacterDomainBackendSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(spec.Shapes);
        ArgumentNullException.ThrowIfNull(spec.Setup);
        V3IntegrationCompatibility.EnsureCurrentRuntimeCompatible();
        _spec = spec;
        var shapes = spec.Shapes;
        var setup = spec.Setup;
        _shapeNames = shapes.Shapes.ToDictionary(s => s.Id, s => s.Name);

        var v3Shapes = shapes.Shapes
            .Select(s => new V3ShapeDefinition(shapes.OrdinalOf(s.Id), s.Name, s.Symbol, s.Color))
            .ToArray();
        _worldId = ResourceWorldIdentity.Derive("world", setup.Id.Value, setup.Role.Id);
        var options = new V3WorldOptions(
            MainWorkbench: null,
            SecondaryWorkbench: null,
            InitialJars: (setup.InitialJars ?? [])
                .Select((jar, index) => new V3InitialJar(
                    V3Zone.Resource,
                    new V3JarType(ShapeName(jar.Shape), ToV3Liquid(jar.Liquid)),
                    ResourceWorldIdentity.Derive("initial-jar", _worldId, index, jar.Shape.Value, jar.Liquid)))
                .ToArray(),
            InitialResourceLiquidType: ToV3Liquid(setup.InitialResourceLiquid),
            InitialResourceLiquidCount: setup.InitialResourceLiquidCount,
            ResourceJarCapacity: setup.ResourceJarCapacity,
            ResourceLiquidCapacity: setup.ResourceLiquidCapacity,
            ResourceAcceptedLiquids: setup.ResourceAcceptedLiquids.Select(ToV3Liquid).ToArray(),
            ShapeCatalog: v3Shapes,
            WorldId: _worldId);
        _session = V3WorldSession.Create(options);
    }

    public string BackendId => "v3-session";

    /// <summary>Read-only snapshot for identity/replay contract checks; no mutation.</summary>
    public V3WorldSnapshot CaptureWorldSnapshot()
    {
        EnsureNotDisposed();
        return _session.CaptureSnapshot();
    }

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
            stocks,
            snapshot.IsFaulted);
    }

    /// <summary>
    /// Complete owner-facing snapshot in neutral Characters/Primitives. This is intentionally an
    /// explicit capability: Authority only exposes it inside OwnerUnitProjection (ADR-0026).
    /// </summary>
    public ResourceWorldDetailsView CaptureResourceDetails()
    {
        EnsureNotDisposed();
        var snapshot = _session.CaptureSnapshot();
        // V3 execution handles are process-local random GUIDs. Public projections must be
        // reproducible across a forked draft and a direct replay, so expose only a stable
        // ordinal within this snapshot; the persistent domain identity is ExecutionId.
        var executionAliases = snapshot.Executions
            .Select((execution, index) => (Key: execution.Handle.ToString(), Alias: $"exec-{index + 1}"))
            .ToDictionary(entry => entry.Key, entry => entry.Alias, StringComparer.Ordinal);
        string? Alias(V3ExecutionHandle? handle)
            => handle is { } value && executionAliases.TryGetValue(value.ToString(), out var alias) ? alias : null;
        var zones = snapshot.Zones.Select(zone => new ResourceZoneView(
            Zone: (int)zone.Zone,
            Version: zone.Version,
            JarCapacity: zone.JarCapacity,
            LiquidCapacity: zone.LiquidCapacity,
            StoredLiquidType: (int)FromV3Liquid(zone.StoredLiquidType),
            StoredLiquidCount: zone.StoredLiquidCount,
            ReservedLiquidCount: zone.ReservedLiquidCount,
            AvailableLiquidCount: zone.AvailableLiquidCount,
            WorkbenchId: zone.WorkbenchId?.ToString(),
            SlotGeneration: zone.SlotGeneration,
            Jars: zone.Jars.Select(jar => new ResourceJarView(
                jar.Id.ToString(),
                jar.Type.Shape,
                FromV3Liquid(jar.Type.Liquid),
                jar.IsLocked,
                Alias(jar.LockedBy),
                jar.LockedExecutionId)).ToArray(),
            LiquidStocks: (zone.LiquidStocks ?? [])
                .Select(stock => new ResourceLiquidLedgerView(
                    FromV3Liquid(stock.Type), stock.Count, stock.ReservedCount, stock.AvailableCount))
                .ToArray(),
            Reservations: (zone.Reservations ?? [])
                .Select(reservation => new ResourceReservationView(reservation.ExecutionId, reservation.Count))
                .ToArray(),
            AcceptedLiquids: (zone.AcceptedLiquids ?? [])
                .Select(liquid => (int)FromV3Liquid(liquid))
                .ToArray()))
            .ToArray();

        var workbenches = snapshot.Workbenches.Select(workbench =>
        {
            var handle = _workbenches.FirstOrDefault(pair => pair.Value.Id == workbench.Id).Key;
            return new ResourceWorkbenchStateView(
                Handle: handle.Value,
                Id: workbench.Id.ToString(),
                InstalledAt: workbench.InstalledAt is { } installed ? (int)installed : null,
                Generation: workbench.Generation,
                JarCapacity: workbench.JarCapacity,
                LiquidCapacity: workbench.LiquidCapacity,
                MainShapes: workbench.MainShapes.ToArray(),
                ExtraShapes: workbench.ExtraShapes.ToArray(),
                AcceptedLiquids: workbench.AcceptedLiquids.Select(liquid => (int)FromV3Liquid(liquid)).ToArray(),
                StoredLiquidType: (int)FromV3Liquid(workbench.StoredLiquidType),
                StoredLiquidCount: workbench.StoredLiquidCount,
                ReservedLiquidCount: workbench.ReservedLiquidCount,
                AvailableLiquidCount: workbench.AvailableLiquidCount,
                QueueCount: workbench.QueueCount,
                JarCount: workbench.JarCount,
                Queue: (workbench.Queue ?? [])
                    .Select(item => new ResourceWorkbenchQueueView(
                        item.ExecutionId,
                        item.Operation,
                        item.JarShape,
                        (int)FromV3Liquid(item.JarLiquid),
                        item.JarExecutionId))
                    .ToArray(),
                PendingResultCount: workbench.PendingResultCount);
        }).ToArray();

        var executions = snapshot.Executions.Select((execution, index) => new ResourceExecutionView(
            Handle: $"exec-{index + 1}",
            State: (int)execution.State,
            StepCount: execution.StepCount,
            EventCount: execution.EventCount,
            DeliveredJars: execution.DeliveredJars,
            TotalJars: execution.TotalJars,
            StageIndex: execution.StageIndex,
            StageName: execution.StageName,
            StageOk: execution.StageOk,
            ActualCost: execution.ActualCost,
            ExecutionId: execution.ExecutionId)).ToArray();

        return new ResourceWorldDetailsView(zones, workbenches, executions);
    }

    public bool AddLiquid(LiquidKind liquid, int count)
    {
        EnsureNotDisposed();
        Record(backend => backend.AddLiquid(liquid, count));
        if (count <= 0 || liquid == LiquidKind.Empty)
        {
            return false;
        }

        return _session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), ToV3Liquid(liquid), count).Accepted;
    }

    public bool AddJar(ShapeId shape, LiquidKind liquid)
    {
        EnsureNotDisposed();
        Record(backend => backend.AddJar(shape, liquid));
        if (!_shapeNames.TryGetValue(shape, out var shapeName))
        {
            return false;
        }

        var identity = ResourceWorldIdentity.Derive("jar", _worldId, _jarOrdinal++);
        return _session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType(shapeName, ToV3Liquid(liquid)),
            identity,
            out _).Accepted;
    }

    public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
    {
        EnsureNotDisposed();
        ArgumentNullException.ThrowIfNull(definition);
        Record(backend => backend.InstallWorkbench(definition));
        var slot = definition.Slot == WorkbenchSlot.Main ? V3Zone.Main : V3Zone.Secondary;
        if (_workbenches.Values.Any(entry => entry.Slot == slot))
        {
            // Check before creating: v3 workbench creation is a committed world mutation and
            // cannot be rolled back, so an occupied slot must not leave an orphan workbench.
            return new BackendModuleInstallResult(false, null, "SlotOccupied");
        }

        var ordinal = _workbenchOrdinal;
        var workbenchIdentity = ResourceWorldIdentity.Derive("workbench", _worldId, ordinal, definition.DefinitionId, slot);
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
                StoredLiquidCount: definition.StoredLiquidCount,
                Identity: workbenchIdentity);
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

        var handle = new BackendModuleHandle(
            ResourceWorldIdentity.Derive("workbench-handle", _worldId, ordinal, definition.DefinitionId, slot));
        _workbenchOrdinal = ordinal + 1;
        _workbenches[handle] = (slot, id);
        return new BackendModuleInstallResult(true, handle, null);
    }

    public bool RemoveWorkbench(BackendModuleHandle handle)
    {
        EnsureNotDisposed();
        Record(backend => backend.RemoveWorkbench(handle));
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
        Record(backend => backend.ExecuteOrder(definition, maxSchedulerTicks));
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

        // Stage transitions are reported as observations of the scheduler boundary: the
        // start snapshot plus one observation per changed (state, stage, stage-ok) after
        // each scheduler round and after a bounded abort. Reports only; no rule lives here.
        var stages = new List<OrderStageObservation>();
        (V3ExecutionState State, int StageIndex, string StageName, bool StageOk)? lastObserved = null;
        void Observe(int schedulerTick)
        {
            if (!_session.TryGetExecution(handle, out var observed) || observed is null)
            {
                return;
            }

            var key = (observed.State, observed.StageIndex, observed.StageName, observed.StageOk);
            if (key == lastObserved)
            {
                return;
            }

            lastObserved = key;
            stages.Add(new OrderStageObservation(
                schedulerTick,
                FromV3Stage(observed.State),
                observed.StageIndex,
                observed.StageName,
                observed.StageOk,
                observed.StepCount,
                observed.EventCount,
                observed.DeliveredJars,
                observed.TotalJars,
                observed.ActualCost));
        }

        Observe(0);

        // v3's RunUntilIdle throws when the budget is exhausted, so bound the run
        // explicitly: each AdvanceTick is one scheduler round, and a still-active
        // execution after the last allowed round maps to LimitReached.
        var blocked = false;
        var terminal = false;
        var executedTicks = 0;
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
            executedTicks++;
            Observe(executedTicks);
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
            Observe(executedTicks);
            if (!aborted.Accepted)
            {
                return new OrderExecutionView(
                    OrderMacroOutcome.Faulted,
                    aborted.ErrorCode.ToString(),
                    0,
                    0,
                    0,
                    0)
                {
                    Stages = stages,
                };
            }
        }

        if (!_session.TryGetExecution(handle, out var execution) || execution is null)
        {
            return new OrderExecutionView(OrderMacroOutcome.Faulted, "ExecutionNotFound", 0, 0, 0, 0)
            {
                Stages = stages,
            };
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
            execution.ActualCost)
        {
            Stages = stages,
        };
    }

    /// <summary>
    /// Plans and applies the cross-world resource-transfer macro event (ADR-0029). Both sides
    /// are recorded into their own backend journals so fork replay and standby catch-up remain
    /// independent and deterministic after this one real call.
    /// </summary>
    public ResourceTransferAttempt ExecuteResourceTransfer(ICharacterDomainBackend target)
    {
        EnsureNotDisposed();
        if (target is not V3DomainBackend other || ReferenceEquals(this, other) || other._disposed)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        other.EnsureNotDisposed();
        if (!other._shapeNames.TryGetValue(other._spec.Setup.Role.World!.Shape, out var resourceShape))
        {
            return ResourceTransferAttempt.NotEligible;
        }

        var plan = V3ResourceTransferEngine.TryPrepare(_session, other._session, resourceShape);
        if (plan is null)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        if (!_replaying)
        {
            _journal.Add(backend => backend.ReplayResourceTransferSource(plan));
            other._journal.Add(backend => backend.ReplayResourceTransferTarget(plan));
        }

        if (!_session.ApplyResourceTransferSourcePlan(plan.Source))
        {
            other._session.MarkResourceTransferFaulted();
            return ResourceTransferAttempt.Faulted;
        }

        if (!other._session.ApplyResourceTransferTargetPlan(plan.Target))
        {
            _session.MarkResourceTransferFaulted();
            return ResourceTransferAttempt.Faulted;
        }

        return ResourceTransferAttempt.Completed;
    }

    private void ReplayResourceTransferSource(V3ResourceTransferPlan plan)
    {
        if (!_session.ApplyResourceTransferSourcePlan(plan.Source))
        {
            throw new InvalidOperationException("Resource-transfer source script failed during backend replay.");
        }
    }

    private void ReplayResourceTransferTarget(V3ResourceTransferPlan plan)
    {
        if (!_session.ApplyResourceTransferTargetPlan(plan.Target))
        {
            throw new InvalidOperationException("Resource-transfer target script failed during backend replay.");
        }
    }

    /// <summary>
    /// Creates an isolated replay of this backend's deterministic world mutations. v3 exposes no
    /// state overwrite or copy API, so a fork is rebuilt from the empty initial spec and the same
    /// recorded port calls. Committed and abandoned branches therefore never share world state.
    /// </summary>
    public ICharacterDomainBackend CreateFork() => CreateForkCore(reuseStandby: true);

    public ICharacterDomainBackend CreatePreviewFork() => CreateForkCore(reuseStandby: false);

    private ICharacterDomainBackend CreateForkCore(bool reuseStandby)
    {
        EnsureNotDisposed();
        if (reuseStandby && _standby is { _disposed: false } standby)
        {
            _standby = null;
            return standby;
        }

        var fork = new V3DomainBackend(_spec) { _replaying = true };
        try
        {
            foreach (var mutation in _journal)
            {
                mutation(fork);
            }

            fork._replaying = false;
            fork._journal.AddRange(_journal);
            return fork;
        }
        catch
        {
            fork.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Keeps the old root as the next transaction's standby. Applying only the fork's new
    /// mutations to the old root makes both worlds identical again without sharing mutable state.
    /// </summary>
    public bool RetainAfterFork(ICharacterDomainBackend adoptedFork)
    {
        if (_disposed || adoptedFork is not V3DomainBackend fork || fork._disposed
            || _standby is not null || fork._standby is not null
            || !ReferenceEquals(fork._spec, _spec)
            || fork._journal.Count < _journal.Count)
        {
            return false;
        }

        for (var i = 0; i < _journal.Count; i++)
        {
            if (!ReferenceEquals(fork._journal[i], _journal[i]))
            {
                return false;
            }
        }

        var delta = fork._journal.Skip(_journal.Count).ToArray();
        _replaying = true;
        try
        {
            foreach (var mutation in delta)
            {
                mutation(this);
            }
        }
        catch
        {
            _replaying = false;
            return false;
        }

        _journal.AddRange(delta);
        _replaying = false;
        _standby = null;
        fork._standby = this;
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var standby = _standby;
        _standby = null;
        standby?.Dispose();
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

    private static OrderExecutionStageState FromV3Stage(V3ExecutionState state) => state switch
    {
        V3ExecutionState.Created => OrderExecutionStageState.Created,
        V3ExecutionState.Locked => OrderExecutionStageState.Locked,
        V3ExecutionState.Ready => OrderExecutionStageState.Ready,
        V3ExecutionState.WaitingBench => OrderExecutionStageState.WaitingBench,
        V3ExecutionState.Operating => OrderExecutionStageState.Operating,
        V3ExecutionState.Gate => OrderExecutionStageState.Gate,
        V3ExecutionState.Delivered => OrderExecutionStageState.Delivered,
        V3ExecutionState.Aborted => OrderExecutionStageState.Aborted,
        V3ExecutionState.Failed => OrderExecutionStageState.Failed,
        V3ExecutionState.Faulted => OrderExecutionStageState.Faulted,
        _ => OrderExecutionStageState.Faulted,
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

    private void Record(Action<V3DomainBackend> mutation)
    {
        if (!_replaying)
        {
            _journal.Add(mutation);
        }
    }
}

/// <summary>Factory producing v3-backed character domain backends.</summary>
public sealed class V3DomainBackendFactory : ICharacterDomainBackendFactory
{
    public static V3DomainBackendFactory Default { get; } = new();

    public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec) => new V3DomainBackend(spec);
}

/// <summary>
/// Deterministic identity derivation for embedded-world objects. The embedded runtime keeps
/// generating random identities by default; ATB injects role/world-derived identities so a
/// replay/rebuild of the same history reproduces the same world, workbench and jar identities.
/// </summary>
internal static class ResourceWorldIdentity
{
    public static Guid Derive(string scope, params object[] parts)
    {
        var builder = new StringBuilder(scope);
        foreach (var part in parts)
        {
            builder.Append('|').Append(Convert.ToString(part, System.Globalization.CultureInfo.InvariantCulture));
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        var bytes = new byte[16];
        Array.Copy(hash, bytes, 16);
        return new Guid(bytes);
    }
}

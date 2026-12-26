namespace AtbDuel.Characters;

/// <summary>
/// Character domain: owns the private embedded world shell port, module instances, assembly
/// ledger/version, production runtime, derived order readouts and internal history for one unit.
/// It knows nothing about ATB rounds, cells, HP, action locks or turn timing.
/// Every mutation is deterministic and validated before state/version/events change.
/// </summary>
public sealed class CharacterDomain : IDisposable
{
    private readonly CharacterDomainSetup _setup;
    private ICharacterDomainBackend _backend;
    private IOrderLifecyclePolicy _lifecycle;
    private readonly List<ModuleInstance> _modules = [];
    private readonly List<AssemblyChangeRecord> _changes = [];
    private readonly List<DomainEvent> _events = [];
    private Dictionary<ModuleInstanceId, OrderMonitorReadout> _readouts = [];
    private int _nextModuleValue = 1;
    private int _changeSequence;
    private int _eventSequence;
    private int _assemblyVersion = 1;
    private int _lastWorldTick;
    private bool _frozen;
    private string? _frozenReason;
    private bool _configurationLocked;
    private bool _disposed;

    private CharacterDomain(
        CharacterDomainSetup setup,
        ICharacterDomainBackend backend,
        IOrderLifecyclePolicy lifecycle)
    {
        _setup = setup;
        _backend = backend;
        _lifecycle = lifecycle;
    }

    public CharacterDomainId Id => _setup.Id;

    public RoleCoreDefinition Role => _setup.Role;

    public ShapeCatalog Shapes => _setup.Shapes;

    public int AssemblyVersion => _assemblyVersion;

    public int LastWorldTick => _lastWorldTick;

    public bool IsFrozen => _frozen;

    public string? FrozenReason => _frozenReason;

    /// <summary>
    /// Configuration is frozen once the authority accepts the battle start. This is a
    /// separate fact from lifecycle <see cref="IsFrozen"/>: production and order actions keep
    /// running under this lock until death/fault freezes the domain.
    /// </summary>
    public bool IsConfigurationLocked => _configurationLocked;

    public bool IsWorldFaulted => _backend.CaptureResource().Faulted;

    /// <summary>
    /// Executes the resource-transfer macro event from this domain (X) to <paramref name="target"/>
    /// (Y). Ineligibility is deliberately not an error: prep.swap stays legal and merely skips
    /// the attached resource event. A started event that faults preserves completed changes and
    /// freezes both domains (ADR-0029).
    /// </summary>
    public ResourceTransferAttempt TransferResourcesTo(CharacterDomain target, int? causeEventId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(this, target)
            || _frozen || target._frozen
            || IsWorldFaulted || target.IsWorldFaulted
            || _backend is not ICharacterDomainResourceTransferBackend transfer)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        HashSet<string>? beforeSourceJars = null;
        HashSet<string>? beforeTargetJars = null;
        if (_backend is ICharacterDomainDetailSource sourceDetails
            && target._backend is ICharacterDomainDetailSource targetDetails)
        {
            beforeSourceJars = sourceDetails.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            beforeTargetJars = targetDetails.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
        }

        var outcome = transfer.ExecuteResourceTransfer(target._backend);
        if (outcome == ResourceTransferAttempt.Completed && beforeSourceJars is not null
            && beforeTargetJars is not null
            && _backend is ICharacterDomainDetailSource sourceSnapshot
            && target._backend is ICharacterDomainDetailSource targetSnapshot)
        {
            var afterSourceJars = sourceSnapshot.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            var afterTargetJars = targetSnapshot.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            var leftSource = beforeSourceJars.Count(jarId => !afterSourceJars.Contains(jarId));
            var arrivedAtTarget = afterTargetJars.Count(jarId => !beforeTargetJars.Contains(jarId));
            // Both sides count the same physical jars crossing the boundary. If a custom
            // detail source disagrees, omit the aggregate rather than publish a guess.
            int? movedJars = leftSource == arrivedAtTarget ? leftSource : null;
            AddEvent(
                new ResourceTransferredDomainEvent(
                    NextEventSequence(),
                    target.Id,
                    ResourceTransferDirection.Outgoing,
                    movedJars),
                causeEventId);
            target.AddEvent(
                new ResourceTransferredDomainEvent(
                    target.NextEventSequence(),
                    Id,
                    ResourceTransferDirection.Incoming,
                    movedJars),
                causeEventId);
        }

        if (outcome == ResourceTransferAttempt.Completed)
        {
            // A transfer changes both embedded worlds' BackendVersion. Derived order readout
            // stamps must follow immediately so a later order step in the same draft/plan sees
            // the post-transfer state instead of failing with a stale readout token.
            RefreshMonitors(MonitorRefreshReason.ResourceTransferred, causeEventId);
            target.RefreshMonitors(MonitorRefreshReason.ResourceTransferred, causeEventId);
        }

        if (outcome == ResourceTransferAttempt.Faulted)
        {
            if (!_frozen) Freeze("resource-transfer-faulted", causeEventId);
            if (!target._frozen) target.Freeze("resource-transfer-faulted", causeEventId);
        }

        return outcome;
    }

    public string BackendId => _backend.BackendId;

    public IReadOnlyList<ModuleInstance> Modules => _modules;

    public IReadOnlyList<AssemblyChangeRecord> AssemblyChanges => _changes;

    public IReadOnlyList<DomainEvent> Events => _events;

    public IReadOnlyList<OrderMonitorReadout> Readouts =>
        _readouts.Values.OrderBy(r => r.ModuleId.Value).ToArray();

    public OrderMonitorReadout? FindReadout(ModuleInstanceId moduleId) =>
        _readouts.TryGetValue(moduleId, out var readout) ? readout : null;

    /// <summary>
    /// Returns the definition of this domain's currently executable order module, or null when
    /// the domain is frozen, the module is missing/not an enabled installed order, or its
    /// lifecycle policy refuses execution. Pure: callers resolve content bindings without
    /// reaching into another domain or a global skill table.
    /// </summary>
    public OrderModuleDefinition? FindExecutableOrderDefinition(ModuleInstanceId moduleId)
    {
        if (_frozen ||
            FindModule(moduleId) is not OrderModuleInstance order ||
            !order.Installed ||
            !order.Enabled ||
            !_lifecycle.CanExecute(order))
        {
            return null;
        }

        return order.Definition;
    }

    public static CharacterDomain Create(
        CharacterDomainSetup setup,
        ICharacterDomainBackendFactory factory,
        IOrderLifecyclePolicy? lifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(factory);
        ValidateSetup(setup);
        var backend = factory.Create(new CharacterDomainBackendSpec(setup.Shapes, setup))
                      ?? throw new InvalidOperationException("Backend factory returned null.");
        return new CharacterDomain(setup, backend, lifecycle ?? StatelessOrderLifecyclePolicy.Instance);
    }

    /// <summary>
    /// Creates an isolated transaction fork. The fork owns its own backend and policy state;
    /// all runtime-relevant fields and module instances are copied so committed and abandoned
    /// branches cannot observe each other.
    /// </summary>
    public CharacterDomain CreateFork() => CreateForkCore(preview: false);

    /// <summary>Creates an ephemeral fork without consuming a backend's cached transaction standby.</summary>
    public CharacterDomain CreatePreviewFork() => CreateForkCore(preview: true);

    private CharacterDomain CreateForkCore(bool preview)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_backend is not IForkableCharacterDomainBackend forkableBackend)
        {
            throw new InvalidOperationException(
                $"Backend '{_backend.BackendId}' does not support transactional forks.");
        }

        if (_lifecycle is not IForkableOrderLifecyclePolicy forkableLifecycle)
        {
            throw new InvalidOperationException(
                $"Order lifecycle policy '{_lifecycle.GetType().Name}' does not support transactional forks.");
        }

        var lifecycle = forkableLifecycle.CreateFork();
        var backend = preview && forkableBackend is IPreviewForkableCharacterDomainBackend previewForkable
            ? previewForkable.CreatePreviewFork()
            : forkableBackend.CreateFork();
        try
        {
            var fork = new CharacterDomain(_setup, backend, lifecycle)
            {
                _nextModuleValue = _nextModuleValue,
                _changeSequence = _changeSequence,
                _eventSequence = _eventSequence,
                _assemblyVersion = _assemblyVersion,
                _lastWorldTick = _lastWorldTick,
                _frozen = _frozen,
                _frozenReason = _frozenReason,
                _configurationLocked = _configurationLocked,
                _readouts = new Dictionary<ModuleInstanceId, OrderMonitorReadout>(_readouts),
            };
            foreach (var module in _modules)
            {
                fork._modules.Add(CloneModule(module));
            }

            fork._changes.AddRange(_changes);
            fork._events.AddRange(_events);
            return fork;
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Atomically installs a fork's state into this root. Existing module instances keep their
    /// object identity (callers may still hold references); their mutable runtime fields and the
    /// backend are replaced by the fork's state. The fork becomes an inert shell and must only
    /// be released with <see cref="Dispose"/>; its backend is now owned by this root.
    /// </summary>
    public void AdoptFork(CharacterDomain fork)
    {
        ArgumentNullException.ThrowIfNull(fork);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ObjectDisposedException.ThrowIf(fork._disposed, fork);
        if (!ReferenceEquals(_setup, fork._setup))
        {
            throw new InvalidOperationException("A fork can only be adopted by its originating domain.");
        }

        var liveById = _modules.ToDictionary(m => m.Id);
        foreach (var donor in fork._modules)
        {
            if (liveById.TryGetValue(donor.Id, out var live) && live.GetType() != donor.GetType())
            {
                throw new InvalidOperationException($"Fork module {donor.Id.Value} changed kind.");
            }
        }

        var adopted = new List<ModuleInstance>(fork._modules.Count);
        foreach (var donor in fork._modules)
        {
            if (!liveById.TryGetValue(donor.Id, out var live))
            {
                adopted.Add(donor);
                continue;
            }

            CopyModuleState(live, donor);
            adopted.Add(live);
        }

        _modules.Clear();
        _modules.AddRange(adopted);
        _changes.Clear();
        _changes.AddRange(fork._changes);
        _events.Clear();
        _events.AddRange(fork._events);
        _readouts = new Dictionary<ModuleInstanceId, OrderMonitorReadout>(fork._readouts);
        _nextModuleValue = fork._nextModuleValue;
        _changeSequence = fork._changeSequence;
        _eventSequence = fork._eventSequence;
        _assemblyVersion = fork._assemblyVersion;
        _lastWorldTick = fork._lastWorldTick;
        _frozen = fork._frozen;
        _frozenReason = fork._frozenReason;
        _configurationLocked = fork._configurationLocked;

        var discarded = _backend;
        _backend = fork._backend;
        _lifecycle = fork._lifecycle;
        fork._disposed = true;
        var retained = discarded is IForkableCharacterDomainBackend forkable
            && forkable.RetainAfterFork(_backend);
        if (retained)
        {
            return;
        }

        try
        {
            discarded.Dispose();
        }
        catch
        {
            // The commit already happened in atomically-swapped managed state; a cleanup error
            // from the discarded backend must not turn it into a reported failed transaction.
        }
    }

    private static ModuleInstance CloneModule(ModuleInstance module) => module switch
    {
        ProducerModuleInstance producer => new ProducerModuleInstance(producer.Id, producer.Definition)
        {
            Installed = producer.Installed,
            Enabled = producer.Enabled,
            ElapsedTicks = producer.ElapsedTicks,
            Buffered = producer.Buffered,
            RuntimeBlockReason = producer.RuntimeBlockReason,
        },
        WorkbenchModuleInstance workbench => new WorkbenchModuleInstance(workbench.Id, workbench.Definition)
        {
            Installed = workbench.Installed,
            Enabled = workbench.Enabled,
            Handle = workbench.Handle,
            RuntimeBlockReason = workbench.RuntimeBlockReason,
        },
        OrderModuleInstance order => new OrderModuleInstance(order.Id, order.Definition)
        {
            Installed = order.Installed,
            Enabled = order.Enabled,
        },
        _ => throw new InvalidOperationException($"Unknown module instance type '{module.GetType().Name}'."),
    };

    private static void CopyModuleState(ModuleInstance target, ModuleInstance source)
    {
        target.Installed = source.Installed;
        target.Enabled = source.Enabled;
        if (target is ProducerModuleInstance targetProducer && source is ProducerModuleInstance sourceProducer)
        {
            targetProducer.ElapsedTicks = sourceProducer.ElapsedTicks;
            targetProducer.Buffered = sourceProducer.Buffered;
            targetProducer.RuntimeBlockReason = sourceProducer.RuntimeBlockReason;
        }
        else if (target is WorkbenchModuleInstance targetWorkbench && source is WorkbenchModuleInstance sourceWorkbench)
        {
            targetWorkbench.Handle = sourceWorkbench.Handle;
            targetWorkbench.RuntimeBlockReason = sourceWorkbench.RuntimeBlockReason;
        }
    }

    public ProducerModuleInstance CreateProducer(ProducerModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new ProducerModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public WorkbenchModuleInstance CreateWorkbench(WorkbenchModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new WorkbenchModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public OrderModuleInstance CreateOrder(OrderModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new OrderModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public ResourceView CaptureResource() => _backend.CaptureResource();

    /// <summary>
    /// Owner-full neutral snapshot when the backend supports it. This does not change the
    /// existing aggregate <see cref="CaptureResource"/> contract used by generic test backends.
    /// </summary>
    public ResourceWorldDetailsView? CaptureResourceDetails()
        => (_backend as ICharacterDomainDetailSource)?.CaptureResourceDetails();

    /// <summary>Assembly change (configuration fact): install a created module instance.</summary>
    public AssemblyChangeResult Install(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleAlreadyInstalled, _assemblyVersion);

        BackendModuleHandle? handle = null;
        string? workbenchRuntimeBlockReason = null;
        if (module is WorkbenchModuleInstance workbench)
        {
            var installed = _backend.InstallWorkbench(workbench.Definition);
            if (!installed.Accepted)
            {
                // The backend's InvalidArgument means this configuration cannot be activated
                // with the current runtime capabilities (for example an empty shape/liquid set
                // or zero capacity). Keep the logical installation and surface a runtime
                // diagnostic; do not let one unusable module abort the whole match compile.
                if (string.Equals(installed.ErrorCode, "InvalidArgument", StringComparison.Ordinal))
                {
                    workbenchRuntimeBlockReason = installed.ErrorCode;
                }
                else
                {
                    return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion, installed.ErrorCode);
                }
            }
            else if (installed.Handle is BackendModuleHandle installedHandle)
            {
                handle = installedHandle;
            }
            else
            {
                return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion, "MissingBackendHandle");
            }

            workbench.Handle = handle;
            workbench.RuntimeBlockReason = workbenchRuntimeBlockReason;
        }

        if (module is ProducerModuleInstance producer)
        {
            producer.ElapsedTicks = 0;
            producer.Buffered = 0;
        }

        if (module is WorkbenchModuleInstance wb)
        {
            wb.Handle = handle;
        }

        module.Installed = true;
        module.Enabled = true;
        var committed = CommitChange(AssemblyChangeKind.Install, module);
        if (module is WorkbenchModuleInstance { RuntimeBlockReason: { } reason })
        {
            AddEvent(new WorkbenchRuntimeBlockedEvent(NextEventSequence(), module.Id, reason), null);
        }

        return committed;
    }

    /// <summary>Assembly change: uninstall a module instance and release its runtime/backend attachments.</summary>
    public AssemblyChangeResult Uninstall(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);

        if (module is WorkbenchModuleInstance workbench)
        {
            if (workbench.Handle is BackendModuleHandle handle && !_backend.RemoveWorkbench(handle))
            {
                return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion);
            }

            workbench.Handle = null;
            workbench.RuntimeBlockReason = null;
        }

        if (module is ProducerModuleInstance producer)
        {
            producer.ElapsedTicks = 0;
            producer.Buffered = 0;
        }

        module.Installed = false;
        module.Enabled = false;
        return CommitChange(AssemblyChangeKind.Uninstall, module);
    }

    /// <summary>Assembly change: enable an installed module instance.</summary>
    public AssemblyChangeResult Enable(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);
        if (module.Enabled) return AssemblyChangeResult.Rejected(DomainRejectCode.AssemblyStateUnchanged, _assemblyVersion);

        module.Enabled = true;
        return CommitChange(AssemblyChangeKind.Enable, module);
    }

    /// <summary>Assembly change: disable an installed module instance (runtime is kept, behavior stops).</summary>
    public AssemblyChangeResult Disable(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);
        if (!module.Enabled) return AssemblyChangeResult.Rejected(DomainRejectCode.AssemblyStateUnchanged, _assemblyVersion);

        module.Enabled = false;
        return CommitChange(AssemblyChangeKind.Disable, module);
    }

    /// <summary>
    /// Tick-end production and routine monitor refresh driven by the single global ATB world tick.
    /// The domain never ticks itself; the authority calls this once per world tick in stable order.
    /// </summary>
    public void OnWorldTickEnd(int worldTick, int? causeEventId = null)
    {
        if (_frozen)
        {
            return;
        }

        if (worldTick <= _lastWorldTick)
        {
            throw new ArgumentOutOfRangeException(nameof(worldTick), "World tick must advance monotonically.");
        }

        _lastWorldTick = worldTick;

        foreach (var module in _modules)
        {
            if (module is not ProducerModuleInstance producer || !producer.Installed || !producer.Enabled)
            {
                continue;
            }

            AdvanceProducer(producer, causeEventId);
        }

        RefreshMonitors(MonitorRefreshReason.WorldTickEnd, causeEventId);
    }

    /// <summary>
    /// Executes an order macro entirely inside the embedded domain world. It has no outer tick,
    /// action or lock cost; the ATB layer decides how the action itself is consumed (R3).
    /// Legality is re-checked against the backend preview (Q6 conservative default).
    /// </summary>
    public OrderMacroResult ExecuteOrderMacro(ModuleInstanceId moduleId, int maxSchedulerTicks, int? causeEventId = null)
    {
        if (maxSchedulerTicks < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSchedulerTicks), "Scheduler tick bound must be at least 1.");
        }

        if (_frozen) return new OrderMacroResult(false, DomainRejectCode.DomainFrozen, _frozenReason, null);
        if (FindModule(moduleId) is not OrderModuleInstance order)
        {
            return new OrderMacroResult(false, DomainRejectCode.NotAnOrderModule, null, null);
        }

        if (!order.Installed)
        {
            return new OrderMacroResult(false, DomainRejectCode.ModuleNotInstalled, null, null);
        }

        if (!order.Enabled)
        {
            return new OrderMacroResult(false, DomainRejectCode.ModuleUnavailable, null, null);
        }

        if (!_lifecycle.CanExecute(order))
        {
            return new OrderMacroResult(false, DomainRejectCode.OrderLifecycleRejected, null, null);
        }

        var preview = _backend.PreviewOrder(order.Definition);
        if (!preview.Feasible)
        {
            return new OrderMacroResult(false, DomainRejectCode.OrderInfeasible, preview.ErrorCode, null);
        }

        var execution = _backend.ExecuteOrder(order.Definition, maxSchedulerTicks);
        if (execution.Outcome == OrderMacroOutcome.Faulted || IsWorldFaulted)
        {
            Freeze("commit-faulted");
        }
        if (execution.Outcome == OrderMacroOutcome.NotStarted)
        {
            return new OrderMacroResult(false, DomainRejectCode.BackendRejected, execution.ErrorCode, execution);
        }

        foreach (var stage in execution.Stages)
        {
            AddEvent(
                new OrderStageTransitionedEvent(
                    NextEventSequence(),
                    order.Id,
                    stage.SchedulerTick,
                    stage.State,
                    stage.StageIndex,
                    stage.StageName,
                    stage.StageOk,
                    stage.DeliveredJars,
                    stage.TotalJars),
                causeEventId);
        }

        _lifecycle.RecordOutcome(order, execution.Outcome);
        AddEvent(
            new OrderMacroCompletedEvent(
                NextEventSequence(),
                order.Id,
                execution.Outcome,
                execution.DeliveredJars,
                execution.TotalJars),
            causeEventId);
        RefreshMonitors(MonitorRefreshReason.OrderExecuted, causeEventId);
        return new OrderMacroResult(true, null, execution.ErrorCode, execution);
    }

    /// <summary>
    /// Validates an order action against the most recent monitor readout token and re-checks
    /// feasibility with the backend (Q6 conservative default: readouts are derived caches).
    /// Pure: performs no state mutation and exposes no hidden resource/order detail.
    /// </summary>
    public OrderActionPreviewResult PreviewOrderAction(ModuleInstanceId orderId, string? readoutToken)
    {
        if (_frozen)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.Unavailable, 0, 0);
        }

        if (FindModule(orderId) is not OrderModuleInstance order)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.NotFound, 0, 0);
        }

        if (!order.Installed || !order.Enabled || !_lifecycle.CanExecute(order))
        {
            return new OrderActionPreviewResult(OrderActionReadiness.Unavailable, 0, 0);
        }

        if (string.IsNullOrWhiteSpace(readoutToken))
        {
            return new OrderActionPreviewResult(OrderActionReadiness.ReadoutRequired, 0, 0);
        }

        if (!ReadoutStamp.TryParse(readoutToken, out var stamp) ||
            !_readouts.TryGetValue(orderId, out var readout) ||
            readout.Stamp != stamp)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.ReadoutStale, 0, 0);
        }

        // Authoritative re-check at action time; if the backend changed since the readout,
        // the cached stamp is stale rather than silently trusted.
        var authoritative = _backend.PreviewOrder(order.Definition);
        if (authoritative.BackendVersion != readout.Stamp.BackendVersion ||
            authoritative.Feasible != readout.Feasible ||
            authoritative.TotalJars != readout.TotalJars ||
            authoritative.PlannerCost != readout.PlannerCost)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.ReadoutStale, 0, 0);
        }

        if (!readout.Feasible)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.Infeasible, 0, 0);
        }

        return new OrderActionPreviewResult(
            OrderActionReadiness.Feasible,
            authoritative.TotalJars,
            authoritative.PlannerCost);
    }

    /// <summary>
    /// Executes an order action only when its readout token is current and the authoritative
    /// preview is feasible; maps failures/blocks/cancellations as terminal outcomes without
    /// rolling back already-committed embedded-world changes.
    /// </summary>
    public OrderActionAttemptResult ExecuteOrderAction(
        ModuleInstanceId orderId,
        string? readoutToken,
        int maxSchedulerTicks,
        int? causeEventId = null)
    {
        if (maxSchedulerTicks < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSchedulerTicks), "Scheduler tick bound must be at least 1.");
        }

        var preview = PreviewOrderAction(orderId, readoutToken);
        if (preview.Readiness != OrderActionReadiness.Feasible)
        {
            return new OrderActionAttemptResult(preview.Readiness, null);
        }

        var macro = ExecuteOrderMacro(orderId, maxSchedulerTicks, causeEventId);
        if (macro.Execution is { } execution)
        {
            return new OrderActionAttemptResult(OrderActionReadiness.Feasible, execution);
        }

        var readiness = macro.Reject switch
        {
            DomainRejectCode.OrderInfeasible => OrderActionReadiness.Infeasible,
            DomainRejectCode.NotAnOrderModule => OrderActionReadiness.NotFound,
            _ => OrderActionReadiness.Unavailable,
        };
        return new OrderActionAttemptResult(readiness, null);
    }

    /// <summary>
    /// Idempotently freezes configuration once the battle starts. Unlike <see cref="Freeze"/>,
    /// this keeps world-tick production, order execution and readouts running.
    /// </summary>
    public void LockConfiguration()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _configurationLocked = true;
    }

    /// <summary>
    /// Freezes the domain on unit death/leave: stops production, monitor refresh, gauge/action
    /// and assembly changes, without rewriting the embedded world (ADR-0002/Q8 default).
    /// </summary>
    public bool Freeze(string reason, int? causeEventId = null)
    {
        if (_frozen)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Freeze reason is required.", nameof(reason));
        }

        _frozen = true;
        _frozenReason = reason;
        AddEvent(new DomainFrozenEvent(NextEventSequence(), reason), causeEventId);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _backend.Dispose();
    }

    private void AdvanceProducer(ProducerModuleInstance producer, int? causeEventId = null)
    {
        var definition = producer.Definition;
        var permanentBlock = definition.AmountPerCycle <= 0
            ? "ProductionAmountZero"
            : definition.BufferCapacity <= 0
                ? "BufferCapacityZero"
                : null;
        if (permanentBlock is not null)
        {
            ReportProducerBlocked(producer, permanentBlock, causeEventId);
            return;
        }

        producer.ElapsedTicks++;
        if (producer.ElapsedTicks >= definition.IntervalTicks)
        {
            producer.ElapsedTicks = 0;
            var room = definition.BufferCapacity - producer.Buffered;
            var added = room <= 0 ? 0 : Math.Min(definition.AmountPerCycle, room);
            if (added > 0)
            {
                producer.Buffered += added;
                AddEvent(new ProducerProducedEvent(NextEventSequence(), producer.Id, added, producer.Buffered), causeEventId);
            }
        }

        var delivered = 0;
        var blocked = false;
        while (producer.Buffered > 0)
        {
            var accepted = definition.OutputKind switch
            {
                ProducerOutputKind.Liquid => _backend.AddLiquid(definition.Liquid, 1),
                ProducerOutputKind.Jar => _backend.AddJar(definition.Shape!.Value, definition.Liquid),
                ProducerOutputKind.EmptyJar => _backend.AddJar(definition.Shape!.Value, LiquidKind.Empty),
                _ => false,
            };
            if (!accepted)
            {
                blocked = true;
                break;
            }

            producer.Buffered--;
            delivered++;
        }

        if (delivered > 0)
        {
            AddEvent(
                new ResourceDeliveredEvent(
                    NextEventSequence(),
                    producer.Id,
                    definition.OutputKind,
                    definition.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.EmptyJar ? definition.Shape : null,
                    definition.Liquid,
                    delivered),
                causeEventId);
        }

        if (blocked)
        {
            ReportProducerBlocked(producer, "ResourceDomainRejectedOutput", causeEventId, suppressRepeated: false);
        }
        else if (delivered > 0)
        {
            producer.RuntimeBlockReason = null;
        }
    }

    private void ReportProducerBlocked(
        ProducerModuleInstance producer,
        string reason,
        int? causeEventId,
        bool suppressRepeated = true)
    {
        if (suppressRepeated && string.Equals(producer.RuntimeBlockReason, reason, StringComparison.Ordinal))
        {
            return;
        }

        producer.RuntimeBlockReason = reason;
        AddEvent(
            new ProducerDeliveryBlockedEvent(NextEventSequence(), producer.Id, producer.Buffered, reason),
            causeEventId);
    }

    private void RefreshMonitors(MonitorRefreshReason reason, int? causeEventId = null)
    {
        var next = new Dictionary<ModuleInstanceId, OrderMonitorReadout>();
        foreach (var module in _modules)
        {
            if (module is not OrderModuleInstance order || !order.Installed || !order.Enabled)
            {
                continue;
            }

            var preview = _backend.PreviewOrder(order.Definition);
            var stamp = new ReadoutStamp(_lastWorldTick, _assemblyVersion, preview.BackendVersion);

            // Derive the "after one execution" expected resource from the CURRENT snapshot plus
            // the engine's forwarded future deltas. This is a prediction only: it never writes
            // back to the engine (CaptureResource is read-only), never touches MatchState, and
            // lives on the owner-private readout with the same stamp as its invalidation key.
            var current = _backend.CaptureResource();
            var expected = new ExpectedResourceView(
                current.BackendVersion,
                current.JarCount,
                current.JarCapacity,
                current.LiquidStocks,
                preview.LiquidConsumed,
                preview.LiquidRecovered,
                preview.LiquidTransferred,
                preview.SessionRevision);

            next[order.Id] = new OrderMonitorReadout(
                order.Id,
                stamp,
                preview.Feasible,
                preview.ErrorCode,
                preview.PlannerCost,
                preview.TotalJars,
                expected);
            AddEvent(
                new OrderMonitorRefreshedEvent(
                    NextEventSequence(),
                    order.Id,
                    stamp,
                    preview.Feasible,
                    preview.ErrorCode,
                    reason),
                causeEventId);
        }

        _readouts = next;
    }

    private AssemblyChangeResult CommitChange(AssemblyChangeKind kind, ModuleInstance module)
    {
        _assemblyVersion++;
        var record = new AssemblyChangeRecord(++_changeSequence, _assemblyVersion, kind, module.Id, module.Kind);
        _changes.Add(record);
        AddEvent(new AssemblyChangedDomainEvent(NextEventSequence(), record), null);
        RefreshMonitors(MonitorRefreshReason.AssemblyChanged);
        return new AssemblyChangeResult(true, null, _assemblyVersion, record);
    }

    private AssemblyChangeResult FrozenReject() =>
        AssemblyChangeResult.Rejected(DomainRejectCode.DomainFrozen, _assemblyVersion, _frozenReason);

    private AssemblyChangeResult ConfigurationLockedReject() =>
        AssemblyChangeResult.Rejected(DomainRejectCode.ConfigurationLocked, _assemblyVersion);

    private void RejectConfigurationCreationIfLocked()
    {
        if (_configurationLocked)
        {
            throw new InvalidOperationException("Configuration is locked after battle start.");
        }
    }

    private ModuleInstance? FindModule(ModuleInstanceId moduleId) =>
        _modules.FirstOrDefault(m => m.Id == moduleId);

    private ModuleInstanceId NextModuleId() => new(_nextModuleValue++);

    /// <summary>Records one domain event, attaching the causing kernel event id when supplied.</summary>
    private void AddEvent(DomainEvent domainEvent, int? causeEventId)
        => _events.Add(causeEventId is int cause ? domainEvent with { CauseEventId = cause } : domainEvent);

    private int NextEventSequence() => ++_eventSequence;

    private static void ValidateSetup(CharacterDomainSetup setup)
    {
        if (setup.Shapes is null) throw new ArgumentException("Shape catalog is required.");
        if (setup.Role is null) throw new ArgumentException("Role core is required.");
        if (setup.Role.World is null) throw new ArgumentException("A character domain requires a role with a resource world construct.");
        EnsureValid(ContentValidation.Validate(setup.Role, setup.Shapes));
        if (setup.ResourceJarCapacity <= 0 || setup.ResourceLiquidCapacity <= 0)
        {
            throw new ArgumentException("Resource zone capacities must be positive.");
        }

        if (setup.ResourceAcceptedLiquids is null || setup.ResourceAcceptedLiquids.Count == 0)
        {
            throw new ArgumentException("Resource accepted liquids must be non-empty.");
        }

        var seen = new HashSet<LiquidKind>();
        foreach (var liquid in setup.ResourceAcceptedLiquids)
        {
            if (!LiquidSemantics.IsRoleLiquid(liquid) || !seen.Add(liquid))
            {
                throw new ArgumentException("Resource accepted liquids must be unique Yin/Yang values.");
            }
        }

        if (setup.InitialResourceLiquidCount < 0 || setup.InitialResourceLiquidCount > setup.ResourceLiquidCapacity)
        {
            throw new ArgumentException("Initial resource liquid count is out of range.");
        }

        if (!LiquidSemantics.IsValidJarLiquid(setup.InitialResourceLiquid))
        {
            throw new ArgumentException("Initial resource liquid kind is invalid.");
        }

        if (setup.InitialResourceLiquidCount > 0 &&
            (!LiquidSemantics.IsRoleLiquid(setup.InitialResourceLiquid) || !seen.Contains(setup.InitialResourceLiquid)))
        {
            throw new ArgumentException("Initial resource liquid must be an accepted Yin/Yang liquid.");
        }

        var initialJars = setup.InitialJars ?? [];
        if (initialJars.Count > setup.ResourceJarCapacity)
            throw new ArgumentException("Initial JAR inventory exceeds resource-zone jar capacity.");
        foreach (var jar in initialJars)
        {
            if (jar is null || !setup.Shapes.Contains(jar.Shape) || !LiquidSemantics.IsValidJarLiquid(jar.Liquid))
                throw new ArgumentException("Initial JAR inventory contains an unknown shape or invalid liquid state.");
            if (jar.Liquid != LiquidKind.Empty && !seen.Contains(jar.Liquid))
                throw new ArgumentException("Initial JAR liquid must be accepted by the character resource zone.");
        }
    }

    private static void EnsureValid(IReadOnlyList<ContentError> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        throw new ArgumentException(string.Join("; ", errors.Select(e => e.Code + " @" + e.Path + ": " + e.Message)));
    }
}

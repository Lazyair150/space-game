using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;
using ActionRejectCode = AtbDuel.Contracts.ActionRejectCode;
using ContractActionReject = AtbDuel.Contracts.ActionReject;

namespace AtbDuel.Authority;

public enum AuthorityAssemblyTrigger
{
    ExternalCommand = 0,
    ActionEffect = 1,
    PhaseEvent = 2,
}

public sealed record AuthorityChangeResult(
    bool Accepted,
    string? RejectCode,
    int AssemblyVersion,
    long Revision);

/// <summary>
/// Authoritative match runtime (R4.1–R4.6). It coordinates the pure deterministic kernel with
/// one <see cref="AuthorityDomainStore"/> of character domains, a single intent path, optimistic
/// concurrency, lifecycle/quarantine and the single projection filter. Concrete ownership is
/// delegated to focused collaborators (controller registry, intent ledger, preview forks,
/// order port, view builder), none of which holds an independent copy of authoritative state.
/// Every state-changing game operation is an intent; rejected intents and duplicates never
/// mutate state, revision or event streams.
/// </summary>
public sealed partial class AuthoritySession : IDisposable
{
    private readonly AuthoritySetup _setup;
    private readonly KernelMatch _match;
    private readonly IReadOnlyDictionary<SkillInstanceId, SkillInstance> _skillInstances;
    private readonly SkillLibrary _skillInventory;
    // Skill definition id -> role ids allowed to install it. Unmapped definitions are general
    // character skills open to every role.
    private readonly IReadOnlyDictionary<string, IReadOnlySet<string>> _exclusiveSkillRoles;
    private readonly Dictionary<UnitId, RoleInstance> _roleInstances = [];
    private readonly AuthorityDomainStore _domains = new();
    private readonly Dictionary<UnitId, KernelSide> _sides;
    private readonly Dictionary<UnitId, WeaponComposition> _weapons;
    private readonly AuthorityProjector _projector;
    private readonly AuthorityControllerRegistry _controllers = new();
    private readonly AuthorityIntentLedger _intents;
    private readonly AuthorityOrderPort _orderBridge;
    private readonly AuthorityPreviewForks _previewForks;
    private readonly AuthorityConfiguration _configuration;
    private readonly TickBridge _tickBridge;
    private readonly Dictionary<ViewerScope, PlayerView> _initialViews;
    private IReadOnlyDictionary<ViewerScope, PlayerView>? _quarantinedViews;
    private IReadOnlyDictionary<ViewerScope, ProjectedEvent[]>? _quarantinedEvents;
    private int _projectedEventCursor;
    private long _publicRevision;
    private AuthoritySessionStatus _status = AuthoritySessionStatus.Setup;
    private bool _disposed;

    private AuthoritySession(AuthoritySetup setup)
    {
        _setup = setup;
        _intents = new AuthorityIntentLedger();
        _sides = [];
        _weapons = [];
        _skillInstances = BuildSkillInstances(setup);
        _skillInventory = setup.SkillInventory ?? new SkillLibrary(_skillInstances.Values);
        _exclusiveSkillRoles = BuildExclusiveSkillRoles(setup.Skills);
        var seeds = new List<UnitSeed>();

        _previewForks = new AuthorityPreviewForks(_domains, setup.Skills, _skillInstances);
        _orderBridge = new AuthorityOrderPort(_previewForks, setup.OrderSchedulerBudget, setup.Skills, _skillInstances);
        _tickBridge = new TickBridge(this);

        foreach (var unit in setup.Units.OrderBy(u => u.UnitId))
        {
            if (unit.Domain is not null && unit.Domain.Id.Value != unit.UnitId)
            {
                throw new ArgumentException(
                    $"Character domain identity {unit.Domain.Id.Value} must equal unit identity {unit.UnitId}.",
                    nameof(setup));
            }

            // The role template is the single fact source for identity and base seed values:
            // either the embedded domain role or the domain-less unit's role; no flattened
            // BaseTick / MaxHp / RoleId / RoleName copies exist in the setup.
            var role = unit.Domain?.Role ?? unit.Role
                ?? throw new ArgumentException(
                    $"Unit {unit.UnitId} must carry a role definition when it has no character domain.",
                    nameof(setup));
            if (unit.Domain is not null && unit.Role is not null
                && (!string.Equals(unit.Role.Id, unit.Domain.Role.Id, StringComparison.Ordinal)
                    || !string.Equals(unit.Role.Name, unit.Domain.Role.Name, StringComparison.Ordinal)
                    || unit.Role.BaseTick != unit.Domain.Role.BaseTick
                    || unit.Role.MaxHp != unit.Domain.Role.MaxHp))
            {
                throw new ArgumentException(
                    $"Unit {unit.UnitId} role '{unit.Role.Id}' does not match domain role '{unit.Domain.Role.Id}'.",
                    nameof(setup));
            }

            var id = new UnitId(unit.UnitId);
            var kernelSide = (KernelSide)(int)unit.Side;
            var defense = ArmorComposition.Evaluate(unit.EquippedArmors);
            _sides[id] = kernelSide;
            _weapons[id] = unit.Weapons;
            // Absence of a resource domain is a legal unit shape: no domain is created, no module
            // or order actions exist for it, and the character individual simply has no ResourceSystem.
            var resourceDomain = unit.Domain is null
                ? null
                : CharacterDomain.Create(unit.Domain, unit.BackendFactory, unit.LifecycleFactory?.Invoke());
            if (resourceDomain is not null)
            {
                _domains.Add(id, resourceDomain);
            }
            var registry = new SkillInstallationRegistry();
            var (slot1, slot2) = WeaponCompiler.Materialize(unit.Weapons, registry);
            // A character individual always exists in the match even when either or both weapon
            // slots are empty (absence of a weapon is a legal state, not a missing role).
            var roleInstance = new RoleInstance(
                new RoleInstanceId(unit.RoleInstanceId?.Value ?? $"unit:{unit.UnitId}"),
                role,
                resourceDomain,
                slot1,
                slot2,
                registry,
                unit.EquippedArmors);
            roleInstance.SetCurrentWeaponOrdinal(unit.Weapons.CurrentOrdinal);
            InstallExistingSkillInstances(roleInstance, _skillInventory, _skillInstances, unit);
            _roleInstances.Add(id, roleInstance);

            seeds.Add(UnitSeed.Battle(
                unit.UnitId,
                kernelSide,
                unit.Cell,
                role.BaseTick,
                role.MaxHp,
                unit.Hp,
                currentWeapon: WeaponCompiler.ToKernelProfile(roleInstance.WeaponAtOrdinal(1), _skillInventory),
                reserveWeapon: WeaponCompiler.ToKernelProfile(roleInstance.WeaponAtOrdinal(2), _skillInventory),
                characterSkillIds: roleInstance.Skills.ResolveInstalled(_skillInventory).Select(instance => instance.Id.Value).OrderBy(skillId => skillId, StringComparer.Ordinal).ToArray(),
                physicalAttack: role.PhysicalAttack,
                magicAttack: role.MagicAttack,
                physicalArmor: defense.PhysicalArmor,
                magicArmor: defense.MagicArmor,
                channelResistanceBasisPoints: defense.ChannelResistanceBasisPoints));
        }

        _match = KernelMatch.Create(
            setup.Seed,
            seeds,
            policies: TempoCompiler.ToKernel(setup.Tempo),
            // Typed SkillInstanceId handles stop at the kernel boundary: the pure kernel only
            // knows neutral string ids for its compiled skill profiles.
            skills: AuthoritySkillCatalog.BuildKernelSkills(_skillInventory, setup.Skills)
                .ToDictionary(pair => pair.Key.Value, pair => pair.Value),
            orderActions: _orderBridge,
            tickEndObserver: _tickBridge,
            battlefield: BattlefieldCompiler.ToKernel(setup.Battlefield),
            phaseGraph: PhaseGraphCompiler.ToKernel(setup.PhaseGraph),
            visibility: VisibilityCompiler.ToKernel(setup.Visibility),
            rules: RuleCompiler.ToKernel(setup.RuleSet));
        _configuration = new AuthorityConfiguration(
            _domains,
            _match,
            _intents,
            InvalidateActionDraft,
            EnsureNotClosed,
            SyncLifecycle,
            OnPublicCommandAccepted,
            ProjectNewEvents,
            () => _status,
            () => _publicRevision);
        _projector = new AuthorityProjector(_sides, _weapons);
        _projector.RecordState(_match.State);
        _initialViews = new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = BuildView(ViewerScope.Player0),
            [ViewerScope.Player1] = BuildView(ViewerScope.Player1),
            [ViewerScope.Spectator] = BuildView(ViewerScope.Spectator),
        };
    }

    private static IReadOnlyDictionary<string, IReadOnlySet<string>> BuildExclusiveSkillRoles(
        IReadOnlyDictionary<string, SkillDefinition>? skills)
    {
        var exclusive = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        if (skills is null)
        {
            return exclusive;
        }

        foreach (var (skillId, skill) in skills.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (skill?.ExclusiveRoleIds is not { Count: > 0 } roleIds)
            {
                continue;
            }

            exclusive[skillId] = roleIds.ToHashSet(StringComparer.Ordinal);
        }

        return exclusive;
    }

    private static IReadOnlyDictionary<SkillInstanceId, SkillInstance> BuildSkillInstances(AuthoritySetup setup)
    {
        var instances = new Dictionary<SkillInstanceId, SkillInstance>();
        foreach (var raw in setup.SkillInventory?.Instances ?? [])
        {
            var instance = raw.Validate();
            ValidateSkillInstanceDefinition(instance, setup.Skills);
            if (!instances.TryAdd(instance.Id, instance))
                throw new ArgumentException($"Duplicate skill instance id '{instance.Id}'.", nameof(setup));
        }
        return instances;
    }

    private static void ValidateSkillInstanceDefinition(
        SkillInstance instance,
        IReadOnlyDictionary<string, SkillDefinition> definitions)
    {
        if (!definitions.TryGetValue(instance.DefinitionId, out var definition))
            throw new ArgumentException($"Skill instance '{instance.Id}' references unknown definition '{instance.DefinitionId}'.");
        if (instance.Kind != definition.Kind)
            throw new ArgumentException($"Skill instance '{instance.Id}' category '{instance.Kind}' does not match definition '{definition.Id}' category '{definition.Kind}'.");

        var tierErrors = SkillPowerTierResolver.Validate(definition);
        if (tierErrors.Count > 0)
            throw new ArgumentException($"Skill definition '{definition.Id}' has invalid power levels: {string.Join("; ", tierErrors)}.");
    }

    private void InstallExistingSkillInstances(
        RoleInstance role,
        SkillLibrary inventory,
        IReadOnlyDictionary<SkillInstanceId, SkillInstance> instances,
        AuthorityUnitSetup unit)
    {
        var unitId = unit.UnitId;
        Install(ResolveAssigned(unit.CharacterSkillInstanceIds, SkillKind.Character, role.Definition), role.Skills, "character");
        Install(ResolveAssigned(unit.CurrentWeaponSkillInstanceIds, SkillKind.Weapon), role.CurrentWeapon?.Skills, "current weapon");
        Install(ResolveAssigned(unit.ReserveWeaponSkillInstanceIds, SkillKind.Weapon), role.ReserveWeapon?.Skills, "reserve weapon");

        IReadOnlyList<SkillInstance> ResolveAssigned(
            IReadOnlyList<SkillInstanceId>? explicitIds,
            SkillKind expectedKind,
            RoleCoreDefinition? roleOwner = null)
        {
            if (explicitIds is null)
                return [];

            var resolved = new List<SkillInstance>(explicitIds.Count);
            foreach (var id in explicitIds)
            {
                if (!instances.TryGetValue(id, out var instance))
                    throw new ArgumentException($"Unit {unitId} references missing skill instance '{id}'.", nameof(unit));

                if (instance.Kind != expectedKind)
                    throw new ArgumentException(
                        $"Unit {unitId} {expectedKind} slot cannot install skill '{id}' of category '{instance.Kind}'.",
                        nameof(unit));

                if (expectedKind == SkillKind.Character
                    && roleOwner is not null
                    && _exclusiveSkillRoles.TryGetValue(instance.DefinitionId, out var allowedRoleIds)
                    && !allowedRoleIds.Contains(roleOwner.Id))
                {
                    throw new ArgumentException(
                        $"Unit {unitId} role '{roleOwner.Id}' cannot install role-exclusive skill '{instance.DefinitionId}' owned by role(s) {string.Join(", ", allowedRoleIds.OrderBy(id => id, StringComparer.Ordinal))}.",
                        nameof(unit));
                }

                resolved.Add(instance);
            }
            return resolved;
        }

        void Install(IReadOnlyList<SkillInstance> skills, SkillSlotCollection? slots, string ownerLabel)
        {
            if (skills.Count == 0)
                return;
            if (slots is null)
                throw new ArgumentException(
                    $"Unit {unitId} has no {ownerLabel} to install weapon skills into.",
                    nameof(unit));
            if (skills.Count > slots.Capacity)
                throw new ArgumentException(
                    $"Unit {unitId} {ownerLabel} has {skills.Count} skills but only {slots.Capacity} skill slots.",
                    nameof(unit));

            for (var index = 0; index < skills.Count; index++)
            {
                var result = slots.Install(index, skills[index].Id, inventory);
                if (!result.Accepted)
                    throw new ArgumentException(
                        $"Unit {unitId} {ownerLabel} could not install skill '{skills[index].Id}': {result.Reject}.",
                        nameof(unit));
            }
        }
    }

    public static AuthoritySession Create(AuthoritySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Units is null || setup.Units.Count == 0)
        {
            throw new ArgumentException("At least one unit is required.", nameof(setup));
        }

        if (setup.OrderSchedulerBudget < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(setup), "Order scheduler budget must be at least 1.");
        }

        var seen = new HashSet<int>();
        foreach (var unit in setup.Units)
        {
            ArgumentNullException.ThrowIfNull(unit);
            if (unit.UnitId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(setup), "Unit id must be positive.");
            }

            if (!seen.Add(unit.UnitId))
            {
                throw new ArgumentException("Duplicate unit id: " + unit.UnitId, nameof(setup));
            }

            if (unit.Domain is null && unit.Role is null)
            {
                throw new ArgumentException(
                    $"Unit {unit.UnitId} must supply either a character domain setup or a role definition.",
                    nameof(setup));
            }

            ArgumentNullException.ThrowIfNull(unit.BackendFactory);
        }

        return new AuthoritySession(setup);
    }

    /// <summary>Public revision: advances only on publicly observable authoritative transitions.</summary>
    public long Revision => _publicRevision;

    public AuthoritySessionStatus Status => _status;

    public IReadOnlyList<ControllerPeekRecord> PeekAudit => _controllers.PeekAudit;

    public AuthoritySession BindController(PlayerSide seat, IPlayerController controller, bool allowPeek = false)
    {
        EnsureNotClosed();
        _controllers.Bind(seat, controller, allowPeek);
        return this;
    }

    public ControllerBinding? GetControllerBinding(PlayerSide seat) => _controllers.GetBinding(seat);

    /// <summary>
    /// Replaces the controller bound to one seat before play starts. A compiled preparation
    /// session defaults both seats to external human control; an embedding host may install a
    /// deterministic opponent controller before submitting BeginBattle without changing drafts
    /// or the prepared roster. Rebinding is rejected once the session leaves Setup.
    /// </summary>
    public AuthoritySession RebindController(PlayerSide seat, IPlayerController controller, bool allowPeek = false)
    {
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Setup)
        {
            throw new InvalidOperationException("Controllers can only be rebound while the session is in Setup.");
        }

        _controllers.Rebind(seat, controller, allowPeek);
        return this;
    }

    /// <summary>Invokes the bound controller with its legal projection (and audited peek if explicitly allowed).</summary>
    public ControllerInvocation InvokeController(PlayerSide seat)
    {
        EnsureNotClosed();
        var availableActions = GetActionCandidates(seat);
        var (binding, context) = _controllers.BeginInvocation(seat, BuildView, _publicRevision);
        var intent = binding.Controller.Decide(context with { AvailableActions = availableActions });
        IntentAck? ack = null;
        if (intent is not null)
        {
            ack = SubmitIntent(seat, intent);
        }

        return new ControllerInvocation(seat, intent, ack);
    }

    public void Pause()
    {
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Active)
        {
            throw new InvalidOperationException("Only an active session can be paused.");
        }

        _status = AuthoritySessionStatus.Paused;
        InvalidateActionDraft();
    }

    public void Resume()
    {
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Paused)
        {
            throw new InvalidOperationException("Only a paused session can be resumed.");
        }

        _status = AuthoritySessionStatus.Active;
    }

    public void Close()
    {
        // Faulted is a non-recoverable quarantine terminal (ADR-0028). Closing the host must
        // not relabel it as an ordinary close, even through Dispose().
        if (_status is not (AuthoritySessionStatus.Closed or AuthoritySessionStatus.Faulted))
        {
            _status = AuthoritySessionStatus.Closed;
        }

        InvalidateActionDraft();
    }

    /// <summary>Single intent entry shared by local drivers, controllers, transport and tests.</summary>
    public IntentAck SubmitIntent(PlayerSide seat, IntentEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        EnsureNotClosedForIntent();
        if (string.IsNullOrWhiteSpace(envelope.IntentId))
        {
            return RejectAck(string.Empty, AuthorityRejectCode.MalformedIntent);
        }

        var fingerprint = AuthorityIntentLedger.Fingerprint(envelope);
        switch (_intents.TryResolve(seat, envelope, fingerprint, out var prior))
        {
            case IntentReplayLookup.DuplicateConflict:
                return RejectAck(envelope.IntentId, AuthorityRejectCode.DuplicateConflict);
            case IntentReplayLookup.Replayed:
                return prior! with { Replayed = true };
        }

        var ack = ProcessIntent(seat, envelope);
        if (ack.Accepted)
            SyncRoleWeaponOrdinals();
        Action<AuthoritySession>? replay = null;
        if (ack.Accepted)
        {
            var recordedEnvelope = AuthorityIntentLedger.CloneEnvelope(envelope);
            replay = session =>
            {
                var replayAck = session.SubmitIntent(seat, recordedEnvelope);
                if (!replayAck.Accepted)
                {
                    throw new InvalidOperationException(
                        $"Accepted intent {recordedEnvelope.IntentId} was rejected during draft replay ({replayAck.Reject}).");
                }
            };
        }

        _intents.Record(seat, envelope, ack, replay);
        return ack;
    }

    public PlayerView GetView(ViewerScope viewer)
    {
        EnsureValidViewer(viewer);
        SyncRoleWeaponOrdinals();
        return BuildView(viewer);
    }

    private void SyncRoleWeaponOrdinals()
    {
        var state = _match.State;
        foreach (var (unitId, roleInstance) in _roleInstances)
        {
            var unit = state.Battle.Find(unitId);
            if (unit?.Current?.InstanceId.Ordinal is int ordinal)
                roleInstance.SetCurrentWeaponOrdinal(ordinal);
        }
    }

    public IReadOnlyList<ProjectedEvent> GetEventsAfter(ViewerScope viewer, long afterSequence)
    {
        EnsureValidViewer(viewer);
        if (afterSequence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(afterSequence));
        }

        if (_quarantinedEvents is not null)
        {
            return _quarantinedEvents[viewer].Where(e => e.Sequence > afterSequence).ToArray();
        }

        return _projector.EventsAfter(viewer, afterSequence);
    }

    /// <summary>Exports the viewer's projected history through the same projection filter as live views.</summary>
    public ProjectedReplay ExportProjectedReplay(ViewerScope viewer)
    {
        EnsureValidViewer(viewer);
        return new ProjectedReplay
        {
            ApiVersion = AtbDuelApi.Version,
            Viewer = viewer,
            InitialView = _initialViews[viewer],
            Events = GetEventsAfter(viewer, 0),
            FinalView = BuildView(viewer),
        };
    }

    /// <summary>Deterministic digest of the authoritative internal replay log (diagnostics/host only).</summary>
    public string ExportReplayDigest() => _match.ExportReplay().FinalDigest;

    // ---- Host-level composition/configuration operations --------------------------------

    public ProducerModuleInstance CreateProducer(int unitId, ProducerModuleDefinition definition)
        => _configuration.CreateProducer(unitId, definition);

    public WorkbenchModuleInstance CreateWorkbench(int unitId, WorkbenchModuleDefinition definition)
        => _configuration.CreateWorkbench(unitId, definition);

    public OrderModuleInstance CreateOrder(int unitId, OrderModuleDefinition definition)
        => _configuration.CreateOrder(unitId, definition);

    public AuthorityChangeResult InstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.InstallModule(unitId, moduleId, trigger);

    public AuthorityChangeResult UninstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.UninstallModule(unitId, moduleId, trigger);

    public AuthorityChangeResult EnableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.EnableModule(unitId, moduleId, trigger);

    public AuthorityChangeResult DisableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.DisableModule(unitId, moduleId, trigger);

    public bool AdminKill(int unitId) => _configuration.AdminKill(unitId);

    // ---- Intent processing --------------------------------------------------------------

    private IntentAck ProcessIntent(PlayerSide seat, IntentEnvelope envelope)
    {
        if (!string.Equals(envelope.ApiVersion, AtbDuelApi.Version, StringComparison.Ordinal))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.VersionMismatch);
        }

        if (envelope.PlayerSlot is PlayerSide claimed && claimed != seat)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.NotAuthorized);
        }

        if (!_controllers.IsBound(seat))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SeatNotBound);
        }

        if (_status == AuthoritySessionStatus.Closed)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SessionClosed);
        }

        if (_status == AuthoritySessionStatus.Faulted)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SessionFaulted);
        }

        if (_status == AuthoritySessionStatus.Paused)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SessionPaused);
        }

        if (!Enum.IsDefined(envelope.Kind))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.UnknownIntent);
        }

        if (envelope.ExpectedRevision != _publicRevision)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.StaleRevision);
        }

        return envelope.Kind switch
        {
            IntentKind.BeginBattle => ProcessBeginBattle(envelope),
            IntentKind.AdvanceTick => ProcessAdvanceTick(envelope),
            IntentKind.SubmitPlan => ProcessSubmitPlan(seat, envelope),
            IntentKind.RescheduleTarget => ProcessReschedule(envelope),
            _ => RejectAck(envelope.IntentId, AuthorityRejectCode.UnknownIntent),
        };
    }

    private IntentAck ProcessBeginBattle(IntentEnvelope envelope)
    {
        if (envelope.Plan is not null || envelope.UnitId is not null || envelope.NewTarget is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (!_match.PhaseAllows(KernelPhaseCapability.Configure))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.AlreadyStarted);
        }

        // Configuration is frozen at BeginBattle. Push only orders that are installed and enabled
        // at that moment into the kernel's source registry; no combat-time registration is opened.
        // Validate the whole batch first: RegisterOrderAbility appends an irreversible kernel
        // command, so discovering a bad entry mid-loop would leave orphan registrations on a
        // rejected intent and make every later retry fail on the same stale entry.
        var registrations = new List<(UnitId Unit, int Order)>();
        var seen = new HashSet<(UnitId, int)>();
        foreach (var pair in _domains.ConfirmedDomainsInOrder)
        {
            foreach (var order in pair.Value.Modules
                         .OfType<OrderModuleInstance>()
                         .Where(module => module.Installed && module.Enabled)
                         .OrderBy(module => module.Id.Value))
            {
                if (order.Id.Value <= 0 || !seen.Add((pair.Key, order.Id.Value)))
                {
                    return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
                }

                registrations.Add((pair.Key, order.Id.Value));
            }
        }

        foreach (var registration in registrations.OrderBy(item => item.Unit).ThenBy(item => item.Order))
        {
            if (!_match.RegisterOrderAbility(registration.Unit, registration.Order))
            {
                return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
            }
        }

        if (!_match.BeginBattle())
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
        }

        // D1: the accepted kernel begin is the boundary. This lock is distinct from domain
        // lifecycle freeze: world ticks, production and orders continue; configuration does not.
        foreach (var domain in _domains.ConfirmedDomainsInOrder)
        {
            domain.Value.LockConfiguration();
        }

        OnPublicCommandAccepted();
        return AcceptAck(envelope.IntentId);
    }

    private IntentAck ProcessAdvanceTick(IntentEnvelope envelope)
    {
        if (envelope.Plan is not null || envelope.UnitId is not null || envelope.NewTarget is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.WrongPhase);
        }

        if (_match.State.Battle.PendingUnitId is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.ActionWindowOpen);
        }

        var beforeViews = CaptureViews();
        var beforeEvents = CaptureEvents();
        var beforeRevision = _publicRevision;
        _domains.BeginTransaction();
        var kernelAccepted = false;
        try
        {
            _orderBridge.BeginPreviewSimulation();
            if (!_match.AdvanceTick())
            {
                _domains.AbortTransaction();
                return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
            }

            kernelAccepted = true;
            _domains.CommitTransaction();
            SyncLifecycle();
            OnPublicCommandAccepted();
            return AcceptAck(envelope.IntentId);
        }
        catch
        {
            _domains.AbortTransaction();
            if (kernelAccepted)
            {
                return Quarantine(envelope.IntentId, beforeViews, beforeEvents, beforeRevision);
            }

            throw;
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }
    }

    private IntentAck ProcessSubmitPlan(PlayerSide seat, IntentEnvelope envelope)
    {
        if (envelope.Plan is null || envelope.UnitId is not null || envelope.NewTarget is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.WrongPhase);
        }

        if (_match.State.Battle.PendingUnitId is not UnitId pending)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.NoPendingActor);
        }

        if (_sides[pending] != (KernelSide)(int)seat)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.NotYourTurn);
        }

        if (envelope.Plan.Steps is null
            || envelope.Plan.Steps.Any(s => s is null || string.IsNullOrWhiteSpace(s.ActionId)))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        var steps = envelope.Plan.Steps
            .Select(s => new PlanStep(
                s.ActionId,
                s.TargetUnitId is int target ? new UnitId(target) : null,
                s.OptionId,
                s.OptionVersion,
                s.SkillInstanceId,
                s.SkillOrderInstanceId,
                s.TargetPositionId))
            .ToArray();
        var beforeViews = CaptureViews();
        var beforeEvents = CaptureEvents();
        var beforeRevision = _publicRevision;
        _domains.BeginTransaction();
        var kernelAccepted = false;
        PlanSubmission submission;
        try
        {
            _orderBridge.BeginPreviewSimulation();
            submission = _match.SubmitPlan(new KernelPlan(steps));
            if (!submission.Accepted)
            {
                _domains.AbortTransaction();
            }
            else
            {
                kernelAccepted = true;
                _domains.CommitTransaction();
                SyncLifecycle();
                OnPublicCommandAccepted();
                return AcceptAck(envelope.IntentId);
            }
        }
        catch
        {
            _domains.AbortTransaction();
            if (kernelAccepted)
            {
                return Quarantine(envelope.IntentId, beforeViews, beforeEvents, beforeRevision);
            }

            throw;
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }

        var reject = submission.Reject;
        ContractActionReject? actionReject = reject is null
            ? null
            : new ContractActionReject
            {
                Code = (ActionRejectCode)(int)reject.Code,
                StepIndex = reject.StepIndex,
                TargetUnitId = reject.Target?.Value,
            };
        return new IntentAck
        {
            IntentId = envelope.IntentId,
            Accepted = false,
            Reject = AuthorityRejectCode.KernelRejected,
            ActionReject = actionReject,
            Revision = _publicRevision,
            Replayed = false,
        };
    }

    private IntentAck ProcessReschedule(IntentEnvelope envelope)
    {
        if (envelope.Plan is not null
            || envelope.UnitId is not int unitId
            || envelope.NewTarget is not int newTarget)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.WrongPhase);
        }

        if (!_match.TryRescheduleTarget(new UnitId(unitId), newTarget))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
        }

        OnPublicCommandAccepted();
        return AcceptAck(envelope.IntentId);
    }

    private void OnPublicCommandAccepted()
    {
        InvalidateActionDraft();
        _publicRevision++;
        ProjectNewEvents();
        if (_domains.IsWorldFaulted)
        {
            // CommitFaulted is a non-recoverable quarantine terminal (ADR-0026). It must win
            // over the ordinary Active/Completed projection derived from the kernel phase.
            _status = AuthoritySessionStatus.Faulted;
            InvalidateActionDraft();
            return;
        }
        UpdateStatusFromKernel();
    }

    private IReadOnlyDictionary<ViewerScope, PlayerView> CaptureViews()
        => new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = BuildView(ViewerScope.Player0),
            [ViewerScope.Player1] = BuildView(ViewerScope.Player1),
            [ViewerScope.Spectator] = BuildView(ViewerScope.Spectator),
        };

    private IReadOnlyDictionary<ViewerScope, ProjectedEvent[]> CaptureEvents()
        => new Dictionary<ViewerScope, ProjectedEvent[]>
        {
            [ViewerScope.Player0] = _projector.EventsAfter(ViewerScope.Player0, 0).ToArray(),
            [ViewerScope.Player1] = _projector.EventsAfter(ViewerScope.Player1, 0).ToArray(),
            [ViewerScope.Spectator] = _projector.EventsAfter(ViewerScope.Spectator, 0).ToArray(),
        };

    /// <summary>
    /// A failure after the kernel accepted a cross-domain command is an unprovable partial
    /// commit. Quarantine the live session and keep serving the last complete public projection
    /// (with only the terminal Faulted status changed); never expose half-adopted domains.
    /// </summary>
    private IntentAck Quarantine(
        string intentId,
        IReadOnlyDictionary<ViewerScope, PlayerView> beforeViews,
        IReadOnlyDictionary<ViewerScope, ProjectedEvent[]> beforeEvents,
        long beforeRevision)
    {
        _quarantinedViews = new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = beforeViews[ViewerScope.Player0] with { Status = AuthoritySessionStatus.Faulted },
            [ViewerScope.Player1] = beforeViews[ViewerScope.Player1] with { Status = AuthoritySessionStatus.Faulted },
            [ViewerScope.Spectator] = beforeViews[ViewerScope.Spectator] with { Status = AuthoritySessionStatus.Faulted },
        };
        _quarantinedEvents = beforeEvents;
        _publicRevision = beforeRevision;
        _status = AuthoritySessionStatus.Faulted;
        InvalidateActionDraft();
        return RejectAck(intentId, AuthorityRejectCode.SessionFaulted);
    }

    private static void RequireAssemblyReplay(AuthorityChangeResult result)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException(
                $"Accepted assembly change was rejected during draft replay ({result.RejectCode}).");
        }
    }

    private void ProjectNewEvents()
    {
        var entries = _match.Events.Skip(_projectedEventCursor).ToArray();
        _projectedEventCursor = _match.Events.Count;
        _projector.RecordState(_match.State);
        _projector.Project(entries, _publicRevision);
    }

    private void UpdateStatusFromKernel()
    {
        // Session status is derived from phase capabilities, not phase names: a terminal phase
        // completes an active or paused session; entering a combat phase activates a setup session.
        if (_match.PhaseAllows(KernelPhaseCapability.Terminal))
        {
            if (_status is AuthoritySessionStatus.Active or AuthoritySessionStatus.Paused)
            {
                _status = AuthoritySessionStatus.Completed;
            }

            return;
        }

        if (_status == AuthoritySessionStatus.Setup && _match.PhaseAllows(KernelPhaseCapability.Combat))
        {
            _status = AuthoritySessionStatus.Active;
        }
    }

    private IntentAck AcceptAck(string intentId)
        => new()
        {
            IntentId = intentId,
            Accepted = true,
            Reject = null,
            ActionReject = null,
            Revision = _publicRevision,
            Replayed = false,
        };

    private IntentAck RejectAck(string intentId, AuthorityRejectCode code)
        => new()
        {
            IntentId = intentId,
            Accepted = false,
            Reject = code,
            ActionReject = null,
            Revision = _publicRevision,
            Replayed = false,
        };

    // ---- Projection ----------------------------------------------------------------------

    private PlayerView BuildView(ViewerScope viewer)
        => AuthorityViewBuilder.BuildView(new AuthorityViewState(
            _setup,
            _match,
            _sides,
            _projector,
            _domains.ActiveDomains,
            _roleInstances,
            _skillInstances,
            _publicRevision,
            _status,
            _quarantinedViews), viewer);

    private ProjectedOrderSkill? ResolveProjectedOrderSkill(CharacterDomain domain, ModuleInstanceId moduleId)
        => AuthoritySkillCatalog.FindProjectedOrderSkill(_setup.Skills, _skillInstances, domain, moduleId);

    private void SyncLifecycle()
        => _domains.SyncLifecycle(
            _match.State,
            _match.Events.Skip(_projectedEventCursor).ToArray(),
            _match.IsDead);

    private void OnKernelTickEnded(MatchState state, int worldTick, int? causeEventId)
        => _domains.OnKernelTickEnded(state, causeEventId, _match.IsDead);

    private static ViewerScope SeatViewer(PlayerSide seat)
        => seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private static void EnsureValidViewer(ViewerScope viewer)
    {
        if (!Enum.IsDefined(viewer))
        {
            throw new ArgumentOutOfRangeException(nameof(viewer));
        }
    }

    private void EnsureNotClosed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_status is AuthoritySessionStatus.Closed or AuthoritySessionStatus.Faulted)
        {
            throw new InvalidOperationException(
                _status == AuthoritySessionStatus.Faulted
                    ? "Authority session is faulted and quarantined; start a new duel."
                    : "Authority session is closed.");
        }
    }

    private void EnsureNotClosedForIntent() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Close();
        _disposed = true;
        _previewForks.Dispose();
        _domains.Dispose();
    }

    private sealed class TickBridge(AuthoritySession owner) : ITickEndObserver
    {
        public void OnTickEnded(MatchState state, int worldTick, int? causeEventId)
            => owner.OnKernelTickEnded(state, worldTick, causeEventId);
    }
}

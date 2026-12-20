using AtbDuel.Characters;
using AtbDuel.Contracts;
using ActionRejectCode = AtbDuel.Contracts.ActionRejectCode;
using AtbDuel.Kernel;
using AtbDuel.Transport;
using ContractActionReject = AtbDuel.Contracts.ActionReject;
using DomainReadiness = AtbDuel.Characters.OrderActionReadiness;
using KernelReadiness = AtbDuel.Kernel.OrderActionReadiness;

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
/// Authoritative match runtime (R4.1–R4.6): composes the pure deterministic kernel with
/// character domains/embedded backends, owns controller bindings, intent validation and
/// ordering, public revision/optimistic concurrency, pause/resume/close lifecycle, the single
/// projection filter and the transport gateway. Every state-changing game operation is an
/// intent; rejected intents and duplicates never mutate state, revision or event streams.
/// </summary>
public sealed partial class AuthoritySession : IDisposable
{
    private readonly AuthoritySetup _setup;
    private readonly KernelMatch _match;
    private readonly Dictionary<UnitId, CharacterDomain> _domains;
    private Dictionary<UnitId, CharacterDomain>? _stagedDomains;
    private readonly Dictionary<UnitId, KernelSide> _sides;
    private readonly Dictionary<UnitId, (string? Id, string? Name)> _roleIdentities;
    private readonly AuthorityProjector _projector;
    private readonly OrderBridge _orderBridge;
    private readonly TickBridge _tickBridge;
    private readonly Dictionary<PlayerSide, ControllerBinding> _controllers = new();
    private readonly List<ControllerPeekRecord> _peekAudit = [];
    private readonly Dictionary<string, IntentAck> _processedIntents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _intentFingerprints = new(StringComparer.Ordinal);
    private readonly Dictionary<ViewerScope, PlayerView> _initialViews;
    private readonly List<Action<AuthoritySession>> _history = [];
    private int _projectedEventCursor;
    private int _globalTick;
    private int _stagedGlobalTick;
    private long _publicRevision;
    private long _peekAuditSequence;
    private AuthoritySessionStatus _status = AuthoritySessionStatus.Setup;
    private bool _disposed;

    private AuthoritySession(AuthoritySetup setup)
    {
        _setup = setup;
        _orderBridge = new OrderBridge(this, setup.OrderSchedulerBudget, setup.Skills);
        _tickBridge = new TickBridge(this);
        _domains = [];
        _sides = [];
        _roleIdentities = [];
        var weaponIds = new Dictionary<UnitId, IReadOnlyDictionary<int, string>>();
        var seeds = new List<UnitSeed>();

        foreach (var unit in setup.Units.OrderBy(u => u.UnitId))
        {
            var id = new UnitId(unit.UnitId);
            var kernelSide = (KernelSide)(int)unit.Side;
            _sides[id] = kernelSide;
            _roleIdentities[id] = (unit.RoleId, unit.RoleName);
            _domains[id] = CharacterDomain.Create(unit.Domain, unit.BackendFactory, unit.LifecycleFactory?.Invoke());
            var map = new Dictionary<int, string>();
            var current = ToWeaponProfile(unit.CurrentWeapon);
            var reserve = ToWeaponProfile(unit.ReserveWeapon);
            if (current is not null)
            {
                map[1] = current.Id;
            }

            if (reserve is not null)
            {
                map[2] = reserve.Id;
            }

            weaponIds[id] = map;
            seeds.Add(UnitSeed.Battle(
                unit.UnitId,
                kernelSide,
                unit.Cell,
                unit.BaseTick,
                unit.MaxHp,
                unit.Hp,
                currentWeapon: current,
                reserveWeapon: reserve));
        }

        _match = KernelMatch.Create(
            setup.Seed,
            seeds,
            skills: BuildKernelSkills(setup.Skills),
            orderActions: _orderBridge,
            tickEndObserver: _tickBridge,
            cellsPerSide: setup.CellsPerSide);
        _projector = new AuthorityProjector(_sides, weaponIds);
        _projector.RecordState(_match.State);
        _initialViews = new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = BuildView(ViewerScope.Player0),
            [ViewerScope.Player1] = BuildView(ViewerScope.Player1),
            [ViewerScope.Spectator] = BuildView(ViewerScope.Spectator),
        };
    }

    /// <summary>
    /// The content skill catalog has one neutral description per skill. Orders bind a skill by
    /// id, while the kernel's active-weapon action resolves the same definition by the current
    /// weapon's category. Both views are derived from <see cref="AuthoritySetup.Skills"/>; no
    /// second catalog, ability values or execution rule lives in the Authority.
    /// </summary>
    private static IReadOnlyDictionary<string, SkillProfile> BuildKernelSkills(
        IReadOnlyDictionary<string, SkillDefinition> skills)
    {
        var byCategory = new Dictionary<string, SkillProfile>(StringComparer.Ordinal);
        foreach (var entry in skills.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var skill = entry.Value;
            ArgumentNullException.ThrowIfNull(skill, nameof(skills));
            if (string.IsNullOrWhiteSpace(skill.Category))
            {
                throw new ArgumentException($"Skill '{skill.Id}' has no weapon category.", nameof(skills));
            }

            var profile = new SkillProfile(
                CategoryId: skill.Category,
                TargetSide: skill.TargetSide switch
                {
                    SkillTargetSide.Enemy => TargetSide.Enemy,
                    SkillTargetSide.Ally => TargetSide.Ally,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), skill.TargetSide, "Unknown skill target side."),
                },
                Range: skill.Range,
                TargetMode: skill.TargetMode switch
                {
                    WeaponTargetMode.Single => TargetMode.Single,
                    WeaponTargetMode.Group => TargetMode.Group,
                    WeaponTargetMode.Random => TargetMode.Random,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), skill.TargetMode, "Unknown skill target mode."),
                },
                EffectKind: skill.Effect switch
                {
                    SkillEffect.Damage => EffectKind.Damage,
                    SkillEffect.Heal => EffectKind.Heal,
                    _ => throw new ArgumentOutOfRangeException(nameof(skills), skill.Effect, "Unknown skill effect."),
                },
                Value: skill.Value,
                MaxTargets: skill.MaxTargets,
                AllowSelf: skill.AllowSelf,
                SourceSkillId: skill.Id,
                DisplayName: skill.Name);

            if (!byCategory.TryAdd(skill.Category, profile))
            {
                throw new ArgumentException(
                    $"More than one skill is bound to weapon category '{skill.Category}'.",
                    nameof(skills));
            }
        }

        return byCategory;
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

            ArgumentNullException.ThrowIfNull(unit.Domain);
            ArgumentNullException.ThrowIfNull(unit.BackendFactory);
        }

        return new AuthoritySession(setup);
    }

    /// <summary>Public revision: advances only on publicly observable authoritative transitions.</summary>
    public long Revision => _publicRevision;

    public AuthoritySessionStatus Status => _status;

    public IReadOnlyList<ControllerPeekRecord> PeekAudit => _peekAudit.ToArray();

    public AuthoritySession BindController(PlayerSide seat, IPlayerController controller, bool allowPeek = false)
    {
        ArgumentNullException.ThrowIfNull(controller);
        EnsureNotClosed();
        if (_controllers.ContainsKey(seat))
        {
            throw new InvalidOperationException($"Seat {seat} already has a bound controller.");
        }

        _controllers[seat] = new ControllerBinding(seat, controller, allowPeek);
        return this;
    }

    public ControllerBinding? GetControllerBinding(PlayerSide seat)
        => _controllers.TryGetValue(seat, out var binding) ? binding : null;

    /// <summary>
    /// Replaces the controller bound to one seat before play starts. A compiled preparation
    /// session defaults both seats to external human control; an embedding host may install a
    /// deterministic opponent controller before submitting BeginBattle without changing drafts
    /// or the prepared roster. Rebinding is rejected once the session leaves Setup.
    /// </summary>
    public AuthoritySession RebindController(PlayerSide seat, IPlayerController controller, bool allowPeek = false)
    {
        ArgumentNullException.ThrowIfNull(controller);
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Setup)
        {
            throw new InvalidOperationException("Controllers can only be rebound while the session is in Setup.");
        }

        _controllers[seat] = new ControllerBinding(seat, controller, allowPeek);
        return this;
    }

    /// <summary>Invokes the bound controller with its legal projection (and audited peek if explicitly allowed).</summary>
    public ControllerInvocation InvokeController(PlayerSide seat)
    {
        EnsureNotClosed();
        if (!_controllers.TryGetValue(seat, out var binding))
        {
            throw new InvalidOperationException($"No controller bound for seat {seat}.");
        }

        var projection = BuildView(SeatViewer(seat));
        PlayerView? peek = null;
        long auditSequence = 0;
        if (binding.AllowPeek)
        {
            var opponent = seat == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
            peek = BuildView(SeatViewer(opponent));
            auditSequence = ++_peekAuditSequence;
            _peekAudit.Add(new ControllerPeekRecord(auditSequence, seat, binding.Controller.ControllerId, _publicRevision));
        }

        var context = new ControllerDecisionContext(seat, projection, peek, auditSequence);
        var intent = binding.Controller.Decide(context);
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
        if (_status != AuthoritySessionStatus.Closed)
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

        var fingerprint = Fingerprint(envelope);
        if (_processedIntents.TryGetValue(envelope.IntentId, out var prior))
        {
            if (!_intentFingerprints.TryGetValue(envelope.IntentId, out var oldFingerprint)
                || !string.Equals(oldFingerprint, fingerprint, StringComparison.Ordinal))
            {
                return RejectAck(envelope.IntentId, AuthorityRejectCode.DuplicateConflict);
            }

            return prior with { Replayed = true };
        }

        var ack = ProcessIntent(seat, envelope);
        _processedIntents[envelope.IntentId] = ack;
        _intentFingerprints[envelope.IntentId] = fingerprint;
        if (ack.Accepted)
        {
            var recordedEnvelope = CloneEnvelope(envelope);
            _history.Add(session =>
            {
                var replay = session.SubmitIntent(seat, recordedEnvelope);
                if (!replay.Accepted)
                {
                    throw new InvalidOperationException(
                        $"Accepted intent {recordedEnvelope.IntentId} was rejected during draft replay ({replay.Reject}).");
                }
            });
        }

        return ack;
    }

    public PlayerView GetView(ViewerScope viewer)
    {
        EnsureValidViewer(viewer);
        return BuildView(viewer);
    }

    public IReadOnlyList<ProjectedEvent> GetEventsAfter(ViewerScope viewer, long afterSequence)
    {
        EnsureValidViewer(viewer);
        if (afterSequence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(afterSequence));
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
            Events = _projector.EventsAfter(viewer, 0),
            FinalView = BuildView(viewer),
        };
    }

    /// <summary>Deterministic digest of the authoritative internal replay log (diagnostics/host only).</summary>
    public string ExportReplayDigest() => _match.ExportReplay().FinalDigest;

    // ---- Host-level composition/configuration operations --------------------------------

    public ProducerModuleInstance CreateProducer(int unitId, ProducerModuleDefinition definition)
    {
        var module = CreateModule(unitId, domain => domain.CreateProducer(definition));
        _history.Add(session => { session.CreateProducer(unitId, definition); });
        InvalidateActionDraft();
        return module;
    }

    public WorkbenchModuleInstance CreateWorkbench(int unitId, WorkbenchModuleDefinition definition)
    {
        var module = CreateModule(unitId, domain => domain.CreateWorkbench(definition));
        _history.Add(session => { session.CreateWorkbench(unitId, definition); });
        InvalidateActionDraft();
        return module;
    }

    public OrderModuleInstance CreateOrder(int unitId, OrderModuleDefinition definition)
    {
        var module = CreateModule(unitId, domain => domain.CreateOrder(definition));
        _history.Add(session => { session.CreateOrder(unitId, definition); });
        InvalidateActionDraft();
        return module;
    }

    public AuthorityChangeResult InstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
    {
        var result = ApplyAssemblyChange(unitId, trigger, d => d.Install(new ModuleInstanceId(moduleId)));
        if (result.Accepted)
        {
            _history.Add(session => RequireAssemblyReplay(session.InstallModule(unitId, moduleId, trigger)));
            InvalidateActionDraft();
        }

        return result;
    }

    public AuthorityChangeResult UninstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
    {
        var result = ApplyAssemblyChange(unitId, trigger, d => d.Uninstall(new ModuleInstanceId(moduleId)));
        if (result.Accepted)
        {
            _history.Add(session => RequireAssemblyReplay(session.UninstallModule(unitId, moduleId, trigger)));
            InvalidateActionDraft();
        }

        return result;
    }

    public AuthorityChangeResult EnableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
    {
        var result = ApplyAssemblyChange(unitId, trigger, d => d.Enable(new ModuleInstanceId(moduleId)));
        if (result.Accepted)
        {
            _history.Add(session => RequireAssemblyReplay(session.EnableModule(unitId, moduleId, trigger)));
            InvalidateActionDraft();
        }

        return result;
    }

    public AuthorityChangeResult DisableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
    {
        var result = ApplyAssemblyChange(unitId, trigger, d => d.Disable(new ModuleInstanceId(moduleId)));
        if (result.Accepted)
        {
            _history.Add(session => RequireAssemblyReplay(session.DisableModule(unitId, moduleId, trigger)));
            InvalidateActionDraft();
        }

        return result;
    }

    /// <summary>Admin/test-only kill path; still goes through an authoritative kernel command and projection.</summary>
    public bool AdminKill(int unitId)
    {
        if (_status is AuthoritySessionStatus.Closed or AuthoritySessionStatus.Paused)
        {
            return false;
        }

        if (!_match.Kill(new UnitId(unitId)))
        {
            return false;
        }

        SyncLifecycle();
        OnPublicCommandAccepted();
        _history.Add(session =>
        {
            if (!session.AdminKill(unitId))
            {
                throw new InvalidOperationException($"Accepted AdminKill({unitId}) was rejected during draft replay.");
            }
        });
        return true;
    }

    private T CreateModule<T>(int unitId, Func<CharacterDomain, T> create)
    {
        EnsureNotClosed();
        if (_status == AuthoritySessionStatus.Paused)
        {
            throw new InvalidOperationException("Session is paused; module creation is not allowed.");
        }

        var domain = DomainOf(unitId);
        if (domain.IsFrozen)
        {
            throw new InvalidOperationException("Character domain is frozen.");
        }

        return create(domain);
    }

    private AuthorityChangeResult ApplyAssemblyChange(
        int unitId,
        AuthorityAssemblyTrigger trigger,
        Func<CharacterDomain, AssemblyChangeResult> change)
    {
        var domain = DomainOf(unitId);
        if (_status == AuthoritySessionStatus.Closed)
        {
            return new AuthorityChangeResult(false, nameof(AuthoritySessionStatus.Closed), domain.AssemblyVersion, _publicRevision);
        }

        if (_status == AuthoritySessionStatus.Paused)
        {
            return new AuthorityChangeResult(false, nameof(AuthoritySessionStatus.Paused), domain.AssemblyVersion, _publicRevision);
        }

        var result = change(domain);
        if (!result.Accepted)
        {
            return new AuthorityChangeResult(false, result.Reject?.ToString(), result.AssemblyVersion, _publicRevision);
        }

        if (!_match.CommitAssemblyChange(new UnitId(unitId), MapTrigger(trigger)))
        {
            throw new InvalidOperationException($"Kernel assembly commit rejected for unit {unitId}.");
        }

        // Hidden/default-private configuration change: no public revision increment, no public events.
        ProjectNewEvents();
        return new AuthorityChangeResult(true, null, result.AssemblyVersion, _publicRevision);
    }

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

        if (!_controllers.ContainsKey(seat))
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

        if (_match.State.Battle.Phase != KernelPhase.Setup)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.AlreadyStarted);
        }

        // Configuration is frozen at BeginBattle. Push only orders that are installed and enabled
        // at that moment into the kernel's source registry; no combat-time registration is opened.
        foreach (var pair in _domains.OrderBy(item => item.Key.Value))
        {
            foreach (var order in pair.Value.Modules
                         .OfType<OrderModuleInstance>()
                         .Where(module => module.Installed && module.Enabled)
                         .OrderBy(module => module.Id.Value))
            {
                if (!_match.RegisterOrderAbility(pair.Key, order.Id.Value))
                {
                    return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
                }
            }
        }

        if (!_match.BeginBattle())
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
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

        BeginDomainTransaction();
        try
        {
            if (!_match.AdvanceTick())
            {
                AbortDomainTransaction();
                return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
            }

            CommitDomainTransaction();
        }
        catch
        {
            AbortDomainTransaction();
            throw;
        }

        SyncLifecycle();
        OnPublicCommandAccepted();
        return AcceptAck(envelope.IntentId);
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
                s.OptionVersion))
            .ToArray();
        BeginDomainTransaction();
        PlanSubmission submission;
        try
        {
            submission = _match.SubmitPlan(new KernelPlan(steps));
            if (!submission.Accepted)
            {
                AbortDomainTransaction();
            }
            else
            {
                CommitDomainTransaction();
            }
        }
        catch
        {
            AbortDomainTransaction();
            throw;
        }

        if (!submission.Accepted)
        {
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

        SyncLifecycle();
        OnPublicCommandAccepted();
        return AcceptAck(envelope.IntentId);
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
        if (_domains.Values.Any(domain => domain.IsWorldFaulted))
        {
            // CommitFaulted is a non-recoverable quarantine terminal (ADR-0026). It must win
            // over the ordinary Active/Completed projection derived from the kernel phase.
            _status = AuthoritySessionStatus.Faulted;
            InvalidateActionDraft();
            return;
        }
        UpdateStatusFromKernel();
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
        if (_match.State.Battle.Phase == KernelPhase.GameOver)
        {
            if (_status is AuthoritySessionStatus.Active or AuthoritySessionStatus.Paused)
            {
                _status = AuthoritySessionStatus.Completed;
            }

            return;
        }

        if (_status == AuthoritySessionStatus.Setup && _match.State.Battle.Phase == KernelPhase.Battle)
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

    private static string Fingerprint(IntentEnvelope envelope)
    {
        var steps = envelope.Plan is null || envelope.Plan.Steps is null
            ? "-"
            : string.Join(
                ";",
                envelope.Plan.Steps.Select(s => s is null
                    ? "<null>"
                    : $"{s.ActionId},{s.TargetUnitId?.ToString() ?? "-"},{s.OptionId?.ToString() ?? "-"},{s.OptionVersion ?? "-"}"));
        return string.Join(
            "|",
            envelope.ApiVersion,
            envelope.Kind,
            envelope.ExpectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            envelope.PlayerSlot?.ToString() ?? "-",
            envelope.UnitId?.ToString() ?? "-",
            envelope.NewTarget?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            steps);
    }

    // ---- Projection ----------------------------------------------------------------------

    private PlayerView BuildView(ViewerScope viewer)
    {
        var side = viewer switch
        {
            ViewerScope.Player0 => KernelSide.Player0,
            ViewerScope.Player1 => KernelSide.Player1,
            _ => (KernelSide?)null,
        };

        IReadOnlyList<OwnerUnitProjection>? own = null;
        if (side is KernelSide ownSide)
        {
            own = _domains
                .Where(p => _sides[p.Key] == ownSide)
                .OrderBy(p => p.Key)
                .Select(p => BuildOwnerUnit(p.Key, p.Value))
                .ToArray();
        }

        return new PlayerView
        {
            ApiVersion = AtbDuelApi.Version,
            Viewer = viewer,
            Status = _status,
            Battle = BuildSnapshot(),
            LastEventSequence = _projector.LastSequence(viewer),
            OwnUnits = own,
        };
    }

    private MatchSnapshot BuildSnapshot()
    {
        var battle = _match.State.Battle;
        return new MatchSnapshot
        {
            ApiVersion = AtbDuelApi.Version,
            Revision = _publicRevision,
            Phase = (MatchPhase)(int)battle.Phase,
            Outcome = (MatchOutcome)(int)battle.Outcome,
            Round = battle.Round,
            WorldTick = battle.WorldTick,
            StopTick = battle.StopTick,
            Horizon = _match.ComputeHorizon(),
            PendingUnitId = battle.PendingUnitId?.Value,
            Units = battle.Units
                .OrderBy(u => u.Id)
                .Select(u => new UnitSnapshot
                {
                    UnitId = u.Id.Value,
                    Side = (PlayerSide)(int)u.Side,
                    Cell = u.Cell,
                    Hp = u.Hp,
                    MaxHp = u.MaxHp,
                    Dead = u.Dead,
                    Acted = u.Acted,
                    Progress = u.Progress,
                    TickTarget = u.TickTarget,
                    RoleId = _roleIdentities.TryGetValue(u.Id, out var role) ? role.Id : null,
                    RoleName = _roleIdentities.TryGetValue(u.Id, out var namedRole) ? namedRole.Name : null,
                    CurrentWeaponId = u.Current?.Profile.Id,
                    HasHiddenReserve = u.Reserve is { Revealed: false },
                    RevealedWeaponIds = _projector.RevealedWeaponIds(u.Id),
                })
                .ToArray(),
        };
    }

    private OwnerUnitProjection BuildOwnerUnit(UnitId unitId, CharacterDomain domain)
    {
        var resource = domain.CaptureResource();
        var modules = domain.Modules
            .OrderBy(m => m.Id.Value)
            .Select(BuildModuleProjection)
            .ToArray();
        var readouts = domain.Readouts
            .OrderBy(r => r.ModuleId.Value)
            .Select(r => new ReadoutProjection
            {
                ModuleId = r.ModuleId.Value,
                Token = r.Stamp.Token,
                Feasible = r.Feasible,
                ErrorCode = r.ErrorCode,
                PlannerCost = r.PlannerCost,
                TotalJars = r.TotalJars,
                ExpectedResource = r.ExpectedResource is { } expected
                    ? new ProjectedExpectedResource(
                        expected.CurrentBackendVersion,
                        expected.JarCount,
                        expected.JarCapacity,
                        expected.LiquidStocks
                            .Select(s => new ProjectedLiquidStock((int)s.Liquid, s.Count, s.AvailableCount))
                            .ToArray(),
                        expected.LiquidConsumed,
                        expected.LiquidRecovered,
                        expected.LiquidTransferred,
                        expected.SessionRevision)
                    : null,
                Skill = ResolveProjectedOrderSkill(domain, r.ModuleId),
            })
            .ToArray();
        var unit = _match.State.Battle.Find(unitId);
        var definition = _setup.Units.FirstOrDefault(item => item.UnitId == unitId.Value);
        var weaponDefinitions = _setup.Units
            .SelectMany(item => new[] { item.CurrentWeapon, item.ReserveWeapon })
            .Where(weapon => weapon is not null)
            .GroupBy(weapon => weapon!.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First()!, StringComparer.Ordinal);
        ProjectedWeapon? currentWeapon = null;
        ProjectedWeapon? reserveWeapon = null;
        if (unit?.Current?.Profile.Id is { } currentId)
        {
            currentWeapon = BuildProjectedWeapon(
                currentId,
                weaponDefinitions.TryGetValue(currentId, out var currentDefinition) ? currentDefinition : null);
        }
        if (unit?.Reserve?.Profile.Id is { } reserveId)
        {
            reserveWeapon = BuildProjectedWeapon(
                reserveId,
                weaponDefinitions.TryGetValue(reserveId, out var reserveDefinition) ? reserveDefinition : null);
        }
        return new OwnerUnitProjection
        {
            UnitId = unitId.Value,
            Domain = new OwnerDomainProjection
            {
                DomainId = domain.Id.Value,
                AssemblyVersion = domain.AssemblyVersion,
                LastWorldTick = domain.LastWorldTick,
                Frozen = domain.IsFrozen,
                FrozenReason = domain.FrozenReason,
                BackendVersion = resource.BackendVersion,
                JarCount = resource.JarCount,
                JarCapacity = resource.JarCapacity,
                LiquidCapacity = resource.LiquidCapacity,
                Modules = modules,
                Readouts = readouts,
                World = BuildWorldDetails(domain.CaptureResourceDetails()),
                StateFacts = BuildOwnerStateFacts(unitId.Value),
                RegisteredSlots = BuildOwnerRegisteredSlots(unitId.Value),
            },
            CurrentWeaponId = unit?.Current?.Profile.Id,
            ReserveWeaponId = unit?.Reserve?.Profile.Id,
            CurrentWeapon = currentWeapon,
            ReserveWeapon = reserveWeapon,
        };
    }

    private static bool IsOwnerSubject(string subject, int unitId)
    {
        var root = "unit:" + unitId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return string.Equals(subject, root, StringComparison.Ordinal)
            || subject.StartsWith(root + "/", StringComparison.Ordinal);
    }

    private IReadOnlyList<ProjectedStateFact> BuildOwnerStateFacts(int unitId)
    {
        return _match.State.Facts.Export()
            .Where(entry => IsOwnerSubject(entry.Subject, unitId))
            .Select(entry => new ProjectedStateFact
            {
                Subject = entry.Subject,
                Kind = entry.Kind switch
                {
                    StateFactKind.Exists => ProjectedStateFactKind.Exists,
                    StateFactKind.Frozen => ProjectedStateFactKind.Frozen,
                    StateFactKind.Dead => ProjectedStateFactKind.Dead,
                    StateFactKind.Lost => ProjectedStateFactKind.Lost,
                    _ => throw new InvalidOperationException("Unknown state fact kind."),
                },
                Value = entry.Value,
                Source = entry.Source,
                Reason = entry.Reason,
                Revision = checked((int)entry.Revision),
                Tick = entry.RegisteredTick,
                Visibility = entry.Visibility == StateFactVisibility.Public
                    ? ProjectedStateFactVisibility.Public
                    : ProjectedStateFactVisibility.OwnerPrivate,
            })
            .ToArray();
    }

    private IReadOnlyList<ProjectedRegisteredSlot> BuildOwnerRegisteredSlots(int unitId)
    {
        return _match.State.Registry.Records
            .Where(record => IsOwnerSubject(record.Subject, unitId))
            .Select(record => new ProjectedRegisteredSlot
            {
                Subject = record.Subject,
                Kind = record.Kind switch
                {
                    RegistryRecordKind.Entity => ProjectedRegistryRecordKind.Entity,
                    RegistryRecordKind.ActionSlot => ProjectedRegistryRecordKind.ActionSlot,
                    RegistryRecordKind.AbilitySource => ProjectedRegistryRecordKind.AbilitySource,
                    _ => throw new InvalidOperationException("Unknown registry record kind."),
                },
                OwnerSubject = record.OwnerSubject,
                SourceId = record.SourceId,
                Tick = record.RegisteredTick,
                Visibility = record.Visibility == StateFactVisibility.Public
                    ? ProjectedStateFactVisibility.Public
                    : ProjectedStateFactVisibility.OwnerPrivate,
                ActionSlot = record.LockSlot?.ToString(),
                SourceKind = record.AbilityKind switch
                {
                    null => null,
                    AbilitySourceKind.WeaponSkill => ProjectedAbilitySourceKind.WeaponSkill,
                    AbilitySourceKind.OrderSkill => ProjectedAbilitySourceKind.OrderSkill,
                    _ => throw new InvalidOperationException("Unknown ability source kind."),
                },
                WeaponOrdinal = record.WeaponInstance?.Ordinal,
                OrderId = record.OrderId,
            })
            .ToArray();
    }

    private static ModuleProjection BuildModuleProjection(ModuleInstance module)
    {
        var projected = new ModuleProjection
        {
            ModuleId = module.Id.Value,
            DefinitionId = module.DefinitionId,
            Kind = module.Kind switch
            {
                ModuleKind.Producer => ProjectedModuleKind.Producer,
                ModuleKind.Workbench => ProjectedModuleKind.Workbench,
                ModuleKind.Order => ProjectedModuleKind.Order,
                _ => throw new InvalidOperationException("Unknown module kind: " + module.Kind),
            },
            Installed = module.Installed,
            Enabled = module.Enabled,
        };
        switch (module)
        {
            case ProducerModuleInstance producer:
                projected = projected with
                {
                    Producer = new ProjectedProducerParameters
                    {
                        IntervalTicks = producer.Definition.IntervalTicks,
                        OutputKind = (int)producer.Definition.OutputKind,
                        AmountPerCycle = producer.Definition.AmountPerCycle,
                        BufferCapacity = producer.Definition.BufferCapacity,
                        Shape = producer.Definition.Shape?.Value,
                        Liquid = (int)producer.Definition.Liquid,
                        ElapsedTicks = producer.ElapsedTicks,
                        Buffered = producer.Buffered,
                    },
                };
                break;
            case WorkbenchModuleInstance workbench:
                projected = projected with
                {
                    Workbench = new ProjectedWorkbenchParameters
                    {
                        Slot = (int)workbench.Definition.Slot,
                        JarCapacity = workbench.Definition.JarCapacity,
                        LiquidCapacity = workbench.Definition.LiquidCapacity,
                        StoredLiquidType = (int)workbench.Definition.StoredLiquidType,
                        StoredLiquidCount = workbench.Definition.StoredLiquidCount,
                        MainShapes = workbench.Definition.MainShapes.Select(shape => shape.Value).ToArray(),
                        ExtraShapes = workbench.Definition.ExtraShapes.Select(shape => shape.Value).ToArray(),
                        AcceptedLiquids = workbench.Definition.AcceptedLiquids.Select(liquid => (int)liquid).ToArray(),
                        BackendHandle = workbench.Handle?.Value.ToString("N"),
                    },
                };
                break;
            case OrderModuleInstance order:
                projected = projected with
                {
                    Order = new ProjectedOrderParameters
                    {
                        Type = (int)order.Definition.Type,
                        Difficulty = order.Definition.Difficulty,
                        SkillId = order.Definition.SkillId,
                        Requirements = order.Definition.Requirements.Select(requirement => new ProjectedOrderRequirement(
                            requirement.Shape.Value,
                            (int)requirement.Liquid,
                            requirement.Count)).ToArray(),
                    },
                };
                break;
        }
        return projected;
    }

    private static ProjectedResourceWorldDetails? BuildWorldDetails(ResourceWorldDetailsView? details)
    {
        if (details is null)
        {
            return null;
        }
        return new ProjectedResourceWorldDetails
        {
            Zones = details.Zones.Select(zone => new ProjectedZoneDetail
            {
                Zone = zone.Zone,
                Version = zone.Version,
                JarCapacity = zone.JarCapacity,
                LiquidCapacity = zone.LiquidCapacity,
                StoredLiquidType = zone.StoredLiquidType,
                StoredLiquidCount = zone.StoredLiquidCount,
                ReservedLiquidCount = zone.ReservedLiquidCount,
                AvailableLiquidCount = zone.AvailableLiquidCount,
                WorkbenchId = zone.WorkbenchId,
                SlotGeneration = zone.SlotGeneration,
                Jars = zone.Jars.Select(jar => new ProjectedJar
                {
                    Id = jar.Id,
                    Shape = jar.Shape,
                    Liquid = (int)jar.Liquid,
                    IsLocked = jar.IsLocked,
                    LockedBy = jar.LockedBy,
                    LockedExecutionId = jar.LockedExecutionId,
                    Zone = zone.Zone,
                }).ToArray(),
                LiquidStocks = zone.LiquidStocks.Select(stock => new ProjectedLiquidLedger
                {
                    Liquid = (int)stock.Liquid,
                    Count = stock.Count,
                    ReservedCount = stock.ReservedCount,
                    AvailableCount = stock.AvailableCount,
                }).ToArray(),
                Reservations = zone.Reservations.Select(reservation => new ProjectedLiquidReservation(reservation.ExecutionId, reservation.Count)).ToArray(),
                AcceptedLiquids = zone.AcceptedLiquids.ToArray(),
            }).ToArray(),
            Workbenches = details.Workbenches.Select(workbench => new ProjectedWorkbenchState
            {
                Handle = workbench.Handle.ToString("N"),
                Id = workbench.Id,
                InstalledAt = workbench.InstalledAt,
                Generation = workbench.Generation,
                JarCapacity = workbench.JarCapacity,
                LiquidCapacity = workbench.LiquidCapacity,
                MainShapes = workbench.MainShapes.ToArray(),
                ExtraShapes = workbench.ExtraShapes.ToArray(),
                AcceptedLiquids = workbench.AcceptedLiquids.ToArray(),
                StoredLiquidType = workbench.StoredLiquidType,
                StoredLiquidCount = workbench.StoredLiquidCount,
                ReservedLiquidCount = workbench.ReservedLiquidCount,
                AvailableLiquidCount = workbench.AvailableLiquidCount,
                QueueCount = workbench.QueueCount,
                JarCount = workbench.JarCount,
                Queue = workbench.Queue.Select(item => new ProjectedWorkbenchQueueEntry
                {
                    ExecutionId = item.ExecutionId,
                    Operation = item.Operation,
                    JarShape = item.JarShape,
                    JarLiquid = item.JarLiquid,
                    JarExecutionId = item.JarExecutionId,
                }).ToArray(),
                PendingResultCount = workbench.PendingResultCount,
            }).ToArray(),
            Executions = details.Executions.Select(execution => new ProjectedExecutionState
            {
                Handle = execution.Handle,
                State = execution.State,
                StepCount = execution.StepCount,
                EventCount = execution.EventCount,
                DeliveredJars = execution.DeliveredJars,
                TotalJars = execution.TotalJars,
                StageIndex = execution.StageIndex,
                StageName = execution.StageName,
                StageOk = execution.StageOk,
                ActualCost = execution.ActualCost,
                ExecutionId = execution.ExecutionId,
            }).ToArray(),
        };
    }

    private static ProjectedWeapon BuildProjectedWeapon(string id, DuelWeaponDefinition? definition)
    {
        var damage = definition?.DamagePerHit ?? 0;
        var hits = definition?.HitCount ?? 0;
        var range = definition?.Range ?? 0;
        var tick = definition?.TickModifier ?? 0;
        var category = definition?.CategoryId ?? string.Empty;
        var mode = definition?.AttackMode switch
        {
            DuelAttackMode.Group => ProjectedSkillTargetMode.Group,
            DuelAttackMode.Random => ProjectedSkillTargetMode.Random,
            _ => ProjectedSkillTargetMode.Single,
        };
        // DuelWeaponDefinition does not carry a target-count field for basic attacks: Single uses
        // one chosen target; Group/Random target all eligible opponents (see combat candidates).
        var maxTargets = mode == ProjectedSkillTargetMode.Single ? 1 : 0;
        return new ProjectedWeapon
        {
            Id = id,
            CategoryId = category,
            TickModifier = tick,
            DamagePerHit = damage,
            HitCount = hits,
            Range = range,
            TargetMode = mode,
            MaxTargets = maxTargets,
        };
    }

    private ProjectedOrderSkill? ResolveProjectedOrderSkill(CharacterDomain domain, ModuleInstanceId moduleId)
    {
        if (domain.Modules.FirstOrDefault(module => module.Id == moduleId) is not OrderModuleInstance order ||
            order.Definition.SkillId is not { } skillId ||
            !_setup.Skills.TryGetValue(skillId, out var skill))
        {
            return null;
        }

        return ProjectSkillMetadata(skill);
    }

    private static ProjectedOrderSkill ProjectSkillMetadata(SkillDefinition skill)
    {
        return new ProjectedOrderSkill
        {
            SkillId = skill.Id,
            Name = skill.Name,
            Effect = skill.Effect == SkillEffect.Heal ? ProjectedSkillEffect.Heal : ProjectedSkillEffect.Damage,
            TargetSide = skill.TargetSide == SkillTargetSide.Ally
                ? ProjectedSkillTargetSide.Ally
                : ProjectedSkillTargetSide.Enemy,
            TargetMode = skill.TargetMode switch
            {
                WeaponTargetMode.Group => ProjectedSkillTargetMode.Group,
                WeaponTargetMode.Random => ProjectedSkillTargetMode.Random,
                _ => ProjectedSkillTargetMode.Single,
            },
            Range = skill.Range,
            Value = skill.Value,
            MaxTargets = skill.MaxTargets,
            AllowSelf = skill.AllowSelf,
        };
    }

    private CharacterDomain DomainOf(int unitId)
    {
        if (!ActiveDomains.TryGetValue(new UnitId(unitId), out var domain))
        {
            throw new ArgumentOutOfRangeException(nameof(unitId), "Unknown unit id: " + unitId);
        }

        return domain;
    }

    /// <summary>Domains against which the currently executing command runs (transaction branch or root).</summary>
    private IReadOnlyDictionary<UnitId, CharacterDomain> ActiveDomains => _stagedDomains ?? _domains;

    /// <summary>
    /// Starts an isolated character-domain branch for one command. Kernel state is already cloned
    /// by KernelMatch; this extends the same commit boundary over every character domain and the
    /// cumulative world tick. Nested commands are not allowed.
    /// </summary>
    private void BeginDomainTransaction()
    {
        if (_stagedDomains is not null)
        {
            throw new InvalidOperationException("A character-domain transaction is already active.");
        }

        var staged = new Dictionary<UnitId, CharacterDomain>();
        try
        {
            foreach (var pair in _domains.OrderBy(p => p.Key))
            {
                staged[pair.Key] = pair.Value.CreateFork();
            }

            _stagedGlobalTick = _globalTick;
            _stagedDomains = staged;
        }
        catch
        {
            foreach (var domain in staged.Values)
            {
                try
                {
                    domain.Dispose();
                }
                catch
                {
                    // Preserve the original preparation failure.
                }
            }

            throw;
        }
    }

    private void CommitDomainTransaction()
    {
        var staged = _stagedDomains
            ?? throw new InvalidOperationException("No character-domain transaction is active.");
        foreach (var pair in _domains.OrderBy(p => p.Key))
        {
            pair.Value.AdoptFork(staged[pair.Key]);
        }

        _globalTick = _stagedGlobalTick;
        _stagedDomains = null;
    }

    private void AbortDomainTransaction()
    {
        var staged = _stagedDomains;
        _stagedDomains = null;
        if (staged is null)
        {
            return;
        }

        foreach (var domain in staged.Values)
        {
            try
            {
                domain.Dispose();
            }
            catch
            {
                // The transaction is already abandoned; cleanup cannot revive or mask its cause.
            }
        }
    }

    private void SyncLifecycle()
    {
        foreach (var pair in _domains.OrderBy(p => p.Key))
        {
            if (pair.Value.IsFrozen)
            {
                continue;
            }

            var unit = _match.State.Battle.Find(pair.Key);
            if (unit is null || unit.Dead)
            {
                pair.Value.Freeze("unit-died");
            }
        }
    }

    private void OnKernelTickEnded(MatchState state, int worldTick)
    {
        // Kernel WorldTick is round-relative and resets when a round settles. Character-domain
        // production/refresh requires a monotonic world timeline, so the authority maintains
        // the cumulative global tick across rounds and drives every domain on that coordinate.
        var globalTick = _stagedDomains is null ? _globalTick + 1 : _stagedGlobalTick + 1;
        if (_stagedDomains is null)
        {
            _globalTick = globalTick;
        }
        else
        {
            _stagedGlobalTick = globalTick;
        }

        foreach (var pair in ActiveDomains.OrderBy(p => p.Key))
        {
            var domain = pair.Value;
            if (domain.IsFrozen)
            {
                continue;
            }

            var unit = state.Battle.Find(pair.Key);
            if (unit is null || unit.Dead)
            {
                domain.Freeze("unit-died");
                continue;
            }

            domain.OnWorldTickEnd(globalTick);
        }
    }

    private static PlayerSide PlayerSideOf(KernelSide side)
        => side == KernelSide.Player0 ? PlayerSide.Player0 : PlayerSide.Player1;

    private static ViewerScope SeatViewer(PlayerSide seat)
        => seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private static ViewerScope ViewerOf(KernelSide side)
        => side == KernelSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private static AssemblyChangeTrigger MapTrigger(AuthorityAssemblyTrigger trigger) => trigger switch
    {
        AuthorityAssemblyTrigger.ExternalCommand => AssemblyChangeTrigger.ExternalCommand,
        AuthorityAssemblyTrigger.ActionEffect => AssemblyChangeTrigger.ActionEffect,
        AuthorityAssemblyTrigger.PhaseEvent => AssemblyChangeTrigger.PhaseEvent,
        _ => throw new ArgumentOutOfRangeException(nameof(trigger)),
    };

    private static WeaponProfile? ToWeaponProfile(DuelWeaponDefinition? definition)
    {
        if (definition is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(definition.Id))
        {
            throw new ArgumentException("Weapon definition id is required.");
        }

        if (definition.Range < 0 || definition.HitCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(definition), "Weapon range/hit count is invalid.");
        }

        var mode = definition.AttackMode switch
        {
            DuelAttackMode.Single => TargetMode.Single,
            DuelAttackMode.Group => TargetMode.Group,
            DuelAttackMode.Random => TargetMode.Random,
            _ => throw new ArgumentOutOfRangeException(nameof(definition), "Unknown attack mode."),
        };
        return new WeaponProfile(
            definition.Id,
            definition.CategoryId ?? string.Empty,
            definition.TickModifier,
            mode,
            definition.HitCount,
            definition.DamagePerHit,
            definition.Range);
    }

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

    private void EnsureNotClosedForIntent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Close();
        _disposed = true;
        foreach (var domain in _domains.Values)
        {
            domain.Dispose();
        }
    }

    private sealed class TickBridge(AuthoritySession owner) : ITickEndObserver
    {
        public void OnTickEnded(MatchState state, int worldTick) => owner.OnKernelTickEnded(state, worldTick);
    }

    private sealed class OrderBridge(
        AuthoritySession owner,
        int maxSchedulerTicks,
        IReadOnlyDictionary<string, SkillDefinition> skills) : IOrderActionPort
    {
        public int MaxSchedulerTicks { get; } = maxSchedulerTicks;

        public OrderActionPreview PreviewOrder(OrderActionRequest request)
        {
            if (!owner.ActiveDomains.TryGetValue(request.Actor, out var domain))
            {
                return new OrderActionPreview(KernelReadiness.NotFound, 0, 0);
            }

            var result = domain.PreviewOrderAction(new ModuleInstanceId(request.OrderId), request.ReadoutVersion);
            var preview = new OrderActionPreview(MapReadiness(result.Readiness), result.TotalJars, result.PlannerCost);
            return result.Readiness == Characters.OrderActionReadiness.Feasible
                ? preview with { Skill = ResolveSkill(domain, request.OrderId) }
                : preview;
        }

        public OrderActionExecution ExecuteOrder(OrderActionRequest request)
        {
            if (!owner.ActiveDomains.TryGetValue(request.Actor, out var domain))
            {
                return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0);
            }

            var skill = ResolveSkill(domain, request.OrderId);
            var result = domain.ExecuteOrderAction(
                new ModuleInstanceId(request.OrderId),
                request.ReadoutVersion,
                Math.Max(1, MaxSchedulerTicks));
            if (result.Execution is not { } execution)
            {
                return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0);
            }

            return new OrderActionExecution(
                MapOutcome(execution.Outcome),
                execution.DeliveredJars,
                execution.TotalJars,
                execution.EventCount,
                execution.ActualCost)
            {
                Skill = skill,
            };
        }

        private OrderSkillSpec? ResolveSkill(CharacterDomain domain, int orderId)
        {
            var definition = domain.FindExecutableOrderDefinition(new ModuleInstanceId(orderId));
            if (definition?.SkillId is not { } skillId || !skills.TryGetValue(skillId, out var skill))
            {
                return null;
            }

            return new OrderSkillSpec(
                skill.Id,
                skill.Effect switch
                {
                    SkillEffect.Damage => EffectKind.Damage,
                    SkillEffect.Heal => EffectKind.Heal,
                    _ => throw new InvalidOperationException($"Unsupported skill effect '{skill.Effect}'."),
                },
                skill.TargetSide switch
                {
                    SkillTargetSide.Enemy => TargetSide.Enemy,
                    SkillTargetSide.Ally => TargetSide.Ally,
                    _ => throw new InvalidOperationException($"Unsupported skill target side '{skill.TargetSide}'."),
                },
                skill.TargetMode switch
                {
                    WeaponTargetMode.Single => TargetMode.Single,
                    WeaponTargetMode.Group => TargetMode.Group,
                    WeaponTargetMode.Random => TargetMode.Random,
                    _ => throw new InvalidOperationException($"Unsupported skill target mode '{skill.TargetMode}'."),
                },
                skill.Range,
                skill.Value,
                skill.MaxTargets,
                skill.AllowSelf);
        }

        private static KernelReadiness MapReadiness(DomainReadiness readiness) => readiness switch
        {
            DomainReadiness.Feasible => KernelReadiness.Feasible,
            DomainReadiness.SelectionRequired => KernelReadiness.SelectionRequired,
            DomainReadiness.NotFound => KernelReadiness.NotFound,
            DomainReadiness.Unavailable => KernelReadiness.Unavailable,
            DomainReadiness.Infeasible => KernelReadiness.Infeasible,
            DomainReadiness.ReadoutRequired => KernelReadiness.ReadoutRequired,
            DomainReadiness.ReadoutStale => KernelReadiness.ReadoutStale,
            _ => KernelReadiness.Unavailable,
        };

        private static OrderActionOutcome MapOutcome(OrderMacroOutcome outcome) => outcome switch
        {
            OrderMacroOutcome.Delivered => OrderActionOutcome.Delivered,
            OrderMacroOutcome.Failed => OrderActionOutcome.Failed,
            OrderMacroOutcome.Aborted => OrderActionOutcome.Aborted,
            OrderMacroOutcome.Faulted => OrderActionOutcome.Faulted,
            OrderMacroOutcome.NotStarted => OrderActionOutcome.NotStarted,
            OrderMacroOutcome.Blocked => OrderActionOutcome.Blocked,
            OrderMacroOutcome.LimitReached => OrderActionOutcome.LimitReached,
            OrderMacroOutcome.Cancelled => OrderActionOutcome.Cancelled,
            _ => OrderActionOutcome.Faulted,
        };
    }
}

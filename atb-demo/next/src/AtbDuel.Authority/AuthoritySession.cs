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
    private long _publicRevision;
    private long _peekAuditSequence;
    private AuthoritySessionStatus _status = AuthoritySessionStatus.Setup;
    private bool _disposed;

    private AuthoritySession(AuthoritySetup setup)
    {
        _setup = setup;
        _orderBridge = new OrderBridge(this, setup.OrderSchedulerBudget);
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
            _domains[id] = CharacterDomain.Create(unit.Domain, unit.BackendFactory, unit.Lifecycle);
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
            orderActions: _orderBridge,
            tickEndObserver: _tickBridge);
        _projector = new AuthorityProjector(_sides, weaponIds);
        _projector.RecordState(_match.State);
        _initialViews = new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = BuildView(ViewerScope.Player0),
            [ViewerScope.Player1] = BuildView(ViewerScope.Player1),
            [ViewerScope.Spectator] = BuildView(ViewerScope.Spectator),
        };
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

        if (!_match.AdvanceTick())
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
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
        var submission = _match.SubmitPlan(new KernelPlan(steps));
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
            .Select(m => new ModuleProjection
            {
                ModuleId = m.Id.Value,
                DefinitionId = m.DefinitionId,
                Kind = m.Kind switch
                {
                    ModuleKind.Producer => ProjectedModuleKind.Producer,
                    ModuleKind.Workbench => ProjectedModuleKind.Workbench,
                    ModuleKind.Order => ProjectedModuleKind.Order,
                    _ => throw new InvalidOperationException("Unknown module kind: " + m.Kind),
                },
                Installed = m.Installed,
                Enabled = m.Enabled,
            })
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
            })
            .ToArray();
        var unit = _match.State.Battle.Find(unitId);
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
            },
            CurrentWeaponId = unit?.Current?.Profile.Id,
            ReserveWeaponId = unit?.Reserve?.Profile.Id,
        };
    }

    private CharacterDomain DomainOf(int unitId)
    {
        if (!_domains.TryGetValue(new UnitId(unitId), out var domain))
        {
            throw new ArgumentOutOfRangeException(nameof(unitId), "Unknown unit id: " + unitId);
        }

        return domain;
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
        _globalTick++;
        var globalTick = _globalTick;
        foreach (var pair in _domains.OrderBy(p => p.Key))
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
        if (_status == AuthoritySessionStatus.Closed)
        {
            throw new InvalidOperationException("Authority session is closed.");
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

    private sealed class OrderBridge(AuthoritySession owner, int maxSchedulerTicks) : IOrderActionPort
    {
        public int MaxSchedulerTicks { get; } = maxSchedulerTicks;

        public OrderActionPreview PreviewOrder(OrderActionRequest request)
        {
            if (!owner._domains.TryGetValue(request.Actor, out var domain))
            {
                return new OrderActionPreview(KernelReadiness.NotFound, 0, 0);
            }

            var result = domain.PreviewOrderAction(new ModuleInstanceId(request.OrderId), request.ReadoutVersion);
            return new OrderActionPreview(MapReadiness(result.Readiness), result.TotalJars, result.PlannerCost);
        }

        public OrderActionExecution ExecuteOrder(OrderActionRequest request)
        {
            if (!owner._domains.TryGetValue(request.Actor, out var domain))
            {
                return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0);
            }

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
                execution.ActualCost);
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

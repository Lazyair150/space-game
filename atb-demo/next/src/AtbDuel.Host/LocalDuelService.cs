using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>Transport-agnostic request from the local page: only the intent payload, never a revision or slot.</summary>
public sealed class HostIntentRequest
{
    public IntentKind Kind { get; init; }
    public ActionPlan? Plan { get; init; }
    public int? UnitId { get; init; }
    public int? NewTarget { get; init; }
}

public sealed class HostNewGameRequest
{
    public ulong? Seed { get; init; }
}

public sealed class HostControlRequest
{
    public HostControlOperation? Operation { get; init; }
}

/// <summary>The local page's draft commands. Identity and authority-specific values stay on the Host.</summary>
public enum HostDraftOperation
{
    Open = 0,
    AppendStep = 1,
    Rollback = 2,
    Cancel = 3,
    Confirm = 4,
    View = 5,
}

/// <summary>
/// Host-local draft rejection labels. Authority rule rejections keep their names; malformed
/// local requests and an empty confirmation are rejected before calling the Authority.
/// </summary>
public enum HostDraftRejectCode
{
    SessionNotActive = 0,
    NoPendingActor = 1,
    NotYourTurn = 2,
    DraftNotOpen = 3,
    DraftNotOwned = 4,
    InvalidDepth = 5,
    MalformedStep = 6,
    SeatNotBound = 7,
    MalformedRequest = 8,
    EmptyDraft = 9,
}

/// <summary>
/// Owner-shaped request for the local draft surface. The host supplies the bound seat and the
/// confirmation intent id / public expected revision; the browser never supplies authority
/// identity or a revision.
/// </summary>
public sealed class HostDraftRequest
{
    public HostDraftOperation? Operation { get; init; }
    public string? DraftId { get; init; }
    public ActionPlanStep? Step { get; init; }
    public int? Depth { get; init; }
}

/// <summary>The local preparation surface's commands. The browser never names a seat or viewer.</summary>
public enum HostPreparationOperation
{
    SetSlot = 0,
    ClearSlot = 1,
    Lock = 2,
    BeginBattle = 3,
}

/// <summary>Local clock controls. Only Pause/Resume change the existing Authority lifecycle;
/// time otherwise advances solely through ordinary single-step AdvanceTick intents.</summary>
public enum HostControlOperation
{
    Pause = 0,
    Resume = 1,
}

public sealed record HostControlResponse(
    HostControlOperation Operation,
    bool Accepted,
    AuthoritySessionStatus? Status,
    HostStateDto State);

/// <summary>Viewer-scoped read-only replay export. There is deliberately no import/restore API.</summary>
public sealed record HostReplayExportDto(
    string Format,
    bool ReadOnly,
    string ApiVersion,
    string ContentVersion,
    ProjectedReplay Replay);

public sealed class HostPreparationRequest
{
    public HostPreparationOperation? Operation { get; init; }
    public long? Revision { get; init; }
    public int? SlotIndex { get; init; }
    public PreparationSlotSelection? Selection { get; init; }
}

public sealed record HostPreparationDto(
    PreparationView View,
    IReadOnlyList<RoleCoreDefinition> Roles,
    IReadOnlyList<WeaponDefinition> Weapons,
    IReadOnlyList<WeaponCategoryDefinition> WeaponCategories,
    IReadOnlyList<SkillDefinition> Skills,
    IReadOnlyList<ProducerModuleDefinition> Producers,
    IReadOnlyList<WorkbenchModuleDefinition> Workbenches,
    IReadOnlyList<OrderModuleDefinition> Orders,
    IReadOnlyList<HostShapeDto> Shapes);

public sealed record HostShapeDto(string Id, string Name);

public sealed record HostPreparationResponse(
    HostPreparationOperation Operation,
    bool Accepted,
    PreparationRejectCode Reject,
    IntentAck? Ack,
    HostStateDto State);

public sealed record HostStateDto(
    PlayerView? View,
    IReadOnlyList<ProjectedEvent> Events,
    bool AwaitingHuman,
    ulong Seed,
    string? AiNote,
    string? ReplayDigest,
    ActionDraftProjection? Draft = null,
    HostPreparationDto? Preparation = null,
    IReadOnlyList<AuthorityActionCandidate>? AvailableActions = null);

public sealed record HostIntentResponse(IntentAck Ack, HostStateDto State);

public sealed record HostDraftResponse(
    HostDraftOperation Operation,
    bool Accepted,
    HostDraftRejectCode? Reject,
    ActionReject? ActionReject,
    IntentAck? Ack,
    HostStateDto State);

public sealed record HostMetaDto(string ApiVersion, string Title, string Scenario, string Note, HostContentMetaDto Content);

/// <summary>
/// Local host session. The default journey starts with Authority-owned roster preparation for two
/// human seats, compiles the revealed roster once, then serves the ordinary Authority views. An
/// explicit fixture mode keeps the old fixed 3v3 PvE setup for regression coverage only.
/// </summary>
public sealed class LocalDuelService : IDisposable
{
    public const string FixtureModeEnvironmentVariable = "ATBDUEL_HOST_FIXTURE_MODE";

    private const ulong DefaultSeed = 20261218UL;

    private static readonly ShapeId Wood = new("wood");

    private readonly object _gate = new();
    private readonly HostContentRuntime _content;
    private readonly bool _fixtureMode;
    private AuthoritySession? _session;
    private PreparationSession? _preparation;
    private ulong _seed = DefaultSeed;
    private int _intentCounter;
    private string? _aiNote;
    private string? _draftId;

    public LocalDuelService(HostContentRuntime content, bool fixtureMode = false)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _fixtureMode = fixtureMode;
        if (_fixtureMode)
        {
            _session = BuildSession(DefaultSeed);
            DriveAi();
        }
        else
        {
            _preparation = PreparationSession.Create(content.Document, DefaultSeed);
        }
    }

    public HostStateDto GetState()
    {
        lock (_gate)
        {
            return Snapshot();
        }
    }

    public HostStateDto Reset(ulong? seed)
    {
        lock (_gate)
        {
            var previousSession = _session;
            var nextSeed = seed ?? DefaultSeed;
            _intentCounter = 0;
            _seed = nextSeed;
            _aiNote = null;
            _draftId = null;
            if (_fixtureMode)
            {
                _session = BuildSession(nextSeed);
                _preparation = null;
                DriveAi();
            }
            else
            {
                _session = null;
                _preparation = PreparationSession.Create(_content.Document, nextSeed);
            }

            previousSession?.Dispose();
            return Snapshot();
        }
    }

    public HostIntentResponse Submit(HostIntentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var session = RequireBattleSession();
            var envelope = new IntentEnvelope
            {
                IntentId = $"host-p0-{++_intentCounter}",
                ApiVersion = AtbDuelApi.Version,
                Kind = request.Kind,
                ExpectedRevision = session.Revision,
                PlayerSlot = PlayerSide.Player0,
                Plan = request.Plan,
                UnitId = request.UnitId,
                NewTarget = request.NewTarget,
            };
            var ack = session.SubmitIntent(PlayerSide.Player0, envelope);
            if (ack.Accepted)
            {
                _draftId = null;
                DriveAi();
            }

            return new HostIntentResponse(ack, Snapshot());
        }
    }

    public HostControlResponse ApplyControl(HostControlOperation operation)
    {
        lock (_gate)
        {
            var session = RequireBattleSession();
            var accepted = false;
            if (operation == HostControlOperation.Pause && session.Status == AuthoritySessionStatus.Active)
            {
                session.Pause();
                accepted = true;
            }
            else if (operation == HostControlOperation.Resume && session.Status == AuthoritySessionStatus.Paused)
            {
                session.Resume();
                accepted = true;
            }

            return new HostControlResponse(operation, accepted, session.Status, Snapshot());
        }
    }

    /// <summary>
    /// Export the complete owner-visible replay (initial view + projected events + current view).
    /// Uses the same Authority projector as live state, so opponent private worlds never enter it.
    /// The returned document is data only; Host has no import/restore operation.
    /// </summary>
    public HostReplayExportDto ExportReadOnlyReplay()
    {
        lock (_gate)
        {
            var session = RequireBattleSession();
            return new HostReplayExportDto(
                "atb-duel.readonly-replay.v1",
                true,
                AtbDuelApi.Version,
                _content.Document.ContentVersion,
                session.ExportProjectedReplay(ViewerScope.Player0));
        }
    }

    /// <summary>
    /// Exposes the Authority's owner-private draft methods to the local page. ADR-0006 keeps
    /// Host independent of Transport, so this adapter binds Player0 itself and maps the
    /// Authority's structured rejections; it never evaluates actions or mutates rule state.
    /// </summary>
    public HostDraftResponse ApplyDraft(HostDraftRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var session = RequireBattleSession();
            if (request.Operation is not { } operation)
            {
                throw new ArgumentException("A draft operation is required.", nameof(request));
            }

            var draftId = request.DraftId ?? _draftId;
            if (operation != HostDraftOperation.Open && string.IsNullOrWhiteSpace(draftId))
            {
                return Reject(operation, HostDraftRejectCode.MalformedRequest);
            }

            switch (operation)
            {
                case HostDraftOperation.Open:
                    return MapDraftResult(operation, session.OpenActionDraft(PlayerSide.Player0));

                case HostDraftOperation.AppendStep:
                    return MapDraftResult(
                        operation,
                        session.TryAppendActionDraftStep(PlayerSide.Player0, draftId!, request.Step!));

                case HostDraftOperation.Rollback:
                    if (request.Depth is not { } depth)
                    {
                        return Reject(operation, HostDraftRejectCode.MalformedRequest);
                    }

                    return MapDraftResult(
                        operation,
                        session.RollbackActionDraft(PlayerSide.Player0, draftId!, depth));

                case HostDraftOperation.Cancel:
                    var cancelled = session.CancelActionDraft(PlayerSide.Player0, draftId!);
                    if (cancelled.Accepted)
                    {
                        _draftId = null;
                    }

                    return MapDraftResult(operation, cancelled);

                case HostDraftOperation.View:
                    var view = session.GetActionDraftView(PlayerSide.Player0, draftId!);
                    if (view is null)
                    {
                        return Reject(operation, HostDraftRejectCode.DraftNotOpen);
                    }

                    _draftId = view.DraftId;
                    return new HostDraftResponse(operation, true, null, null, null, Snapshot());

                case HostDraftOperation.Confirm:
                    return ConfirmDraft(operation, draftId!);

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), operation, "Unknown draft operation.");
            }
        }
    }

    /// <summary>
    /// Applies one Host-bound preparation command to the Authority preparation session. The
    /// acting seat is always taken from the Authority's stage; no browser-supplied identity enters.
    /// </summary>
    public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            if (request.Operation is not { } operation)
            {
                throw new ArgumentException("A preparation operation is required.", nameof(request));
            }

            var revision = request.Revision
                ?? throw new ArgumentException("A preparation revision is required.", nameof(request));
            if (_preparation is null)
            {
                return new HostPreparationResponse(operation, false, PreparationRejectCode.AlreadyConsumed, null, Snapshot());
            }

            if (operation == HostPreparationOperation.BeginBattle)
            {
                if (revision != _preparation.Revision)
                {
                    return PreparationReject(operation, PreparationRejectCode.StaleRevision);
                }

                var compiled = _preparation.Compile();
                if (!compiled.Accepted || compiled.Session is null)
                {
                    return PreparationReject(operation, compiled.Reject);
                }

                _session = compiled.Session;
                // Preparation is deliberately controller-agnostic (both seats are external humans).
                // The local PvE host keeps the existing contract: Player0 is the interactive seat
                // and Player1 uses the deterministic baseline controller through the same intent path.
                _session.RebindController(PlayerSide.Player1, new BaselineAiController("pve-ai-p1"));
                _preparation = null;
                _draftId = null;
                _aiNote = null;
                var ack = Submit(new HostIntentRequest { Kind = IntentKind.BeginBattle }).Ack;
                return new HostPreparationResponse(operation, ack.Accepted, PreparationRejectCode.None, ack, Snapshot());
            }

            var seat = _preparation.Stage switch
            {
                PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
                PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
                _ => PlayerSide.Player0,
            };
            PreparationCommandResult result;
            switch (operation)
            {
                case HostPreparationOperation.SetSlot:
                    if (request.SlotIndex is not { } setSlot || request.Selection is null)
                    {
                        throw new ArgumentException("SetSlot requires a slot index and selection.", nameof(request));
                    }

                    result = _preparation.SetSlot(seat, revision, setSlot, request.Selection);
                    break;

                case HostPreparationOperation.ClearSlot:
                    if (request.SlotIndex is not { } clearSlot)
                    {
                        throw new ArgumentException("ClearSlot requires a slot index.", nameof(request));
                    }

                    result = _preparation.ClearSlot(seat, revision, clearSlot);
                    break;

                case HostPreparationOperation.Lock:
                    result = _preparation.Lock(seat, revision);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), operation, "Unknown preparation operation.");
            }

            return new HostPreparationResponse(operation, result.Accepted, result.Reject, null, Snapshot());
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
        _preparation = null;
    }

    private HostDraftResponse ConfirmDraft(HostDraftOperation operation, string draftId)
    {
        var session = RequireBattleSession();
        var view = session.GetActionDraftView(PlayerSide.Player0, draftId);
        if (view is null)
        {
            return Reject(operation, HostDraftRejectCode.DraftNotOpen);
        }

        _draftId = view.DraftId;
        if (view.Depth == 0)
        {
            return Reject(operation, HostDraftRejectCode.EmptyDraft);
        }

        var ack = session.ConfirmActionDraft(
            PlayerSide.Player0,
            draftId,
            intentId: $"host-p0-{++_intentCounter}",
            expectedRevision: session.Revision);
        if (ack.Accepted)
        {
            _draftId = null;
            DriveAi();
        }

        return new HostDraftResponse(
            operation,
            ack.Accepted,
            null,
            null,
            ack,
            Snapshot());
    }

    private HostDraftResponse MapDraftResult(HostDraftOperation operation, ActionDraftResult result)
    {
        if (result.Draft is not null)
        {
            _draftId = result.Draft.DraftId;
        }

        return new HostDraftResponse(
            operation,
            result.Accepted,
            MapReject(result.Reject),
            result.ActionReject,
            null,
            Snapshot());
    }

    private HostDraftResponse Reject(HostDraftOperation operation, HostDraftRejectCode reject)
        => new(operation, false, reject, null, null, Snapshot());

    private HostPreparationResponse PreparationReject(HostPreparationOperation operation, PreparationRejectCode reject)
        => new(operation, false, reject, null, Snapshot());

    private AuthoritySession RequireBattleSession()
        => _session ?? throw new InvalidOperationException("Battle has not started; complete preparation first.");

    private static HostDraftRejectCode? MapReject(ActionDraftRejectCode? reject)
        => reject switch
        {
            null => null,
            ActionDraftRejectCode.SessionNotActive => HostDraftRejectCode.SessionNotActive,
            ActionDraftRejectCode.NoPendingActor => HostDraftRejectCode.NoPendingActor,
            ActionDraftRejectCode.NotYourTurn => HostDraftRejectCode.NotYourTurn,
            ActionDraftRejectCode.DraftNotOpen => HostDraftRejectCode.DraftNotOpen,
            ActionDraftRejectCode.DraftNotOwned => HostDraftRejectCode.DraftNotOwned,
            ActionDraftRejectCode.InvalidDepth => HostDraftRejectCode.InvalidDepth,
            ActionDraftRejectCode.MalformedStep => HostDraftRejectCode.MalformedStep,
            ActionDraftRejectCode.SeatNotBound => HostDraftRejectCode.SeatNotBound,
            _ => throw new ArgumentOutOfRangeException(nameof(reject), reject, "Unmapped draft rejection."),
        };

    private HostStateDto Snapshot()
    {
        if (_session is null)
        {
            var preparation = _preparation
                ?? throw new InvalidOperationException("Local host has neither a preparation nor a battle session.");
            var document = _content.Document;
            return new HostStateDto(
                null,
                [],
                false,
                _seed,
                null,
                null,
                null,
                new HostPreparationDto(
                    preparation.GetCurrentView(),
                    document.Roles,
                    document.Weapons,
                    document.WeaponCategories,
                    document.Skills,
                    document.ProducerLibrary ?? [],
                    document.WorkbenchLibrary ?? [],
                    document.OrderLibrary ?? [],
                    document.Shapes.Shapes.Select(shape => new HostShapeDto(shape.Id.Value, shape.Name)).ToArray()));
        }

        var session = _session;
        var view = session.GetView(ViewerScope.Player0);
        var events = session.GetEventsAfter(ViewerScope.Player0, 0);
        var pending = view.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == view.Battle.PendingUnitId);
        var awaitingHuman = view.Status == AuthoritySessionStatus.Active
            && pending?.Side == PlayerSide.Player0;
        var digest = view.Status == AuthoritySessionStatus.Completed
            ? session.ExportReplayDigest()
            : null;
        var draft = _draftId is null
            ? null
            : session.GetActionDraftView(PlayerSide.Player0, _draftId);
        if (draft is null)
        {
            _draftId = null;
        }

        var candidates = awaitingHuman
            ? session.GetActionCandidates(PlayerSide.Player0)
            : Array.Empty<AuthorityActionCandidate>();
        return new HostStateDto(view, events, awaitingHuman, _seed, _aiNote, digest, draft, null, candidates);
    }

    private AuthoritySession BuildSession(ulong seed)
    {
        var setup = new AuthoritySetup
        {
            Seed = seed,
            Skills = _content.Document.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal),
            Units =
            [
                UnitSetup(1, PlayerSide.Player0, cell: 1, baseTick: 2, maxHp: 6, name: "青衫客"),
                UnitSetup(2, PlayerSide.Player0, cell: 2, baseTick: 4, maxHp: 6, name: "白袍客"),
                UnitSetup(3, PlayerSide.Player0, cell: 3, baseTick: 6, maxHp: 6, name: "赤霞客"),
                UnitSetup(4, PlayerSide.Player1, cell: 4, baseTick: 3, maxHp: 6, name: "玄衣客"),
                UnitSetup(5, PlayerSide.Player1, cell: 5, baseTick: 5, maxHp: 6, name: "墨袍客"),
                UnitSetup(6, PlayerSide.Player1, cell: 6, baseTick: 7, maxHp: 6, name: "霜刃客"),
            ],
        };
        var session = AuthoritySession.Create(setup);
        foreach (var unit in setup.Units)
        {
            InstallStarterModules(session, unit.UnitId, unit.Domain.Role.World);
        }

        session.BindController(PlayerSide.Player0, new LocalHumanController("local-p0"));
        session.BindController(PlayerSide.Player1, new BaselineAiController("pve-ai-p1"));

        var begin = session.SubmitIntent(PlayerSide.Player0, new IntentEnvelope
        {
            IntentId = $"host-begin-{++_intentCounter}",
            ApiVersion = AtbDuelApi.Version,
            Kind = IntentKind.BeginBattle,
            ExpectedRevision = session.Revision,
            PlayerSlot = PlayerSide.Player0,
        });
        if (!begin.Accepted)
        {
            session.Dispose();
            throw new InvalidOperationException($"Host fixture could not begin battle: {begin.Reject}/{begin.ActionReject?.Code}");
        }

        return session;
    }

    /// <summary>
    /// Fixture-only scenario values (NOT balance values; DG5 is deferred). Both sides share the
    /// same structure so that PvE and PvP differ only by controller, never by rules. The range
    /// covers the six-cell fixture so a human unit can finish a front-line survivor; the
    /// baseline AI intentionally remains the minimal nearest-adjacent controller.
    /// </summary>
    private static AuthorityUnitSetup UnitSetup(int unitId, PlayerSide side, int cell, int baseTick, int maxHp, string name)
    {
        var world = new RoleWorldConstructDefinition(
            Wood,
            LiquidKind.Yin,
            6,
            new ProducerModuleDefinition(
                $"producer-{unitId}",
                IntervalTicks: 2,
                OutputKind: ProducerOutputKind.Jar,
                AmountPerCycle: 1,
                BufferCapacity: 2,
                Shape: Wood,
                Liquid: LiquidKind.Yin),
            new WorkbenchModuleDefinition(
                $"workbench-{unitId}",
                Slot: WorkbenchSlot.Main,
                JarCapacity: 6,
                LiquidCapacity: 6,
                MainShapes: [Wood],
                ExtraShapes: [],
                AcceptedLiquids: [LiquidKind.Yin, LiquidKind.Yang],
                StoredLiquidType: LiquidKind.Yin,
                StoredLiquidCount: 0),
            new OrderModuleDefinition(
                $"order-{unitId}",
                OrderType.A,
                [new OrderRequirement(Wood, LiquidKind.Yin, 1)],
                SkillId: "sk_axe"));
        var role = new RoleCoreDefinition(
            $"role-host-{unitId}",
            name,
            MaxHp: maxHp,
            BaseTick: baseTick,
            WeaponCategories: ["blade"],
            World: world,
            Persona: $"Host 固定夹具角色：{name}");
        var domain = CharacterDomainSetup.ForRole(
            new CharacterDomainId(unitId),
            role,
            ShapeCatalog.Default,
            [LiquidKind.Yin, LiquidKind.Yang],
            resourceJarCapacity: 6,
            resourceLiquidCapacity: 6,
            initialResourceLiquid: LiquidKind.Yin,
            initialResourceLiquidCount: 0);
        return new AuthorityUnitSetup
        {
            UnitId = unitId,
            Side = side,
            Cell = cell,
            BaseTick = baseTick,
            MaxHp = maxHp,
            Hp = maxHp,
            CurrentWeapon = new DuelWeaponDefinition(
                $"w-{unitId}-current",
                "blade",
                TickModifier: -1,
                DamagePerHit: 2,
                HitCount: 1,
                Range: 6),
            ReserveWeapon = new DuelWeaponDefinition(
                $"w-{unitId}-reserve",
                "blade",
                TickModifier: 0,
                DamagePerHit: 3,
                HitCount: 1,
                Range: 6),
            Domain = domain,
        };
    }

    private static void InstallStarterModules(AuthoritySession session, int unitId, RoleWorldConstructDefinition world)
    {
        var producer = session.CreateProducer(unitId, world.Producer);
        RequireInstall(session.InstallModule(unitId, producer.Id.Value), "producer", unitId);

        var workbench = session.CreateWorkbench(unitId, world.Workbench);
        RequireInstall(session.InstallModule(unitId, workbench.Id.Value), "workbench", unitId);

        var order = session.CreateOrder(unitId, world.Order);
        RequireInstall(session.InstallModule(unitId, order.Id.Value), "order", unitId);
    }

    private static void RequireInstall(AuthorityChangeResult result, string kind, int unitId)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException(
                $"Host fixture could not install {kind} on unit {unitId}: {result.RejectCode}.");
        }
    }

    /// <summary>
    /// Drives the AI through the same InvokeController → SubmitIntent path as any controller.
    /// Stops when the AI waits (typically the human's unit is pending) or the session leaves Active.
    /// </summary>
    private void DriveAi()
    {
        var session = RequireBattleSession();
        _aiNote = null;
        for (var i = 0; i < 2000; i++)
        {
            if (session.Status != AuthoritySessionStatus.Active)
            {
                return;
            }

            var invocation = session.InvokeController(PlayerSide.Player1);
            if (invocation.Intent is null)
            {
                return;
            }

            if (invocation.Ack is null || !invocation.Ack.Accepted)
            {
                _aiNote = $"AI intent rejected: {invocation.Ack?.Reject}/{invocation.Ack?.ActionReject?.Code}";
                return;
            }
        }

        _aiNote = "AI loop bound reached.";
    }
}

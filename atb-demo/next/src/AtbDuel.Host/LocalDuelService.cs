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

/// <summary>Viewer-scoped read-only replay export. There is deliberately no import/restore API.</summary>
public sealed record HostReplayExportDto(
    string Format,
    bool ReadOnly,
    string ApiVersion,
    string ContentVersion,
    ProjectedReplay Replay);

/// <summary>
/// Host-owned accepted-command transcript for replay import/export. It carries no projection
/// state, only the seed plus the accepted preparation commands, handoffs and intents; import
/// replays them through the same public Authority pipeline and verifies the final kernel digest.
/// The read-only projected replay stays on GET /api/replay.
/// </summary>
public sealed record HostTranscriptDto(
    string Format,
    string ApiVersion,
    string ContentVersion,
    string ContentHash,
    ulong Seed,
    bool HotSeat,
    IReadOnlyList<HostTranscriptOperation> Operations,
    string Digest);

public sealed record HostTranscriptOperation(
    string Op,
    int? SlotIndex = null,
    PreparationSlotSelection? Selection = null,
    PlayerSide? Seat = null,
    IntentKind? Kind = null,
    ActionPlan? Plan = null,
    int? UnitId = null,
    int? NewTarget = null);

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
    IReadOnlyList<AuthorityActionCandidate>? AvailableActions = null,
    PlanPreview? PlanPreview = null,
    bool HotSeat = false,
    PlayerSide? ActiveSeat = null,
    PlayerSide? PendingSeat = null);

public sealed record HostIntentResponse(IntentAck Ack, HostStateDto State);

public sealed record HostDraftResponse(
    HostDraftOperation Operation,
    bool Accepted,
    HostDraftRejectCode? Reject,
    ActionReject? ActionReject,
    IntentAck? Ack,
    HostStateDto State);

public sealed record HostMetaDto(
    string ApiVersion,
    string Title,
    string Scenario,
    string Note,
    HostContentMetaDto Content,
    bool HotSeat = false,
    HostCatalogDto? Catalog = null);

public sealed record HostCatalogDto(
    IReadOnlyList<HostCatalogWeaponDto> Weapons,
    IReadOnlyList<HostCatalogSkillDto> Skills,
    IReadOnlyList<HostCatalogRoleDto> Roles);

public sealed record HostCatalogWeaponDto(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int DamagePerHit,
    int Range,
    string TargetMode,
    int TickModifier);

public sealed record HostCatalogSkillDto(
    string Id,
    string Name,
    string Category,
    string Effect,
    string TargetSide,
    string TargetMode,
    int Range,
    int Value,
    int MaxTargets,
    bool AllowSelf);

public sealed record HostCatalogRoleDto(string Id, string Name);

/// <summary>
/// Local host session. The default journey starts with Authority-owned roster preparation for two
/// human seats, compiles the revealed roster once, then serves the ordinary Authority views. An
/// explicit fixture mode keeps the old fixed 3v3 PvE setup for regression coverage only.
/// </summary>
public sealed class LocalDuelService : IDisposable
{
    public const string FixtureModeEnvironmentVariable = "ATBDUEL_HOST_FIXTURE_MODE";

    private const ulong DefaultSeed = 20261218UL;
    public const string HotSeatModeEnvironmentVariable = "ATBDUEL_HOST_HOTSEAT";

    private static readonly ShapeId Wood = new("wood");

    public const string TranscriptFormat = "atb-duel.host-transcript.v1";

    private readonly object _gate = new();
    private readonly HostContentRuntime _content;
    private readonly bool _fixtureMode;
    private readonly bool _hotSeat;
    private readonly List<HostTranscriptOperation> _transcript = [];
    private bool _replaying;
    private bool _suppressTranscript;
    private AuthoritySession? _session;
    private PreparationSession? _preparation;
    private ulong _seed = DefaultSeed;
    private int _intentCounter;
    private string? _aiNote;
    private string? _draftId;
    private PlayerSide _activeSeat = PlayerSide.Player0;

    public LocalDuelService(HostContentRuntime content, bool fixtureMode = false, bool hotSeat = false, ulong? initialSeed = null)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _fixtureMode = fixtureMode;
        _hotSeat = hotSeat;
        _seed = initialSeed ?? DefaultSeed;
        if (_fixtureMode)
        {
            _session = BuildSession(_seed);
            if (!_hotSeat)
            {
                DriveAi();
            }
        }
        else
        {
            _preparation = PreparationSession.Create(content.Document, _seed);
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
            _activeSeat = PlayerSide.Player0;
            _transcript.Clear();
            if (_fixtureMode)
            {
                _session = BuildSession(nextSeed);
                _preparation = null;
                if (!_hotSeat)
                {
                    DriveAi();
                }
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
            var seat = _activeSeat;
            var envelope = new IntentEnvelope
            {
                IntentId = $"host-{SeatTag(seat)}-{++_intentCounter}",
                ApiVersion = AtbDuelApi.Version,
                Kind = request.Kind,
                ExpectedRevision = session.Revision,
                PlayerSlot = seat,
                Plan = request.Plan,
                UnitId = request.UnitId,
                NewTarget = request.NewTarget,
            };
            var ack = session.SubmitIntent(seat, envelope);
            if (ack.Accepted)
            {
                RecordIntent(seat, request.Kind, request.Plan, request.UnitId, request.NewTarget);
                _draftId = null;
                if (!_hotSeat && !_replaying)
                {
                    DriveAi();
                }
            }

            return new HostIntentResponse(ack, Snapshot());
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
            // While a hot-seat handoff is pending, the previous seat's private replay must not be
            // exportable through the device; only the public spectator replay is returned.
            var spectator = session.GetView(ViewerScope.Spectator);
            var publicPending = spectator.Battle.Units.FirstOrDefault(
                unit => unit.UnitId == spectator.Battle.PendingUnitId);
            var viewer = _hotSeat && publicPending is not null && publicPending.Side != _activeSeat
                ? ViewerScope.Spectator
                : SeatViewer(_activeSeat);
            return new HostReplayExportDto(
                "atb-duel.readonly-replay.v1",
                true,
                AtbDuelApi.Version,
                _content.Document.ContentVersion,
                session.ExportProjectedReplay(viewer));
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
                    return MapDraftResult(operation, session.OpenActionDraft(_activeSeat));

                case HostDraftOperation.AppendStep:
                    return MapDraftResult(
                        operation,
                        session.TryAppendActionDraftStep(_activeSeat, draftId!, request.Step!));

                case HostDraftOperation.Rollback:
                    if (request.Depth is not { } depth)
                    {
                        return Reject(operation, HostDraftRejectCode.MalformedRequest);
                    }

                    return MapDraftResult(
                        operation,
                        session.RollbackActionDraft(_activeSeat, draftId!, depth));

                case HostDraftOperation.Cancel:
                    var cancelled = session.CancelActionDraft(_activeSeat, draftId!);
                    if (cancelled.Accepted)
                    {
                        _draftId = null;
                    }

                    return MapDraftResult(operation, cancelled);

                case HostDraftOperation.View:
                    var view = session.GetActionDraftView(_activeSeat, draftId!);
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
                _activeSeat = PlayerSide.Player0;
                // Preparation is deliberately controller-agnostic (both seats are external humans).
                // The default local PvE host binds Player1 to the deterministic baseline AI; the
                // opt-in hot-seat mode keeps Player1 as a second external human seat.
                if (!_hotSeat)
                {
                    _session.RebindController(PlayerSide.Player1, new BaselineAiController("pve-ai-p1"));
                }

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

            if (result.Accepted)
            {
                RecordPrep(operation, request);
            }

            return new HostPreparationResponse(operation, result.Accepted, result.Reject, null, Snapshot());
        }
    }

    /// <summary>Export the accepted-command transcript for the current started battle.</summary>
    public HostTranscriptDto ExportTranscript()
    {
        lock (_gate)
        {
            if (_fixtureMode)
            {
                throw new InvalidOperationException("Transcript export is not available in fixture mode.");
            }

            var session = RequireBattleSession();
            var meta = _content.ToMeta();
            return new HostTranscriptDto(
                TranscriptFormat,
                AtbDuelApi.Version,
                meta.ContentVersion,
                _content.ContentHash,
                _seed,
                _hotSeat,
                _transcript.ToArray(),
                session.ExportReplayDigest());
        }
    }

    /// <summary>
    /// Rebuild the battle from an accepted-command transcript. Every command is replayed through
    /// the ordinary public preparation/intent pipeline on fresh state; the final kernel digest
    /// must match, otherwise the import is rejected and the live session is left untouched.
    /// </summary>
    public HostStateDto ImportTranscript(HostTranscriptDto transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        lock (_gate)
        {
            if (_fixtureMode)
            {
                throw new InvalidOperationException("Transcript import is not available in fixture mode.");
            }

            if (!string.Equals(transcript.Format, TranscriptFormat, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unsupported transcript format '{transcript.Format}'.");
            }

            if (!string.Equals(transcript.ApiVersion, AtbDuelApi.Version, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Transcript API version '{transcript.ApiVersion}' does not match host '{AtbDuelApi.Version}'.");
            }

            var meta = _content.ToMeta();
            if (!string.Equals(transcript.ContentVersion, meta.ContentVersion, StringComparison.Ordinal)
                || !string.Equals(transcript.ContentHash, _content.ContentHash, StringComparison.Ordinal))
            {
                throw new ArgumentException("Transcript content version/hash does not match this host.");
            }

            if (transcript.HotSeat != _hotSeat)
            {
                throw new ArgumentException(
                    $"Transcript was recorded with hotSeat={transcript.HotSeat}, but this host is hotSeat={_hotSeat}.");
            }

            if (transcript.Operations is null)
            {
                throw new ArgumentException("Transcript operations are required.");
            }

            var replay = new LocalDuelService(_content, fixtureMode: false, _hotSeat, transcript.Seed)
            {
                _replaying = true,
                _suppressTranscript = true,
            };
            try
            {
                for (var index = 0; index < transcript.Operations.Count; index++)
                {
                    var operation = transcript.Operations[index]
                        ?? throw new ArgumentException($"Transcript operation {index} is null.");
                    ReplayOperation(replay, operation, index);
                }

                var replayed = replay._session
                    ?? throw new InvalidOperationException("Transcript did not reach a battle session.");
                var digest = replayed.ExportReplayDigest();
                if (!string.Equals(digest, transcript.Digest, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Transcript digest mismatch: reconstructed battle differs from the recording.");
                }

                _session?.Dispose();
                _session = replay._session;
                _preparation = replay._preparation;
                _seed = replay._seed;
                _activeSeat = replay._activeSeat;
                _intentCounter = 0;
                _draftId = null;
                _aiNote = null;
                _transcript.Clear();
                _transcript.AddRange(transcript.Operations);
                replay._session = null;
                replay._preparation = null;
                return Snapshot();
            }
            catch
            {
                replay._session?.Dispose();
                replay._session = null;
                throw;
            }
        }
    }

    private static void ReplayOperation(LocalDuelService replay, HostTranscriptOperation operation, int index)
    {
        switch (operation.Op)
        {
            case "prep.setSlot":
                RequirePreparation(replay, operation, index);
                RequireAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.SetSlot,
                        Revision = replay._preparation!.Revision,
                        SlotIndex = operation.SlotIndex,
                        Selection = operation.Selection,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.clearSlot":
                RequirePreparation(replay, operation, index);
                RequireAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.ClearSlot,
                        Revision = replay._preparation!.Revision,
                        SlotIndex = operation.SlotIndex,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "prep.lock":
                RequirePreparation(replay, operation, index);
                RequireAccepted(
                    replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.Lock,
                        Revision = replay._preparation!.Revision,
                    }).Accepted,
                    operation,
                    index);
                break;
            case "handoff":
                if (replay._session is null)
                {
                    throw new InvalidOperationException($"Transcript operation {index} (handoff) precedes battle start.");
                }

                replay.Handoff();
                break;
            case "intent":
                if (operation.Seat is not { } seat || operation.Kind is not { } kind)
                {
                    throw new InvalidOperationException($"Transcript intent operation {index} is missing seat or kind.");
                }

                if (replay._session is null)
                {
                    if (kind != IntentKind.BeginBattle)
                    {
                        throw new InvalidOperationException($"Transcript operation {index} requires a started battle.");
                    }

                    RequirePreparation(replay, operation, index);
                    var began = replay.ApplyPreparation(new HostPreparationRequest
                    {
                        Operation = HostPreparationOperation.BeginBattle,
                        Revision = replay._preparation!.Revision,
                    });
                    RequireAccepted(began.Accepted && began.Ack?.Accepted == true, operation, index);
                    break;
                }

                var ack = replay._session.SubmitIntent(seat, new IntentEnvelope
                {
                    IntentId = $"replay-{index}",
                    ApiVersion = AtbDuelApi.Version,
                    Kind = kind,
                    ExpectedRevision = replay._session.Revision,
                    PlayerSlot = seat,
                    Plan = operation.Plan,
                    UnitId = operation.UnitId,
                    NewTarget = operation.NewTarget,
                });
                RequireAccepted(ack.Accepted, operation, index);
                break;
            default:
                throw new ArgumentException($"Unknown transcript operation '{operation.Op}' at {index}.");
        }
    }

    private static void RequirePreparation(LocalDuelService replay, HostTranscriptOperation operation, int index)
    {
        if (replay._preparation is null)
        {
            throw new InvalidOperationException($"Transcript operation {index} ({operation.Op}) requires the preparation stage.");
        }
    }

    private static void RequireAccepted(bool accepted, HostTranscriptOperation operation, int index)
    {
        if (!accepted)
        {
            throw new InvalidOperationException($"Transcript operation {index} ({operation.Op}) was rejected during replay.");
        }
    }

    private void RecordPrep(HostPreparationOperation operation, HostPreparationRequest request)
    {
        if (_replaying || _suppressTranscript)
        {
            return;
        }

        var tag = operation switch
        {
            HostPreparationOperation.SetSlot => "prep.setSlot",
            HostPreparationOperation.ClearSlot => "prep.clearSlot",
            HostPreparationOperation.Lock => "prep.lock",
            _ => null,
        };
        if (tag is null)
        {
            return;
        }

        _transcript.Add(new HostTranscriptOperation(
            tag,
            SlotIndex: request.SlotIndex,
            Selection: request.Selection));
    }

    private void RecordIntent(PlayerSide seat, IntentKind kind, ActionPlan? plan, int? unitId, int? newTarget)
    {
        if (_replaying || _suppressTranscript)
        {
            return;
        }

        _transcript.Add(new HostTranscriptOperation(
            "intent",
            Seat: seat,
            Kind: kind,
            Plan: plan,
            UnitId: unitId,
            NewTarget: newTarget));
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
        var view = session.GetActionDraftView(_activeSeat, draftId);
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
            _activeSeat,
            draftId,
            intentId: $"host-{SeatTag(_activeSeat)}-{++_intentCounter}",
            expectedRevision: session.Revision);
        if (ack.Accepted)
        {
            RecordIntent(
                _activeSeat,
                IntentKind.SubmitPlan,
                new ActionPlan { Steps = view.Steps.ToArray() },
                unitId: null,
                newTarget: null);
            _draftId = null;
            if (!_hotSeat && !_replaying)
            {
                DriveAi();
            }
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
                    document.Shapes.Shapes.Select(shape => new HostShapeDto(shape.Id.Value, shape.Name)).ToArray()),
                null,
                null,
                _hotSeat,
                _activeSeat,
                null);
        }

        var session = _session;
        // Hot-seat privacy boundary: while the pending actor belongs to the other seat, the
        // device is being handed over. Return only the public spectator snapshot (no owner
        // domain, draft, order readout, private event stream or actions of the previous seat)
        // until that seat explicitly takes over through /api/handoff.
        var spectator = session.GetView(ViewerScope.Spectator);
        var publicPending = spectator.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == spectator.Battle.PendingUnitId);
        if (_hotSeat && publicPending is not null && publicPending.Side != _activeSeat)
        {
            return new HostStateDto(
                spectator,
                session.GetEventsAfter(ViewerScope.Spectator, 0),
                false,
                _seed,
                _aiNote,
                null,
                null,
                null,
                [],
                null,
                true,
                _activeSeat,
                publicPending.Side);
        }

        var viewer = SeatViewer(_activeSeat);
        var view = session.GetView(viewer);
        var events = session.GetEventsAfter(viewer, 0);
        var pending = view.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == view.Battle.PendingUnitId);
        var awaitingHuman = view.Status == AuthoritySessionStatus.Active
            && pending is not null
            && pending.Side == _activeSeat;
        var digest = view.Status == AuthoritySessionStatus.Completed
            ? session.ExportReplayDigest()
            : null;
        var draft = _draftId is null
            ? null
            : session.GetActionDraftView(_activeSeat, _draftId);
        if (draft is null)
        {
            _draftId = null;
        }

        var candidates = awaitingHuman
            ? session.GetActionCandidates(_activeSeat)
            : Array.Empty<AuthorityActionCandidate>();
        var preview = awaitingHuman && draft is { Depth: > 0 }
            ? session.PreviewActionPlan(
                _activeSeat,
                new ActionPlan { Steps = draft.Steps.ToArray() })
            : null;
        return new HostStateDto(
            view,
            events,
            awaitingHuman,
            _seed,
            _aiNote,
            digest,
            draft,
            null,
            candidates,
            preview,
            _hotSeat,
            _activeSeat,
            pending?.Side);
    }

    /// <summary>
    /// Local hot-seat device handoff. The pending seat is taken from the authoritative battle
    /// view, never from a browser-supplied identity; the private draft id is dropped so the next
    /// seat starts clean. No-op when there is no pending actor.
    /// </summary>
    public HostStateDto Handoff()
    {
        lock (_gate)
        {
            if (_hotSeat && _session is not null)
            {
                var spectator = _session.GetView(ViewerScope.Spectator);
                var pending = spectator.Battle.Units.FirstOrDefault(
                    unit => unit.UnitId == spectator.Battle.PendingUnitId);
                if (pending is not null && pending.Side != _activeSeat)
                {
                    _activeSeat = pending.Side;
                    _draftId = null;
                    if (!_replaying && !_suppressTranscript)
                    {
                        _transcript.Add(new HostTranscriptOperation("handoff"));
                    }
                }
            }

            return Snapshot();
        }
    }

    private static ViewerScope SeatViewer(PlayerSide seat)
        => seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private static string SeatTag(PlayerSide seat)
        => seat == PlayerSide.Player0 ? "p0" : "p1";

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
        session.BindController(
            PlayerSide.Player1,
            _hotSeat
                ? new LocalHumanController("local-p1")
                : new BaselineAiController("pve-ai-p1"));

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
                OutputKind: ProducerOutputKind.EmptyJar,
                AmountPerCycle: 1,
                BufferCapacity: 2,
                Shape: Wood,
                Liquid: LiquidKind.Empty),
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

        // The built-in single-player fixture follows the same default loadout as content roles:
        // one empty-jar producer plus one loose-liquid producer with the same cadence.
        var looseLiquid = session.CreateProducer(
            unitId,
            new ProducerModuleDefinition(
                $"producer-liquid-{unitId}",
                world.Producer.IntervalTicks,
                ProducerOutputKind.Liquid,
                world.Producer.AmountPerCycle,
                world.Producer.BufferCapacity,
                null,
                world.Liquid));
        RequireInstall(session.InstallModule(unitId, looseLiquid.Id.Value), "loose-liquid-producer", unitId);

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

            if (invocation.Intent is { } aiIntent)
            {
                RecordIntent(PlayerSide.Player1, aiIntent.Kind, aiIntent.Plan, aiIntent.UnitId, aiIntent.NewTarget);
            }
        }

        _aiNote = "AI loop bound reached.";
    }
}

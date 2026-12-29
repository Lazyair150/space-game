using System.Diagnostics;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 本地 Host 会话协调器，负责当前准备/战斗会话、活动席位绑定以及 Host 命令分发。
/// 固定测试阵容由 <see cref="HostFixtureFactory"/> 构建，热座隐私投影由
/// <see cref="HostStateSnapshotter"/> 负责，已接受命令的转录由 <see cref="HostTranscript"/> 管理。
/// 所有状态访问均由 <see cref="_gate"/> 串行保护。
/// </summary>
public sealed class LocalDuelService : IDisposable
{
    public const string FixtureModeEnvironmentVariable = "ATBDUEL_HOST_FIXTURE_MODE";
    public const string HotSeatModeEnvironmentVariable = "ATBDUEL_HOST_HOTSEAT";
    public const string TranscriptFormat = "atb-duel.host-transcript.v1";

    private const ulong DefaultSeed = 20261218UL;

    private readonly object _gate = new();
    private readonly HostContentRuntime _content;
    private readonly ICharacterDomainBackendFactory _backendFactory;
    private readonly bool _fixtureMode;
    private readonly bool _hotSeat;
    private PlayerCharacterCollectionStore _characterCollection;
    /// <summary>
    /// 库存档案释放所有权：创建独立 Store 的服务拥有释放责任；Reset 候选共享活动 Store，
    /// 不拥有释放责任；ImportTranscript 候选在 AdoptSessionFrom 成功后将所有权转移给活动服务。
    /// </summary>
    private bool _ownsCharacterCollection;
    private bool _disposed;
    private readonly HostTranscript _transcript = new();
    private readonly HostIntentCommandLedger _intentCommands = new();
    private AuthoritySession? _session;
    private PreparationSession? _preparation;
    private HostConceptSelection _concepts = HostConceptCatalog.Default;
    private ulong _seed = DefaultSeed;
    private int _intentCounter;
    private string? _aiNote;
    private string? _draftId;
    private PlayerSide _activeSeat = PlayerSide.Player0;

    public LocalDuelService(HostContentRuntime content, bool fixtureMode = false, bool hotSeat = false, ulong? initialSeed = null, bool suppressCollectionWrites = false, ICharacterDomainBackendFactory? backendFactory = null)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _backendFactory = backendFactory ?? throw new ArgumentNullException(nameof(backendFactory));
        _fixtureMode = fixtureMode;
        _hotSeat = hotSeat;
        _characterCollection = new PlayerCharacterCollectionStore(content.Document, persistent: !_fixtureMode, suppressWrites: suppressCollectionWrites);
        _ownsCharacterCollection = true;
        _seed = initialSeed ?? DefaultSeed;
        try
        {
            if (_fixtureMode)
            {
                _session = HostFixtureFactory.BuildSession(content, _seed, _hotSeat, NextFixtureIntentId, _backendFactory);
                if (!_hotSeat)
                {
                    DriveAi();
                }
            }
            else
            {
                _preparation = CreatePreparation();
                RestoreSkillInventories();
            }
        }
        catch
        {
            // Construction transfers ownership of the archive lock to this service.
            // If session/preparation initialization fails, release it before propagating
            // the original exception so a failed Host startup cannot strand the archive.
            DisposeSessionSafely(_session);
            _session = null;
            _preparation = null;
            if (_ownsCharacterCollection)
            {
                _ownsCharacterCollection = false;
                DisposeCollectionSafely(_characterCollection);
            }
            throw;
        }
    }

    /// <summary>
    /// Build a reset candidate without opening, loading, or writing a second player collection.
    /// The existing collection is shared read-only until the candidate is committed.
    /// </summary>
    private LocalDuelService(LocalDuelService source, ulong seed)
    {
        _content = source._content;
        _backendFactory = source._backendFactory;
        _fixtureMode = source._fixtureMode;
        _hotSeat = source._hotSeat;
        _characterCollection = source._characterCollection;
        _ownsCharacterCollection = false;
        _seed = seed;
        _concepts = HostConceptCatalog.Default;
        _activeSeat = PlayerSide.Player0;

        _transcript.BeginReplay();
        try
        {
            if (_fixtureMode)
            {
                _session = HostFixtureFactory.BuildSession(_content, seed, _hotSeat, NextFixtureIntentId, _backendFactory);
                if (!_hotSeat)
                {
                    DriveAi();
                }
            }
            else
            {
                _preparation = CreatePreparation();
                RestoreSkillInventories();
            }
        }
        catch
        {
            DisposeSessionSafely(_session);
            _session = null;
            throw;
        }
        finally
        {
            _transcript.EndReplay();
        }
    }

    /// <summary>
    /// 使用已验证的回放会话替换当前实时会话。仅在转录最终内核摘要匹配后调用，
    /// 此时才能确认候选会话可安全接管，原实时会话可以释放。
    /// 
    /// </summary>
    private void AdoptSessionFrom(LocalDuelService replay)
    {
        ArgumentNullException.ThrowIfNull(replay);
        // Persist the verified candidate before releasing the current live session.
        // A protected archive or file-write failure must leave the active session usable.
        replay._characterCollection.ResumePersistence();
        var previousSession = _session;
        var previousCollection = _characterCollection;
        var previousOwnsCollection = _ownsCharacterCollection;
        _session = replay._session;
        _preparation = replay._preparation;
        _concepts = replay._concepts;
        _characterCollection = replay._characterCollection;
        _ownsCharacterCollection = replay._ownsCharacterCollection;
        _seed = replay._seed;
        _activeSeat = replay._activeSeat;
        _intentCounter = replay._intentCounter;
        _draftId = replay._draftId;
        _aiNote = null;
        _intentCommands.Clear();
        replay._session = null;
        replay._preparation = null;
        replay._ownsCharacterCollection = false;
        // The new session is already authoritative. Retired-resource cleanup must not
        // turn a successful adoption into an apparent failed import.
        DisposeSessionSafely(previousSession);
        if (previousOwnsCollection)
            DisposeCollectionSafely(previousCollection);
    }

    private long PreparationRevision
        => _preparation?.Revision
           ?? throw new InvalidOperationException("Preparation stage is not active.");

    public HostStateDto GetState()
    {
        lock (_gate)
        {
            return Snapshot();
        }
    }

    public HostStateDto GetSpectatorState()
    {
        lock (_gate)
        {
            if (_session is null)
            {
                throw new InvalidOperationException("A spectator battle view is available only after the battle has started.");
            }

            return HostStateSnapshotter.SnapshotSpectator(CurrentState());
        }
    }

    public HostStateDto Reset(ulong? seed)
    {
        lock (_gate)
        {
            var nextSeed = seed ?? DefaultSeed;
            using var candidate = new LocalDuelService(this, nextSeed);

            // Materialize the response before changing the live references. Projection failures
            // are candidate-build failures too, and must not leave a half-reset service.
            var nextState = candidate.Snapshot();
            // Stage every allocation before changing live references. The transcript swap
            // below is a reference assignment and must not fail after the session commit.
            var emptyTranscript = new List<HostTranscriptOperation>();
            var previousSession = _session;

            _session = candidate._session;
            _preparation = candidate._preparation;
            _concepts = candidate._concepts;
            _seed = candidate._seed;
            _intentCounter = candidate._intentCounter;
            _activeSeat = candidate._activeSeat;
            _draftId = candidate._draftId;
            _aiNote = candidate._aiNote;
            _transcript.ReplaceOperations(emptyTranscript);
            _intentCommands.Clear();

            candidate._session = null;
            candidate._preparation = null;

            // The new state is already authoritative; disposing the previous session must
            // never happen before the candidate has been fully constructed and adopted.
            DisposeSessionSafely(previousSession);
            return nextState;
        }
    }

    public HostWriteResponse CreateCharacter(HostCharacterCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelCharacterUseCases.CreateCharacter(
                request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
        }
    }

    public HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelCharacterUseCases.UpdateCharacterProfile(
                request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
        }
    }

    public HostWriteResponse CreateWeaponInstance(HostWeaponInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.CreateWeaponInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.UpdateWeaponProfile(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse DeleteWeaponInstance(HostWeaponInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.DeleteWeaponInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse CreateArmorInstance(HostArmorInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.CreateArmorInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse UpdateArmorProfile(HostArmorProfileUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.UpdateArmorProfile(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse DeleteArmorInstance(HostArmorInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.DeleteArmorInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostWriteResponse CreateSkillInstance(HostSkillInstanceCreateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.CreateSkillInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot, _content.Document.Skills);
    }

    public HostWriteResponse DeleteSkillInstance(HostSkillInstanceDeleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            return LocalDuelEquipmentUseCases.DeleteSkillInstance(request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
    }

    public HostStateDto TransferSkillInstance(HostSkillInstanceTransferRequest request)
        => throw new InvalidOperationException("Skill inventory is seat-owned. Install or uninstall the skill instance instead of transferring it between characters.");


    public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelCharacterUseCases.TransferCharacter(
                request, _preparation, _characterCollection, _transcript, ActivePreparationSeat, Snapshot);
        }
    }



    public HostIntentResponse Submit(HostIntentRequest request) => SubmitForSeat(_activeSeat, request);

    /// <summary>
    /// 将指定 Host 席位的意图统一提交到 Authority 意图处理路径。
    /// 普通浏览器请求始终使用 <see cref="_activeSeat"/>；转录回放与确定性 AI 驱动
    /// 则通过此重载传入记录席位或当前驱动席位。
    /// </summary>
    private HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var session = RequireBattleSession();
            if (_intentCommands.TryResolve(seat, request, session.Revision, Snapshot, out var replayed))
                return replayed;

            var response = LocalDuelBattleUseCases.Submit(
                session,
                seat,
                _hotSeat,
                _activeSeat,
                request,
                _transcript,
                () => $"host-{SeatTag(seat)}-{++_intentCounter}",
                draftId => _draftId = draftId,
                DriveAi,
                Snapshot);
            _intentCommands.Record(seat, request, response.Ack);
            return response;
        }
    }

    /// <summary>
    /// 导出拥有者可见的完整只读回放，包含初始视图、投影事件和当前视图。
    /// 使用与实时状态相同的 Authority 投影器，确保对手私有资源域不会进入导出内容。
    /// 返回值仅包含回放数据；Host 不通过此接口导入或恢复会话。
    /// </summary>
    public HostReplayExportDto ExportReadOnlyReplay()
    {
        lock (_gate)
        {
            return HostReadOnlyReplayExporter.Export(
                RequireBattleSession(),
                _concepts,
                _transcript,
                _content,
                CurrentState());
        }
    }

    /// <summary>
    /// 向本地页面开放 Authority 的拥有者私有行动草稿能力。根据 ADR-0006，
    /// Host 不依赖 Transport；此适配层自行绑定活动席位并映射 Authority 的结构化拒绝结果，
    /// 不负责评估行动，也不直接修改规则状态。
    /// </summary>
    public HostDraftResponse ApplyDraft(HostDraftRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelBattleUseCases.ApplyDraft(
                request,
                RequireBattleSession(),
                _activeSeat,
                _draftId,
                draftId => _draftId = draftId,
                MapDraftResult,
                Reject,
                (operation, draftId) => ConfirmDraft(operation, draftId),
                Snapshot);
        }
    }

    private PreparationSession CreatePreparation()
        => PreparationSession.Create(
            _content.Document,
            _seed,
            _concepts.Battlefield,
            _concepts.Protocol,
            _concepts.PhaseGraph,
            _concepts.Tempo,
            _concepts.Visibility,
            _concepts.RuleSet,
            _backendFactory);

    /// <summary>
    /// 在战斗开始前替换一个或多个环境/规则概念；未提供的槽位保持当前概念不变。
    /// 系统会基于新概念重建准备会话，并重放此前已接受的准备命令。
    /// 若原准备内容不再兼容（例如将三人阵容放入 1v1 场地），
    /// 则拒绝请求且不触碰实时会话。
    /// </summary>
    public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelPreparationUseCases.ApplyConcepts(
                request,
                _preparation,
                _concepts,
                _transcript,
                RebuildPreparation,
                preparation => _preparation = preparation,
                concepts => _concepts = concepts,
                Snapshot);
        }
    }

    private PreparationSession RebuildPreparation(
        HostConceptSelection selection,
        IReadOnlyList<HostTranscriptOperation> operations)
        => LocalDuelTranscriptReplayer.RebuildPreparation(new ReplayTarget(this), selection, operations);

    /// <summary>
    /// 将 Host 准备命令应用到 Authority 准备会话。
    /// 操作席位始终由 Authority 当前阶段推导，不接受浏览器提交的身份信息。
    /// </summary>
    public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelPreparationUseCases.ApplyPreparation(
                request,
                _preparation,
                _hotSeat,
                _characterCollection,
                _transcript,
                Snapshot,
                PreparationReject,
                session => _session = session,
                seat => _activeSeat = seat,
                preparation => _preparation = preparation,
                draftId => _draftId = draftId,
                note => _aiNote = note,
                Submit);
        }
    }

    /// <summary>导出当前已开始战斗的已接受命令转录。</summary>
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
            return _transcript.Export(
                TranscriptFormat,
                AtbDuelApi.Version,
                meta.ContentVersion,
                _content.ContentHash,
                _seed,
                _hotSeat,
                session.ExportReplayDigest());
        }
    }

    /// <summary>
    /// 根据已接受命令转录重建战斗。格式、API、内容和运行模式校验均在触碰实时状态前完成；
    /// 随后通过公开 Host 命令入口执行回放，
    /// 并要求最终内核摘要与原记录一致。
    /// </summary>
    public HostStateDto ImportTranscript(HostTranscriptDto transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        lock (_gate)
        {
            return LocalDuelReplayUseCases.ImportTranscript(
                transcript,
                _fixtureMode,
                _hotSeat,
                _content,
                TranscriptFormat,
                replay => new LocalDuelService(
                    _content,
                    fixtureMode: false,
                    hotSeat: replay.HotSeat,
                    initialSeed: replay.Seed,
                    suppressCollectionWrites: true,
                    backendFactory: _backendFactory),
                replay => replay._transcript.BeginReplay(),
                (replay, operations) => replay.RestoreStartingCollectionState(operations),
                ReplayTranscriptOperation,
                replay => replay._session?.ExportReplayDigest(),
                AdoptSessionFrom,
                operations => _transcript.ReplaceOperations(operations),
                replay => replay._transcript.EndReplay(),
                replay => replay.Snapshot());
        }
    }

    /// <summary>
    /// 将隔离的回放库存回退到转录中角色与技能库存变更发生之前的状态。
    /// 预检期间绝不修改实时库存。
    /// </summary>
    private void RestoreStartingCollectionState(IReadOnlyList<HostTranscriptOperation> operations)
        => LocalDuelTranscriptReplayer.RestoreStartingCollectionState(new ReplayTarget(this), operations);

    private static void ReplayTranscriptOperation(
        LocalDuelService replay,
        HostTranscriptOperation operation,
        int index)
        => LocalDuelTranscriptReplayer.ReplayTranscriptOperation(new ReplayTarget(replay), operation, index);

    private static void DisposeSessionSafely(AuthoritySession? session)
    {
        if (session is null) return;
        try
        {
            session.Dispose();
        }
        catch (Exception exception)
        {
            Trace.TraceError("Failed to dispose a retired Authority session: {0}", exception);
        }
    }

    private static void DisposeCollectionSafely(PlayerCharacterCollectionStore collection)
    {
        try
        {
            collection.Dispose();
        }
        catch (Exception exception)
        {
            Trace.TraceError("Failed to release a retired player collection archive lock: {0}", exception);
        }
    }

    public void Dispose()
    {
        // Serialize shutdown with every public operation. Dispose may be called by the
        // host lifetime and by candidate-session cleanup; it must be safe to call twice.
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            DisposeSessionSafely(_session);
            _session = null;
            _preparation = null;
            if (_ownsCharacterCollection)
            {
                _ownsCharacterCollection = false;
                DisposeCollectionSafely(_characterCollection);
            }
        }
    }

    /// <summary>
    /// 本地热座设备交接。待操作席位来自 Authority 战斗视图，绝不使用浏览器提交的身份；
    /// 同时清除私有草稿标识，确保下一席位从干净状态开始。
    /// 当前没有待操作单位时不执行交接。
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
                    _transcript.RecordHandoff();
                }
            }

            return Snapshot();
        }
    }

    private HostStateDto Snapshot()
    {
        var (state, effectiveDraftId) = HostStateSnapshotter.Snapshot(CurrentState());
        _draftId = effectiveDraftId;
        if (_preparation is not null && _preparation.Stage is (PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1))
        {
            var owner = ActivePreparationSeat();
            state = state with
            {
                CharacterCollection = new HostCharacterCollectionDto(owner, _characterCollection.GetFor(owner), _characterCollection.GetWeaponsFor(owner), _characterCollection.LoadWarning, _characterCollection.GetArmorsFor(owner)),
            };
        }
        return state;
    }

    private void RestoreSkillInventories() => RestoreSkillInventories(_preparation, _characterCollection);

    private static void RestoreSkillInventories(
        PreparationSession? preparation,
        PlayerCharacterCollectionStore collection)
    {
        if (preparation is null)
            return;

        foreach (var seat in new[] { PlayerSide.Player0, PlayerSide.Player1 })
        {
            foreach (var character in collection.GetFor(seat))
            {
                if (character.Profile is not null)
                    preparation.RegisterCharacterProfile(seat, character.CharacterInstanceId, character.RoleId, character.Profile);
            }
            foreach (var weapon in collection.GetWeaponInventory(seat).Instances)
                preparation.RegisterWeaponProfile(seat, weapon.Id.Value, weapon.Definition, weapon.Profile);
            foreach (var armor in collection.GetArmorInventory(seat).Instances)
                preparation.RegisterArmorProfile(seat, armor.Id.Value, armor.Definition, armor.Profile);
            preparation.RestoreSkillInventory(seat, collection.GetSkillInventory(seat));
        }
    }

    private PlayerSide ActivePreparationSeat()
        => _preparation?.Stage switch
        {
            PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
            PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
            _ => throw new InvalidOperationException("There is no active preparation seat."),
        };


    private HostSessionState CurrentState()
        => new(_content, _session, _preparation, _seed, _aiNote, _draftId, _activeSeat, _hotSeat, _concepts);

    private AuthoritySession RequireBattleSession()
        => _session ?? throw new InvalidOperationException("Battle has not started; complete preparation first.");

    private HostDraftResponse ConfirmDraft(HostDraftOperation operation, string draftId)
        => LocalDuelBattleUseCases.ConfirmDraft(
            operation,
            draftId,
            RequireBattleSession(),
            _activeSeat,
            _hotSeat,
            _transcript,
            () => $"host-{SeatTag(_activeSeat)}-{++_intentCounter}",
            value => _draftId = value,
            Reject,
            DriveAi,
            Snapshot);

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

    private static string SeatTag(PlayerSide seat)
        => seat == PlayerSide.Player0 ? "p0" : "p1";

    private string NextFixtureIntentId() => $"host-begin-{++_intentCounter}";

    /// <summary>
    /// 通过与其他控制器相同的 InvokeController → SubmitIntent 路径驱动 AI。
    /// 当 AI 进入等待状态（通常表示轮到人类单位）或会话不再处于 Active 状态时停止。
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
                _transcript.RecordIntent(PlayerSide.Player1, aiIntent.Kind, aiIntent.Plan, aiIntent.UnitId, aiIntent.NewTarget);
            }
        }

        _aiNote = "AI loop bound reached.";
    }

    /// <summary>
    /// Narrow adapter lets the single transcript replayer operate on a candidate service
    /// without making the public LocalDuelService expose its internal replay port.
    /// </summary>
    private sealed class ReplayTarget(LocalDuelService service) : IHostReplayTarget
    {
        public HostConceptSelection Concepts
        {
            get => service._concepts;
            set => service._concepts = value;
        }

        public HostContentRuntime Content => service._content;

        public PlayerCharacterCollectionStore Collection
        {
            get => service._characterCollection;
            set => service._characterCollection = value;
        }

        public PreparationSession? Preparation
        {
            get => service._preparation;
            set => service._preparation = value;
        }

        public AuthoritySession? Session => service._session;
        public bool HotSeat => service._hotSeat;
        public PlayerSide ActiveSeat => service._activeSeat;
        public long PreparationRevision => service.PreparationRevision;
        public PlayerSide ActivePreparationSeat() => service.ActivePreparationSeat();
        public PreparationSession CreatePreparation() => service.CreatePreparation();

        public void RestoreSkillInventories(
            PreparationSession? preparation,
            PlayerCharacterCollectionStore collection)
            => LocalDuelService.RestoreSkillInventories(preparation, collection);

        public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request)
            => service.ApplyConcepts(request);

        public HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
            => service.UpdateCharacterProfile(request);

        public HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
            => service.UpdateWeaponProfile(request);

        public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request)
            => service.TransferCharacter(request);

        public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
            => service.ApplyPreparation(request);

        public HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request)
            => service.SubmitForSeat(seat, request);

        public HostStateDto Handoff() => service.Handoff();
    }

}

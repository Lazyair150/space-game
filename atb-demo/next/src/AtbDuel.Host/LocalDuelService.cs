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
public sealed partial class LocalDuelService : IDisposable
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
    private readonly HostTranscript _transcript = new();
    private readonly Dictionary<string, HostIntentReceipt> _intentReceipts = new(StringComparer.Ordinal);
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
            _session?.Dispose();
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
        _intentReceipts.Clear();
        _draftId = null;
        _aiNote = null;
        replay._session = null;
        replay._preparation = null;
        replay._ownsCharacterCollection = false;
        previousSession?.Dispose();
        if (previousOwnsCollection)
            previousCollection.Dispose();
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
            var previousSession = _session;

            _session = candidate._session;
            _preparation = candidate._preparation;
            _concepts = candidate._concepts;
            _seed = candidate._seed;
            _intentCounter = candidate._intentCounter;
            _intentReceipts.Clear();
            _activeSeat = candidate._activeSeat;
            _draftId = candidate._draftId;
            _aiNote = candidate._aiNote;
            _transcript.ReplaceOperations(Array.Empty<HostTranscriptOperation>());

            candidate._session = null;
            candidate._preparation = null;

            // The new state is already authoritative; disposing the previous session must
            // never happen before the candidate has been fully constructed and adopted.
            previousSession?.Dispose();
            return nextState;
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
        _preparation = null;
        if (_ownsCharacterCollection)
        {
            _ownsCharacterCollection = false;
            _characterCollection.Dispose();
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

}

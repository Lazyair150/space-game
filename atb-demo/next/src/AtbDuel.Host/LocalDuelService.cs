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

public sealed record HostStateDto(
    PlayerView View,
    IReadOnlyList<ProjectedEvent> Events,
    bool AwaitingHuman,
    ulong Seed,
    string? AiNote,
    string? ReplayDigest);

public sealed record HostIntentResponse(IntentAck Ack, HostStateDto State);

public sealed record HostMetaDto(string ApiVersion, string Title, string Scenario, string Note);

/// <summary>
/// Minimal single-player host session: one local human seat (Player0) vs the deterministic
/// baseline AI (Player1), both on the same AuthoritySession. The host only builds a fixture
/// setup once, forwards human payloads as ordinary intents, and projects Player0's view.
/// It contains no rule logic, no legality checks beyond the authority's own, and no target
/// selection rules; invalid input is rejected by the authority as structured rejections.
/// </summary>
public sealed class LocalDuelService : IDisposable
{
    private const ulong DefaultSeed = 20261218UL;
    private const int HumanUnitId = 1;
    private const int AiUnitId = 2;

    private static readonly ShapeId Wood = new("wood");

    private readonly object _gate = new();
    private AuthoritySession _session;
    private ulong _seed = DefaultSeed;
    private int _intentCounter;
    private string? _aiNote;

    public LocalDuelService()
    {
        _session = BuildSession(DefaultSeed);
        DriveAi();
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
            var previous = _session;
            _seed = seed ?? DefaultSeed;
            _intentCounter = 0;
            _aiNote = null;
            _session = BuildSession(_seed);
            DriveAi();
            previous.Dispose();
            return Snapshot();
        }
    }

    public HostIntentResponse Submit(HostIntentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var envelope = new IntentEnvelope
            {
                IntentId = $"host-p0-{++_intentCounter}",
                ApiVersion = AtbDuelApi.Version,
                Kind = request.Kind,
                ExpectedRevision = _session.Revision,
                PlayerSlot = PlayerSide.Player0,
                Plan = request.Plan,
                UnitId = request.UnitId,
                NewTarget = request.NewTarget,
            };
            var ack = _session.SubmitIntent(PlayerSide.Player0, envelope);
            if (ack.Accepted)
            {
                DriveAi();
            }

            return new HostIntentResponse(ack, Snapshot());
        }
    }

    public void Dispose()
    {
        _session.Dispose();
    }

    private HostStateDto Snapshot()
    {
        var view = _session.GetView(ViewerScope.Player0);
        var events = _session.GetEventsAfter(ViewerScope.Player0, 0);
        var awaitingHuman = view.Status == AuthoritySessionStatus.Active
            && view.Battle.PendingUnitId == HumanUnitId;
        var digest = view.Status == AuthoritySessionStatus.Completed
            ? _session.ExportReplayDigest()
            : null;
        return new HostStateDto(view, events, awaitingHuman, _seed, _aiNote, digest);
    }

    private AuthoritySession BuildSession(ulong seed)
    {
        var setup = new AuthoritySetup
        {
            Seed = seed,
            Units =
            [
                UnitSetup(HumanUnitId, PlayerSide.Player0, cell: 3, baseTick: 2, maxHp: 6, name: "青衫客"),
                UnitSetup(AiUnitId, PlayerSide.Player1, cell: 4, baseTick: 3, maxHp: 6, name: "玄衣客"),
            ],
        };
        var session = AuthoritySession.Create(setup);
        InstallStarterModules(session, HumanUnitId);
        InstallStarterModules(session, AiUnitId);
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
    /// same structure so that PvE and PvP differ only by controller, never by rules.
    /// </summary>
    private static AuthorityUnitSetup UnitSetup(int unitId, PlayerSide side, int cell, int baseTick, int maxHp, string name)
    {
        var role = new RoleCoreDefinition(
            $"role-host-{unitId}",
            name,
            MaxHp: maxHp,
            BaseTick: baseTick,
            WeaponCategories: ["blade"],
            Shape: Wood,
            Liquid: LiquidKind.Yin,
            ResourceZoneInitialCapacity: 6);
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
                Range: 1),
            ReserveWeapon = new DuelWeaponDefinition(
                $"w-{unitId}-reserve",
                "blade",
                TickModifier: 0,
                DamagePerHit: 3,
                HitCount: 1,
                Range: 1),
            Domain = domain,
        };
    }

    private static void InstallStarterModules(AuthoritySession session, int unitId)
    {
        var producer = session.CreateProducer(unitId, new ProducerModuleDefinition(
            $"producer-{unitId}",
            IntervalTicks: 2,
            OutputKind: ProducerOutputKind.Jar,
            AmountPerCycle: 1,
            BufferCapacity: 2,
            Shape: Wood,
            Liquid: LiquidKind.Yin));
        RequireInstall(session.InstallModule(unitId, producer.Id.Value), "producer", unitId);

        var workbench = session.CreateWorkbench(unitId, new WorkbenchModuleDefinition(
            $"workbench-{unitId}",
            Slot: WorkbenchSlot.Main,
            JarCapacity: 6,
            LiquidCapacity: 6,
            MainShapes: [Wood],
            ExtraShapes: [],
            AcceptedLiquids: [LiquidKind.Yin, LiquidKind.Yang],
            StoredLiquidType: LiquidKind.Yin,
            StoredLiquidCount: 0));
        RequireInstall(session.InstallModule(unitId, workbench.Id.Value), "workbench", unitId);

        var order = session.CreateOrder(unitId, new OrderModuleDefinition(
            $"order-{unitId}",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]));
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
        _aiNote = null;
        for (var i = 0; i < 2000; i++)
        {
            if (_session.Status != AuthoritySessionStatus.Active)
            {
                return;
            }

            var invocation = _session.InvokeController(PlayerSide.Player1);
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

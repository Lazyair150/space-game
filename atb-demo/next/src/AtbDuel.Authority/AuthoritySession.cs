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
/// 权威对局运行时（R4.1–R4.6）。负责协调纯确定性内核与
/// 唯一的角色资源域 <see cref="AuthorityDomainStore"/>、统一意图入口、乐观
/// 并发控制、生命周期/隔离机制以及统一投影过滤器。具体职责委托给
/// 专职协作对象（控制器注册表、意图账本、预览分叉、
/// 订单端口、视图构建器）；这些协作对象都不持有独立的权威状态副本。
/// 所有会改变游戏状态的操作都必须作为意图提交；被拒绝或重复的意图
/// 绝不会修改状态、Revision 或事件流。
/// </summary>
public sealed partial class AuthoritySession : IDisposable
{
    private readonly AuthoritySetup _setup;
    private readonly KernelMatch _match;
    private readonly IReadOnlyDictionary<SkillInstanceId, SkillInstance> _skillInstances;
    private readonly SkillLibrary _skillInventory;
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

            // 角色模板是身份与基础种子值的唯一事实来源：
            // 来源可以是内嵌资源域中的角色，也可以是无资源域单位自身的角色；
            // Setup 中不再保留 BaseTick / MaxHp / RoleId / RoleName 的扁平副本。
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
            var defense = ArmorComposition.Evaluate(
                unit.EquippedArmors,
                role.PhysicalArmor,
                role.MagicArmor,
                role.ChannelResistanceBasisPoints);
            _sides[id] = kernelSide;
            _weapons[id] = unit.Weapons;
            // 没有资源域属于合法单位形态：不会创建资源域，也不会生成
            // 模块或订单行动；该角色个体仅是不具备 ResourceSystem。
            var resourceDomain = unit.Domain is null
                ? null
                : CharacterDomain.Create(unit.Domain, unit.BackendFactory ?? setup.BackendFactory ?? throw new InvalidOperationException("A character-domain backend factory must be supplied by the composition root."), unit.LifecycleFactory?.Invoke());
            if (resourceDomain is not null)
            {
                _domains.Add(id, resourceDomain);
            }
            var registry = new SkillInstallationRegistry();
            var (slot1, slot2) = WeaponCompiler.Materialize(unit.Weapons, registry);
            // 即使一个或两个武器槽位为空，角色个体仍始终存在于对局中；
            // 未装备武器是合法状态，不代表角色缺失。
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
            // 强类型 SkillInstanceId 句柄止于内核边界：纯内核只认识
            // 编译后技能 Profile 的中立字符串 ID。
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

    // Freeze shared skill inputs at the authority boundary. Order levels are resolved later
    // than kernel profile compilation, so retaining caller-owned lists would allow drift.
    private static AuthoritySetup FreezeSkillInputs(AuthoritySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup.Skills);
        var skills = setup.Skills.ToDictionary(
            pair => pair.Key,
            pair => FreezeSkillDefinition(pair.Value),
            StringComparer.Ordinal);
        var inventory = setup.SkillInventory is null
            ? null
            : new SkillLibrary(setup.SkillInventory.Instances.Select(FreezeSkillInstance));

        return setup with
        {
            Skills = new System.Collections.ObjectModel.ReadOnlyDictionary<string, SkillDefinition>(skills),
            SkillInventory = inventory,
        };
    }

    private static SkillDefinition FreezeSkillDefinition(SkillDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var tiers = definition.PowerTiers?.Select(tier => tier is null
            ? null!
            : tier with
            {
                Effects = tier.Effects is null ? null : Array.AsReadOnly(tier.Effects.ToArray()),
                SegmentMultipliersBasisPoints = tier.SegmentMultipliersBasisPoints is null
                    ? null
                    : Array.AsReadOnly(tier.SegmentMultipliersBasisPoints.ToArray()),
            }).ToArray();

        return definition with
        {
            PowerTiers = tiers is null ? null : Array.AsReadOnly(tiers),
            ExclusiveRoleIds = definition.ExclusiveRoleIds is null
                ? null
                : Array.AsReadOnly(definition.ExclusiveRoleIds.ToArray()),
        };
    }

    private static SkillInstance FreezeSkillInstance(SkillInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var orders = instance.Orders.Select(order => order with
        {
            Requirements = Array.AsReadOnly(order.Requirements.ToArray()),
        }).ToArray();
        return instance with { Orders = Array.AsReadOnly(orders) };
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
        Install(ResolveAssigned(unit.CharacterSkillInstanceIds, SkillKind.Character), role.Skills, "character");
        Install(ResolveAssigned(unit.CurrentWeaponSkillInstanceIds, SkillKind.Weapon), role.CurrentWeapon?.Skills, "current weapon");
        Install(ResolveAssigned(unit.ReserveWeaponSkillInstanceIds, SkillKind.Weapon), role.ReserveWeapon?.Skills, "reserve weapon");

        IReadOnlyList<SkillInstance> ResolveAssigned(
            IReadOnlyList<SkillInstanceId>? explicitIds,
            SkillKind expectedKind)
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

            if (unit.Domain is not null && unit.BackendFactory is null && setup.BackendFactory is null)
            {
                throw new ArgumentException("A character-domain backend factory must be supplied by the composition root.", nameof(setup));
            }
        }

        return new AuthoritySession(FreezeSkillInputs(setup));
    }

    /// <summary>公开 Revision：仅在外部可观察的权威状态转换时推进。</summary>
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
    /// 在对局开始前替换指定席位绑定的控制器。编译后的准备
    /// 会话默认将双方席位设为外部人类控制；宿主可在提交 BeginBattle 前
    /// 安装确定性对手控制器，而无需改变准备草稿
    /// 或已准备阵容。会话离开 Setup 阶段后拒绝重新绑定。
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

    /// <summary>向已绑定控制器提供其合法投影；仅在明确授权时附带经过审计的窥视信息。</summary>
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
        // Faulted 是不可恢复的隔离终态（ADR-0028）。关闭 Host 时
        // 不得将其重新标记为普通关闭，即使通过 Dispose() 也一样。
        if (_status is not (AuthoritySessionStatus.Closed or AuthoritySessionStatus.Faulted))
        {
            _status = AuthoritySessionStatus.Closed;
        }

        InvalidateActionDraft();
    }

    /// <summary>本地驱动器、控制器、传输层和测试共用的唯一意图入口。</summary>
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

    /// <summary>使用与实时视图相同的投影过滤器导出当前观察者可见的历史。</summary>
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

    /// <summary>权威内部回放日志的确定性摘要（仅供诊断与 Host 使用）。</summary>
    public string ExportReplayDigest() => _match.ExportReplay().FinalDigest;

    public string ExportReplayConfigurationDigest() => _match.ExportReplay().ConfigurationDigest;

    // ---- Host 层组合/配置操作 -----------------------------------------------------------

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

    // ---- 意图处理 ----------------------------------------------------------------------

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

        // 配置在 BeginBattle 时冻结。只将该时刻已安装且启用的订单
        // 推入内核来源注册表；战斗期间不再开放注册。
        // 必须先校验整个批次：RegisterOrderAbility 会追加不可逆的内核
        // 命令；若循环中途才发现无效条目，会在被拒绝的
        // 意图中留下孤立注册，并使后续重试持续被同一条目阻断。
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

        var orderedRegistrations = registrations
            .OrderBy(item => item.Unit)
            .ThenBy(item => item.Order)
            .Select(item => (item.Unit, item.Order))
            .ToArray();
        if (!_match.RegisterOrderAbilities(orderedRegistrations))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
        }

        if (!_match.BeginBattle())
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
        }

        // D1：内核接受 BeginBattle 的时刻就是配置边界。该锁不同于资源域
        // 生命周期冻结：世界 Tick、生产和订单仍会继续；配置不再允许改变。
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
            // CommitFaulted 是不可恢复的隔离终态（ADR-0026），其优先级必须
            // 高于根据内核阶段推导出的普通 Active/Completed 投影。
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
    /// 内核接受跨资源域命令后若发生故障，就会形成无法证明完整性的部分
    /// 提交。此时应隔离实时会话，并继续提供最后一份完整的公开投影，
    /// 只将终态状态改为 Faulted；绝不暴露只接管了一半的资源域。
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
        // 会话状态根据阶段能力推导，而不是比较阶段名称：终态阶段
        // 会结束 Active 或 Paused 会话；进入战斗阶段则激活 Setup 会话。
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

    // ---- 投影 --------------------------------------------------------------------------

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

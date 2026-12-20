using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 资源引用：普通区域，或按身份寻址的 Workbench。
/// P1b 起外部可以直接以 WorkbenchId 作为资源命令的地址；旧 Zone 入口保持兼容。
/// </summary>
internal readonly record struct ResourceRef(Zone? ZoneRef, WorkbenchId? Workbench)
{
    public static ResourceRef FromZone(Zone zone) => new(zone, null);

    public static ResourceRef FromWorkbench(WorkbenchId workbenchId) => new(null, workbenchId);
}

/// <summary>
/// 世界机制：资源区、主工作台区、从工作台区、订单区。
/// 它是运行期状态的唯一公开命令入口：外部调用方只能通过本类修改区/工作台，
/// 拒绝以结构化结果返回，回调期间的写命令会被识别为重入。
/// 区之间没有阀门对象：路线只是订单领域使用的区序列，转移由区自己完成。
/// </summary>
internal sealed partial class World
{
    private int _executionCounter;
    private int _commandDepth;
    private bool _sealed;
    private bool _commitFaulted;
    private WorldTransitionScope? _activeScope;
    private readonly WorldCommitLedger _commitLedger = new();
    private readonly WorldResourceSnapshotCache _resourceSnapshotCache = new();
    private readonly WorldTopology _topology;
    private readonly WorldVersionIndex _versions;
    private readonly WorldExecutionDependencyIndex _executionDependencyIndex;
    private readonly WorldCommitObserverRegistry _observers;
    private readonly WorldCommitParticipantRegistry _participants;
    private readonly MovementChannel[] _movementChannels;
    private long _nextMovementRegistrationId = 1;

    /// <summary>
    /// 创建世界。Main/Secondary 是永久存在的工作台槽位，创建时可以是空槽（null）。
    /// 空槽从创建开始即关闭：不接收资源、不参与路线；之后可通过 TryAttachWorkbench 装配。
    /// Resource/Order 是普通区域，不接受 Workbench。
    /// </summary>
    /// <summary>兼容旧 ShapeId 注册入口。</summary>
    public World(Workbench? main, Workbench? secondary, IEnumerable<ShapeId>? additionalJarTypeIds = null)
        : this(
            main,
            secondary,
            additionalJarTypeIds?.Select(typeId => (JarTypeId)typeId) ?? Array.Empty<JarTypeId>())
    {
    }

    public World(
        Workbench? main,
        Workbench? secondary,
        IEnumerable<JarTypeId>? additionalTypeIds,
        int resourceJarCapacity = int.MaxValue,
        int resourceLiquidCapacity = int.MaxValue,
        IEnumerable<LiquidMark>? resourceAcceptedLiquids = null)
    {
        IncarnationId = WorldIncarnationId.New();
        Resource = new Zone("资源区", jarCapacity: resourceJarCapacity, liquidCapacity: resourceLiquidCapacity, acceptedLiquids: resourceAcceptedLiquids);
        Main = new Zone("主工作台区", main, isWorkbenchSlot: true);
        Secondary = new Zone("从工作台区", secondary, isWorkbenchSlot: true);
        Order = new Zone("订单区", acceptedLiquids: Array.Empty<LiquidMark>());
        _topology = new WorldTopology(Resource, Main, Secondary, Order, additionalTypeIds);
        _versions = new WorldVersionIndex();
        _executionDependencyIndex = new WorldExecutionDependencyIndex();
        _observers = new WorldCommitObserverRegistry();
        _participants = new WorldCommitParticipantRegistry();
        _movementChannels = Enum.GetValues<MovementBoundary>()
            .OrderBy(boundary => (int)boundary)
            .Select(boundary => new MovementChannel(boundary))
            .ToArray();

        Wire(Resource);
        Wire(Main);
        Wire(Secondary);
        Wire(Order);
        WireQueue(main?.OperationQueue);
        WireQueue(secondary?.OperationQueue);
        foreach (var channel in _movementChannels)
        {
            WireChannel(channel);
        }

        _topology.RegisterKnownWorkbench(main);
        _topology.RegisterKnownWorkbench(secondary);
    }

    private void WireChannel(MovementChannel channel)
    {
        channel.Changed = () => OnChannelChanged(channel);
    }

    private void OnChannelChanged(MovementChannel channel)
    {
        // 通道在转移内变化时登记，由提交统一发布；转移外变化不进提交。
        _activeScope?.MarkChannelChanged(channel);
    }

    private void WireQueue(WorkbenchOperationQueue? queue)
    {
        if (queue is null)
        {
            return;
        }

        queue.Changed = () => OnQueueChanged(queue);
    }

    private void OnQueueChanged(WorkbenchOperationQueue queue)
    {
        // 队列在转移内变化时登记，由提交统一发布；转移外变化不进提交（Phase 2 前没有这种路径）。
        _activeScope?.MarkQueueChanged(queue);
    }

    /// <summary>
    /// 世界已注册的 Jar 类型编号目录；由当前已装配工作台配置与显式附加编号动态合并，
    /// 不读取库存。工作台装配/替换后会反映最新目录。
    /// </summary>
    public IReadOnlySet<JarTypeId> KnownJarTypeIds => _topology.KnownJarTypeIds;

    /// <summary>兼容旧 ShapeId 调用方；新领域逻辑应使用 KnownJarTypeIds。</summary>
    public IReadOnlySet<ShapeId> KnownShapeIds =>
        new ReadOnlySet<ShapeId>(KnownJarTypeIds.Select(typeId => (ShapeId)typeId).ToHashSet());

    public Zone Resource { get; }

    public Zone Main { get; }

    public Zone Secondary { get; }

    public Zone Order { get; }

    /// <summary>
    /// Core 唯一的 Jar 身份查询：按稳定 <see cref="Jar.Id"/> 定位当前持有该 jar 的区或工作台，
    /// 包括已卸载但仍持有 jar 的工作台（ADR-0019）。索引由各存储者在添加/移除的同一方法内维护。
    /// </summary>
    internal bool TryGetJar(JarId id, [NotNullWhen(true)] out Jar? jar)
    {
        if (Resource.TryGetJar(id, out jar) || Main.TryGetJar(id, out jar) ||
            Secondary.TryGetJar(id, out jar) || Order.TryGetJar(id, out jar))
        {
            return true;
        }

        foreach (var workbench in _topology.KnownWorkbenches)
        {
            if (workbench.TryGetJar(id, out jar))
            {
                return true;
            }
        }

        jar = null;
        return false;
    }

    /// <summary>本 World 实例的身份；世界被替换后旧身份不再沿用。</summary>
    internal WorldIncarnationId IncarnationId { get; }

    /// <summary>世界是否已经完成装配并封存；封存后只能走运行期命令。</summary>
    public bool IsSealed => _sealed;

    /// <summary>最近一次成功提交的信封；没有成功提交时为 null。</summary>
    internal CommitEnvelope? LastCommit => _commitLedger.Last;

    /// <summary>最近成功提交的信封序列（有界保留），供内部诊断与测试读取。</summary>
    internal IReadOnlyList<CommitEnvelope> CommitEnvelopes => _commitLedger.Envelopes;

    /// <summary>提交故障记录；进入故障后世界不再接受普通写命令。</summary>
    internal IReadOnlyList<CommitFaultRecord> CommitFaults => _commitLedger.Faults;

    internal bool IsCommitFaulted => _commitFaulted;

    /// <summary>已登记的 Workbench 实例（含已装配与已卸载）；返回副本。</summary>
    public IReadOnlyList<Workbench> KnownWorkbenches => _topology.KnownWorkbenches;

    /// <summary>当前装配在槽位上的 Workbench（按 Main、Secondary 顺序）。</summary>
    public IReadOnlyList<Workbench> InstalledWorkbenches
    {
        get
        {
            var installed = new List<Workbench>(2);
            if (Main.Workbench is not null)
            {
                installed.Add(Main.Workbench);
            }

            if (Secondary.Workbench is not null)
            {
                installed.Add(Secondary.Workbench);
            }

            return installed;
        }
    }

    /// <summary>按身份查询 Workbench 实例；已卸载的实例仍然可以查询到。</summary>
    public bool TryGetWorkbench(WorkbenchId id, out Workbench? workbench) =>
        _topology.TryGetWorkbench(id, out workbench);

    /// <summary>按身份查询 Workbench 当前装配的槽位；未装配时返回 false。</summary>
    public bool TryGetWorkbenchZone(WorkbenchId id, out Zone? zone) =>
        _topology.TryGetWorkbenchZone(id, out zone);


    /// <summary>最近一次世界命令的结果；只用于诊断，不参与状态判断。</summary>
    public WorldCommandResult LastCommand { get; private set; }

    /// <summary>
    /// 封存世界：装配阶段结束，之后不再允许 Bootstrap 写入口。
    /// 封存前验证容量、液体、预留、jar 唯一归属、执行锁与工作台队列均为空。
    /// </summary>
    public WorldCommandResult Seal() => RunTransition(TransitionKind.Seal, null, scope =>
    {
        scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.Seal).ToIntent());
        if (_sealed)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "世界已经封存。");
        }

        var problems = ValidateForSeal();
        if (problems.Count > 0)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvariantViolation,
                string.Join("；", problems));
        }

        _sealed = true;
        scope.AddFact(new WorldSealedFact());
        return WorldCommandResult.Success();
    });

    /// <summary>只有装配阶段可以使用的添加 jar 入口；封存后明确拒绝。</summary>
    public WorldCommandResult BootstrapAddJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.BootstrapJarAdd, null, scope => AddJar(zone, jar, bootstrap: true, scope: scope));
    }

    /// <summary>只有装配阶段可以使用的添加液体入口；封存后明确拒绝。</summary>
    public WorldCommandResult BootstrapAddLiquid(Zone zone, LiquidMark type, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.BootstrapLiquidAdd, null, scope => AddLiquid(zone, type, count, bootstrap: true, scope: scope));
    }
    /// <summary>A 路线：资源区 → 主工作台区 → 订单区。</summary>
    public IReadOnlyList<Zone> RouteA => _topology.RouteA;

    /// <summary>B 路线：资源区 → 主工作台区 → 从工作台区 → 订单区。</summary>
    public IReadOnlyList<Zone> RouteB => _topology.RouteB;

    /// <summary>
    /// 订单实现路径：按先后经过的区。A 经主工作台区直接到订单区；
    /// B 经主工作台区、从工作台区再到订单区。路径属于订单领域，不是世界对象。
    /// </summary>
    public IReadOnlyList<Zone> RouteFor(OrderType type) => _topology.RouteFor(type);

    /// <summary>
    /// 全局世界版本：只读派生值，不是世界状态的一部分。
    /// 由各区的 Changed 回调递增：执行直接改 jar.ExecutionId 后，
    /// 走 MarkLockedZones(scope) → scope.MarkChanged → Publish → zone.NotifyChanged → _versions.Bump。
    /// </summary>
    public int Version => _versions.Version;

    /// <summary>某个区自己的版本；只有该区状态变化时才递增。</summary>
    public int ZoneVersion(Zone zone) => _versions.ZoneVersion(zone);

    /// <summary>
    /// 订单路径版本：只覆盖该订单会经过的区（A：资源/主；B：资源/主/从）。
    /// 监视器按它缓存，路径外的区变化不会让这张订单重解。
    /// </summary>
    public int RouteVersion(OrderType type) => _versions.RouteVersion(RouteFor(type));

    /// <summary>
    /// 绕过 scope 直接递增区版本。生产路径不使用它——所有状态修改都登记 scope，
    /// 由 Publish 统一发布。它只用于核对"观察期内不允许写世界"这条守卫。
    /// </summary>
    internal void Touch(Zone zone)
    {
        GuardNotObserving("修改世界版本");
        _versions.Bump(zone);
    }

    private void Wire(Zone zone) => zone.Changed = () => _versions.Bump(zone);

    /// <summary>执行编号：只在占用/归属判断中使用，不是持久身份。</summary>
    internal int PeekNextExecutionId() => _executionCounter + 1;

    /// <summary>转移成功提交时推进执行编号；调用方必须先通过 PeekNextExecutionId 取号。</summary>
    internal void CommitExecutionId(int executionId)
    {
        GuardNotObserving("提交执行编号");
        if (executionId != _executionCounter + 1)
        {
            throw new InvalidOperationException(
                $"执行编号提交顺序不合法：期望 {_executionCounter + 1}，实际 {executionId}。");
        }

        _executionCounter = executionId;
    }

    /// <summary>返回 jar 当前所在区；不属于任何区时抛异常。</summary>
    public Zone ZoneOf(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);

        if (Resource.Jars.Contains(jar))
        {
            return Resource;
        }

        if (Main.Jars.Contains(jar))
        {
            return Main;
        }

        if (Secondary.Jars.Contains(jar))
        {
            return Secondary;
        }

        if (Order.Jars.Contains(jar))
        {
            return Order;
        }

        throw new InvalidOperationException("jar 不在世界的任何区。");
    }
}

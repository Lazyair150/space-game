using System.Collections.ObjectModel;

namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 资源引用：普通区域，或按身份寻址的 Workbench。
/// P1b 起外部可以直接以 WorkbenchId 作为资源命令的地址；旧 Zone 入口保持兼容。
/// </summary>
public readonly record struct ResourceRef(Zone? ZoneRef, WorkbenchId? Workbench)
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
public sealed class World
{
    private int _executionCounter;
    private int _changeCounter;
    private int _commandDepth;
    private int _observerDepth;
    private bool _sealed;
    private bool _commitFaulted;
    private WorldTransitionScope? _activeScope;
    private long _commitCounter;
    private CommitEnvelope? _lastCommit;
    private readonly List<CommitEnvelope> _commitEnvelopes = [];
    private readonly List<CommitFaultRecord> _commitFaults = [];
    private IWorldCommitObserver[] _commitObservers = [];
    private readonly List<ICommitParticipant> _commitParticipants = [];
    private readonly Dictionary<ICommitParticipant, HashSet<string>> _participantFactKinds = new(ReferenceEqualityComparer.Instance);
    private const int CommitErrorLogLimit = 16;
    private readonly List<string> _commitObserverErrors = [];
    private readonly List<string> _commitSnapshotErrors = [];
    private int _commitObserverErrorCount;
    private int _commitSnapshotErrorCount;
    private int _commitSkippedObserverCount;
    private readonly Dictionary<Zone, int> _zoneVersions = [];
    private readonly Dictionary<int, HashSet<Zone>> _executionDependencies = [];
    private readonly Dictionary<WorkbenchId, Workbench> _knownWorkbenches = [];
    private readonly Zone[] _routeA;
    private readonly Zone[] _routeB;
    private readonly IReadOnlyList<Zone> _routeAView;
    private readonly IReadOnlyList<Zone> _routeBView;
    private readonly HashSet<JarTypeId> _additionalJarTypeIds;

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
        _additionalJarTypeIds = (additionalTypeIds ?? Array.Empty<JarTypeId>())
            .Where(typeId => typeId.Value > 0)
            .ToHashSet();

        IncarnationId = WorldIncarnationId.New();
        Resource = new Zone("资源区", jarCapacity: resourceJarCapacity, liquidCapacity: resourceLiquidCapacity, acceptedLiquids: resourceAcceptedLiquids);
        Main = new Zone("主工作台区", main, isWorkbenchSlot: true);
        Secondary = new Zone("从工作台区", secondary, isWorkbenchSlot: true);
        Order = new Zone("订单区", acceptedLiquids: Array.Empty<LiquidMark>());

        _routeA = [Resource, Main, Order];
        _routeB = [Resource, Main, Secondary, Order];
        _routeAView = Array.AsReadOnly(_routeA);
        _routeBView = Array.AsReadOnly(_routeB);

        Wire(Resource);
        Wire(Main);
        Wire(Secondary);
        Wire(Order);
        WireQueue(main?.OperationQueue);
        WireQueue(secondary?.OperationQueue);
        RegisterKnownWorkbench(main);
        RegisterKnownWorkbench(secondary);
    }

    private void RegisterKnownWorkbench(Workbench? workbench)
    {
        if (workbench is null)
        {
            return;
        }

        if (_knownWorkbenches.TryGetValue(workbench.Id, out var existing) &&
            !ReferenceEquals(existing, workbench))
        {
            throw new InvalidOperationException("工作台身份重复：同一个 WorkbenchId 不能对应两个实例。");
        }

        _knownWorkbenches[workbench.Id] = workbench;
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

    private string QueueName(WorkbenchOperationQueue queue) =>
        queue == Main.Workbench?.OperationQueue
            ? "Main"
            : queue == Secondary.Workbench?.OperationQueue ? "Secondary" : "Unknown";

    private WorkbenchId? QueueWorkbenchId(WorkbenchOperationQueue queue)
    {
        foreach (var workbench in _knownWorkbenches.Values)
        {
            if (ReferenceEquals(workbench.OperationQueue, queue))
                return workbench.Id;
        }

        return null;
    }

    /// <summary>
    /// 世界已注册的 Jar 类型编号目录；由当前已装配工作台配置与显式附加编号动态合并，
    /// 不读取库存。工作台装配/替换后会反映最新目录。
    /// </summary>
    public IReadOnlySet<JarTypeId> KnownJarTypeIds
    {
        get
        {
            var ids = new HashSet<JarTypeId>(_additionalJarTypeIds);
            foreach (var workbench in new[] { Main.Workbench, Secondary.Workbench })
            {
                if (workbench is null) continue;
                ids.UnionWith(workbench.MainTypeIds);
                ids.UnionWith(workbench.ExtraTypeIds);
            }

            return new ReadOnlySet<JarTypeId>(ids);
        }
    }

    /// <summary>兼容旧 ShapeId 调用方；新领域逻辑应使用 KnownJarTypeIds。</summary>
    public IReadOnlySet<ShapeId> KnownShapeIds =>
        new ReadOnlySet<ShapeId>(KnownJarTypeIds.Select(typeId => (ShapeId)typeId).ToHashSet());

    public Zone Resource { get; }

    public Zone Main { get; }

    public Zone Secondary { get; }

    public Zone Order { get; }

    /// <summary>本 World 实例的身份；世界被替换后旧身份不再沿用。</summary>
    internal WorldIncarnationId IncarnationId { get; }

    /// <summary>世界是否已经完成装配并封存；封存后只能走运行期命令。</summary>
    public bool IsSealed => _sealed;

    /// <summary>最近一次成功提交的信封；没有成功提交时为 null。</summary>
    internal CommitEnvelope? LastCommit => _lastCommit;

    /// <summary>最近成功提交的信封序列（有界保留），供内部诊断与测试读取。</summary>
    internal IReadOnlyList<CommitEnvelope> CommitEnvelopes => _commitEnvelopes;

    /// <summary>提交故障记录；进入故障后世界不再接受普通写命令。</summary>
    internal IReadOnlyList<CommitFaultRecord> CommitFaults => _commitFaults;

    internal bool IsCommitFaulted => _commitFaulted;

    /// <summary>已登记的 Workbench 实例（含已装配与已卸载）；返回副本。</summary>
    public IReadOnlyList<Workbench> KnownWorkbenches => _knownWorkbenches.Values.ToArray();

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
        _knownWorkbenches.TryGetValue(id, out workbench);

    /// <summary>按身份查询 Workbench 当前装配的槽位；未装配时返回 false。</summary>
    public bool TryGetWorkbenchZone(WorkbenchId id, out Zone? zone)
    {
        zone = null;
        if (Main.Workbench is not null && Main.Workbench.Id == id)
        {
            zone = Main;
            return true;
        }

        if (Secondary.Workbench is not null && Secondary.Workbench.Id == id)
        {
            zone = Secondary;
            return true;
        }

        return false;
    }

    /// <summary>最近一次世界命令的结果；只用于诊断，不参与状态判断。</summary>
    public WorldCommandResult LastCommand { get; private set; }

    /// <summary>
    /// 封存世界：装配阶段结束，之后不再允许 Bootstrap 写入口。
    /// 封存前验证容量、液体、预留、jar 唯一归属、执行锁与工作台队列均为空。
    /// </summary>
    public WorldCommandResult Seal() => RunTransition(TransitionKind.Seal, null, _ =>
    {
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

    /// <summary>
    /// 运行时状态命令入口。外部调用方不得直接修改 Zone/Workbench 的内部集合。
    /// 每条成功资源命令都是独立 World Commit，并在提交后向观察者发布资源快照。
    /// 初始化场景与运行时操作共用此边界，以确保初始状态同样满足世界不变量。
    /// </summary>
    public WorldCommandResult TryAddJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarAdd, null, scope => AddJar(zone, jar, bootstrap: false, scope: scope));
    }

    public WorldCommandResult TryRemoveJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarRemove, null, scope => RemoveJar(zone, jar, scope));
    }

    private WorldCommandResult RemoveJar(Zone zone, Jar jar, WorldTransitionScope? scope = null)
    {
        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedRemoveJar)
        {
            return closedRemoveJar;
        }

        if (jar.ExecutionId is not null)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "运行中的 jar 不能直接移除。");
        }

        return zone.RemoveJar(jar, scope: scope)
            ? WorldCommandResult.Success()
            : WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "jar 不在目标区。");
    }

    public WorldCommandResult TryAddLiquid(Zone zone, LiquidMark type, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.LiquidAdd, null, scope => AddLiquid(zone, type, count, bootstrap: false, scope: scope));
    }

    public WorldCommandResult TryRemoveLiquid(Zone zone, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.LiquidRemove, null, scope => RemoveLiquid(zone, count, scope));
    }

    public WorldCommandResult TryRemoveLiquid(Zone zone, LiquidMark type, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.LiquidRemove, null, scope => RemoveLiquid(zone, type, count, scope));
    }

    private WorldCommandResult RemoveLiquid(Zone zone, int count, WorldTransitionScope? scope = null)
    {
        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedRemoveLiquid)
        {
            return closedRemoveLiquid;
        }

        if (count <= 0)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "移除数量必须为正。");
        }

        if (zone.StoredLiquidType == LiquidMark.Empty && count > 0)
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "库存含多种液体时必须指定 LiquidMark 移除。");
        if (count > zone.AvailableLiquidCount)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "只能移除未被预留的液体。");
        }

        return zone.RemoveLiquid(count, scope) == count
            ? WorldCommandResult.Success()
            : WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "液体移除失败。");
    }

    private WorldCommandResult RemoveLiquid(Zone zone, LiquidMark type, int count, WorldTransitionScope? scope = null)
    {
        if (!Owns(zone)) return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        if (SlotClosed(zone) is { } closed) return closed;
        if (count <= 0) return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "移除数量必须为正。");
        if (type == LiquidMark.Empty) return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "移除液种不能为空。");
        return zone.RemoveLiquidOfType(type, count, scope) == count
            ? WorldCommandResult.Success()
            : WorldCommandResult.Reject(WorldCommandRejection.Capacity, "指定液种不足或已被预留。");
    }

    public WorldCommandResult TryTransferJar(Zone source, Zone target, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarTransfer, null, scope => TransferJar(source, target, jar, scope));
    }

    private WorldCommandResult TransferJar(Zone source, Zone target, Jar jar, WorldTransitionScope? scope = null)
    {
        if (!Owns(source) || !Owns(target))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "转移涉及不属于该世界的区。");
        }

        if (SlotClosed(source) is { } closedJarSource)
        {
            return closedJarSource;
        }

        if (SlotClosed(target) is { } closedJarTarget)
        {
            return closedJarTarget;
        }

        if (jar.ExecutionId is not null)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "运行中的 jar 不能通过外部命令转移。");
        }

        var check = source.CheckTransferJarTo(target, jar);
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, check.Reason ?? "Jar 转移条件不满足。");
        }

        source.ApplyTransferJarTo(target, jar, scope);
        return WorldCommandResult.Success();
    }

    public WorldCommandResult TryTransferLiquid(Zone source, Zone target, LiquidMark type)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return RunTransition(TransitionKind.LiquidTransfer, null, scope => TransferLiquid(source, target, type, scope));
    }

    private WorldCommandResult TransferLiquid(Zone source, Zone target, LiquidMark type, WorldTransitionScope? scope = null)
    {
        if (!Owns(source) || !Owns(target))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "转移涉及不属于该世界的区。");
        }

        if (SlotClosed(source) is { } closedLiquidSource)
        {
            return closedLiquidSource;
        }

        if (SlotClosed(target) is { } closedLiquidTarget)
        {
            return closedLiquidTarget;
        }

        var check = source.CheckTransferLiquidTo(target, type);
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, check.Reason ?? "液体转移条件不满足。");
        }

        source.ApplyTransferLiquidTo(target, type, scope);
        return WorldCommandResult.Success();
    }

    /// <summary>按身份在区域与 Workbench、两个 Workbench 之间转移 jar。</summary>
    public WorldCommandResult TryTransferJar(ResourceRef source, ResourceRef target, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarTransfer, null, scope =>
        {
            if (!TryResolveResourceRef(source, out var sourceZone, out var sourceError))
            {
                return sourceError;
            }

            if (!TryResolveResourceRef(target, out var targetZone, out var targetError))
            {
                return targetError;
            }

            return TransferJar(sourceZone, targetZone, jar, scope);
        });
    }

    /// <summary>按身份在区域与 Workbench、两个 Workbench 之间转移散装液。</summary>
    public WorldCommandResult TryTransferLiquid(ResourceRef source, ResourceRef target, LiquidMark type) =>
        RunTransition(TransitionKind.LiquidTransfer, null, scope =>
        {
            if (!TryResolveResourceRef(source, out var sourceZone, out var sourceError))
            {
                return sourceError;
            }

            if (!TryResolveResourceRef(target, out var targetZone, out var targetError))
            {
                return targetError;
            }

            return TransferLiquid(sourceZone, targetZone, type, scope);
        });

    /// <summary>按 Workbench 身份加入 jar。</summary>
    public WorldCommandResult TryAddJarToWorkbench(WorkbenchId id, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarAdd, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? AddJar(zone, jar, bootstrap: false, scope: scope)
            : error);
    }

    /// <summary>按 Workbench 身份移除 jar。</summary>
    public WorldCommandResult TryRemoveJarFromWorkbench(WorkbenchId id, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarRemove, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? RemoveJar(zone, jar, scope)
            : error);
    }

    /// <summary>按 Workbench 身份加入散装液。</summary>
    public WorldCommandResult TryAddLiquidToWorkbench(WorkbenchId id, LiquidMark type, int count) =>
        RunTransition(TransitionKind.LiquidAdd, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? AddLiquid(zone, type, count, bootstrap: false, scope: scope)
            : error);

    /// <summary>按 Workbench 身份移除散装液。</summary>
    public WorldCommandResult TryRemoveLiquidFromWorkbench(WorkbenchId id, int count) =>
        RunTransition(TransitionKind.LiquidRemove, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? RemoveLiquid(zone, count, scope)
            : error);

    private bool TryResolveResourceRef(ResourceRef reference, out Zone zone, out WorldCommandResult error)
    {
        if (reference.Workbench is { } workbenchId)
        {
            if (TryGetWorkbenchZone(workbenchId, out var slot) && slot is not null)
            {
                zone = slot;
                error = default;
                return true;
            }

            zone = null!;
            error = WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"工作台 {workbenchId} 尚未装配，不能作为资源地址。");
            return false;
        }

        if (reference.ZoneRef is { } direct && Owns(direct))
        {
            zone = direct;
            error = default;
            return true;
        }

        zone = null!;
        error = WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "资源地址不属于该世界。");
        return false;
    }

    /// <summary>
    /// 运行期把已构造的 Workbench 装配进 Main 或 Secondary 槽位。
    /// 装配是一次独立提交：前置只读校验、提交内绑定、登记 WorkbenchAttached 事实。
    /// </summary>
    public WorldCommandResult TryAttachWorkbench(Zone slot, Workbench workbench)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(workbench);
        if (_commitFaulted)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.CommitFaulted,
                "世界已进入提交故障状态，拒绝新的普通提交。",
                SlotRejectionCode.WorldFaulted));
        }

        return RunTransition(TransitionKind.AttachWorkbench, null, scope => AttachWorkbench(slot, workbench, scope));
    }

    /// <summary>
    /// 运行期卸载 Main 或 Secondary 槽位的 Workbench（策略 B：仅空闲时允许）。
    /// 卸载保留实例自己的 Jar/存量液体，只解除归属、接线与槽位引用。
    /// </summary>
    public WorldCommandResult TryDetachWorkbench(Zone slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (_commitFaulted)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.CommitFaulted,
                "世界已进入提交故障状态，拒绝新的普通提交。",
                SlotRejectionCode.WorldFaulted));
        }

        return RunTransition(TransitionKind.DetachWorkbench, null, scope => DetachWorkbench(slot, scope));
    }

    /// <summary>执行发布事件时进入观察者上下文；此期间的世界写命令会被拒绝。</summary>
    internal void EnterObserver() => _observerDepth++;

    internal void ExitObserver()
    {
        if (_observerDepth > 0)
        {
            _observerDepth--;
        }
    }

    /// <summary>
    /// 订阅成功提交后的只读观察。回调在提交发布后同步执行，收到的是该次提交之后的资源快照；
    /// 回调期间禁止向此 World 发起写命令。订阅者异常不会改变已经提交的结果。
    /// </summary>
    public IDisposable ObserveCommits(Action<WorldCommitRecord> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var adapter = new PublicCommitObserver(observer);
        RegisterCommitObserver(adapter);
        return new PublicCommitSubscription(this, adapter);
    }

    /// <summary>
    /// 注册提交后观察者。原型阶段只供 Core 内部与测试使用，不公开为宿主 API。
    /// 注册/注销使用写时复制，正在通知的一批观察者不会被中途改变。
    /// </summary>
    internal void RegisterCommitObserver(IWorldCommitObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (Array.IndexOf(_commitObservers, observer) >= 0)
        {
            return;
        }

        var next = new IWorldCommitObserver[_commitObservers.Length + 1];
        Array.Copy(_commitObservers, next, _commitObservers.Length);
        next[^1] = observer;
        _commitObservers = next;
    }

    internal IReadOnlyList<ICommitParticipant> CommitParticipants => _commitParticipants.ToArray();

    /// <summary>
    /// 注册提交参与者。参与者必须在世界产生第一次提交之前注册；同一事实种类只能有一个应用者。
    /// </summary>
    internal void RegisterCommitParticipant(ICommitParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        if (_commitCounter > 0)
        {
            throw new InvalidOperationException("提交参与者必须在世界产生第一次提交之前注册。");
        }

        var declaredKinds = participant.FactKinds?.ToArray()
            ?? throw new ArgumentException("提交参与者必须声明事实种类。", nameof(participant));
        if (declaredKinds.Length == 0 || declaredKinds.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("提交参与者必须声明至少一个非空事实种类。", nameof(participant));
        }

        var ownedKinds = new HashSet<string>(declaredKinds, StringComparer.Ordinal);
        if (ownedKinds.Count != declaredKinds.Length)
        {
            throw new ArgumentException("同一提交参与者不能重复声明事实种类。", nameof(participant));
        }

        foreach (var existingKinds in _participantFactKinds.Values)
        {
            var duplicate = existingKinds.FirstOrDefault(ownedKinds.Contains);
            if (duplicate is not null)
            {
                throw new InvalidOperationException($"事实种类 {duplicate} 已经由另一个参与者应用。");
            }
        }

        _commitParticipants.Add(participant);
        _participantFactKinds.Add(participant, ownedKinds);
    }

    internal bool UnregisterCommitObserver(IWorldCommitObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var index = Array.IndexOf(_commitObservers, observer);
        if (index < 0)
        {
            return false;
        }

        var next = new IWorldCommitObserver[_commitObservers.Length - 1];
        Array.Copy(_commitObservers, 0, next, 0, index);
        Array.Copy(_commitObservers, index + 1, next, index, _commitObservers.Length - index - 1);
        _commitObservers = next;
        return true;
    }

    /// <summary>观察者异常记录；只用于诊断，不参与提交结果。</summary>
    internal IReadOnlyList<string> CommitObserverErrors =>
        Array.AsReadOnly(_commitObserverErrors.ToArray());

    /// <summary>
    /// 有限对外诊断：计数与最近若干条错误，不携带观察者对象引用，也不进入 CommitContext。
    /// </summary>
    internal CommitObservationDiagnostics CreateCommitObservationDiagnostics() => new(
        _commitObserverErrorCount,
        _commitSnapshotErrorCount,
        _commitSkippedObserverCount,
        Array.AsReadOnly(_commitObserverErrors.ToArray()));

    private static void AddBoundedError(List<string> errors, string message)
    {
        errors.Add(message);
        if (errors.Count > CommitErrorLogLimit)
        {
            errors.RemoveAt(0);
        }
    }

    /// <summary>
    /// 快照捕获失败记录。它与观察者异常分开：捕获失败是观察投影自身的问题，
    /// 不应被当作某个观察者的异常吞掉。
    /// </summary>
    internal IReadOnlyList<string> CommitSnapshotErrors =>
        Array.AsReadOnly(_commitSnapshotErrors.ToArray());

    /// <summary>
    /// 捕获提交后的资源世界快照。调用方必须确保版本已经发布，且当前不在观察回调中。
    /// 该方法只读取状态，不修改任何 Zone/Workbench。
    /// </summary>
    internal WorldResourceSnapshot CaptureResourceSnapshot()
    {
        var zones = new[] { Resource, Main, Secondary, Order };
        var snapshots = new ZoneResourceSnapshot[zones.Length];

        for (var index = 0; index < zones.Length; index++)
        {
            var zone = zones[index];
            var jars = new List<JarResourceSnapshot>(zone.Jars.Count);
            for (var position = 0; position < zone.Jars.Count; position++)
            {
                var jar = zone.Jars[position];
                jars.Add(new JarResourceSnapshot(
                    jar.Id,
                    index,
                    position,
                    jar.Type.Shape,
                    jar.Type.Liquid,
                    jar.ExecutionId));
            }

            var reservations = zone.LiquidReservationSnapshot()
                .OrderBy(pair => pair.Key)
                .Select(pair => new LiquidReservationSnapshot(pair.Key, pair.Value))
                .ToArray();
            var liquidStocks = zone.LiquidStocks
                .OrderBy(pair => pair.Key)
                .Select(pair => new LiquidStockSnapshot(
                    pair.Key, pair.Value, zone.ReservedLiquidCountForType(pair.Key), zone.AvailableLiquidCountFor(pair.Key)))
                .ToArray();
            var reservationDetails = zone.LiquidReservationDetailsSnapshot()
                .OrderBy(pair => pair.Key.ExecutionId).ThenBy(pair => pair.Key.Type)
                .Select(pair => new LiquidReservationDetailSnapshot(pair.Key.ExecutionId, pair.Key.Type, pair.Value))
                .ToArray();

            WorkbenchResourceSnapshot? workbench = null;
            if (zone.Workbench is { } source)
            {
                var queue = source.OperationQueue.Entries
                    .Select(entry => new WorkbenchQueueEntrySnapshot(
                        entry.ExecutionId,
                        entry.Operation.ToString(),
                        entry.Jar.Type.Shape,
                        entry.Jar.Type.Liquid,
                        entry.Jar.ExecutionId))
                    .ToArray();

                workbench = new WorkbenchResourceSnapshot(
                    source.Id,
                    source.JarCapacity,
                    source.LiquidCapacity,
                    Array.AsReadOnly(source.MainShapes.ToArray()),
                    Array.AsReadOnly(source.ExtraShapes.ToArray()),
                    Array.AsReadOnly(source.AcceptedLiquids.OrderBy(value => value).ToArray()),
                    source.StoredLiquidType,
                    source.StoredLiquidCount,
                    Array.AsReadOnly(queue),
                    source.OperationQueue.PendingResultCount,
                    source.OperationQueue.Version);
            }

            snapshots[index] = new ZoneResourceSnapshot(
                index,
                zone.Name,
                zone.JarCapacity,
                zone.LiquidCapacity,
                Array.AsReadOnly(zone.AcceptedLiquids.OrderBy(value => value).ToArray()),
                zone.StoredLiquidType,
                zone.StoredLiquidCount,
                zone.ReservedLiquidCount,
                zone.AvailableLiquidCount,
                Array.AsReadOnly(reservations),
                Array.AsReadOnly(jars.ToArray()),
                workbench,
                ZoneVersion(zone),
                Array.AsReadOnly(liquidStocks),
                Array.AsReadOnly(reservationDetails));
        }

        return new WorldResourceSnapshot(Version, Array.AsReadOnly(snapshots));
    }

    private void NotifyCommitted(
        TransitionKind kind,
        int? executionId,
        WorldTransitionScope scope,
        CommitIdentity identity,
        IReadOnlyList<ICommitFact> facts,
        IReadOnlyList<QueueVersionInfo> changedQueues)
    {
        var observers = _commitObservers;
        if (observers.Length == 0)
        {
            return;
        }

        var changed = new List<ZoneCommitInfo>();
        foreach (var zone in new[] { Resource, Main, Secondary, Order })
        {
            if (scope.ChangedZones.Contains(zone))
            {
                changed.Add(new ZoneCommitInfo(ZoneIndexOf(zone), zone.Name, ZoneVersion(zone), zone.WorkbenchId, zone.Generation));
            }
        }

        var commit = new CommitInfo(
            kind,
            executionId,
            Version,
            Array.AsReadOnly(changed.ToArray()),
            Identity: identity,
            Facts: facts,
            ChangedQueues: changedQueues,
            Context: new CommitContext(
                identity.IncarnationId,
                identity.CommitId,
                kind,
                executionId,
                CommitPhase.Notify));

        var wantsSnapshot = new bool[observers.Length];
        var skip = new bool[observers.Length];
        var anySnapshot = false;
        for (var index = 0; index < observers.Length; index++)
        {
            try
            {
                wantsSnapshot[index] = observers[index].WantsSnapshot;
                anySnapshot |= wantsSnapshot[index];
            }
            catch (Exception exception)
            {
                skip[index] = true;
                _commitSkippedObserverCount++;
                _commitObserverErrorCount++;
                AddBoundedError(_commitObserverErrors, $"{observers[index].GetType().Name}：{exception.Message}");
            }
        }

        WorldResourceSnapshot? snapshot = null;
        var snapshotCaptureFailed = false;
        if (anySnapshot)
        {
            try
            {
                snapshot = CaptureResourceSnapshot();
            }
            catch (Exception exception)
            {
                snapshotCaptureFailed = true;
                _commitSnapshotErrorCount++;
                AddBoundedError(_commitSnapshotErrors, $"快照捕获失败：{exception.Message}");
            }
        }

        if (snapshotCaptureFailed)
        {
            commit = commit with { SnapshotCaptureFailed = true };
        }

        // 诊断是独立对象：计数到本提交派发之前为止，当前提交观察者抛出的异常
        // 会在下一次提交的诊断中体现，并立即可通过 CommitObserverErrors 查看。
        commit = commit with { Diagnostics = CreateCommitObservationDiagnostics() };

        for (var index = 0; index < observers.Length; index++)
        {
            if (skip[index])
            {
                continue;
            }

            var observer = observers[index];
            EnterObserver();
            try
            {
                observer.OnCommitted(commit, wantsSnapshot[index] ? snapshot : null);
            }
            catch (Exception exception)
            {
                _commitObserverErrorCount++;
                AddBoundedError(_commitObserverErrors, $"{observer.GetType().Name}：{exception.Message}");
            }
            finally
            {
                ExitObserver();
            }
        }
    }

    private sealed class PublicCommitObserver(Action<WorldCommitRecord> callback) : IWorldCommitObserver
    {
        public bool WantsSnapshot => true;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot)
        {
            var identity = commit.Identity
                ?? throw new InvalidOperationException("已提交的观察记录缺少提交身份。");
            var changedZones = Array.AsReadOnly(commit.ChangedZones
                .Select(zone => new WorldChangedZone(zone.ZoneIndex, zone.ZoneName, zone.ZoneVersion))
                .ToArray());
            var facts = Array.AsReadOnly((commit.Facts ?? Array.Empty<ICommitFact>())
                .Select(fact => fact.Kind)
                .ToArray());

            callback(new WorldCommitRecord(
                identity.IncarnationId.ToString(),
                identity.CommitId.Value,
                identity.LogicalActionId,
                commit.Kind.ToString(),
                commit.ExecutionId,
                commit.WorldVersion,
                changedZones,
                facts,
                commit.SnapshotCaptureFailed,
                snapshot));
        }
    }

    private sealed class PublicCommitSubscription(World world, IWorldCommitObserver observer) : IDisposable
    {
        private World? _world = world;

        public void Dispose()
        {
            var current = Interlocked.Exchange(ref _world, null);
            current?.UnregisterCommitObserver(observer);
        }
    }

    private void GuardNotObserving(string operation)
    {
        if (_observerDepth > 0)
        {
            throw new InvalidOperationException($"观察回调中不能{operation}。");
        }
    }

    private int ZoneIndexOf(Zone zone) =>
        ReferenceEquals(zone, Resource) ? 0 :
        ReferenceEquals(zone, Main) ? 1 :
        ReferenceEquals(zone, Secondary) ? 2 : 3;

    private static WorldCommandResult? SlotClosed(Zone zone) =>
        zone.IsWorkbenchSlot && zone.Workbench is null
            ? WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"槽位 {zone.Name} 没有工作台，不能进入或离开。",
                SlotRejectionCode.SlotEmpty)
            : null;

    private WorldCommandResult AddJar(Zone zone, Jar jar, bool bootstrap, WorldTransitionScope? scope = null)
    {
        if (bootstrap && _sealed)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.WorldSealed, "世界已封存，装配入口不再可用。");
        }

        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedJar)
        {
            return closedJar;
        }

        if (jar.ExecutionId is not null)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "运行中的 jar 不能重新放入世界。");
        }

        if (AnyZoneContains(jar))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "jar 已经属于某个区。");
        }

        if (AnyZoneHoldsJarId(jar))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"jar 身份 {jar.Id} 已被世界中另一只 jar 使用。",
                SlotRejectionCode.DuplicateIdentity);
        }

        if (!zone.CanAcceptJar(jar))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "目标区不接受该 jar（容量或形状约束）。");
        }

        zone.AddJar(jar, scope);
        return WorldCommandResult.Success();
    }

    private WorldCommandResult AddLiquid(Zone zone, LiquidMark type, int count, bool bootstrap, WorldTransitionScope? scope = null)
    {
        if (bootstrap && _sealed)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.WorldSealed, "世界已封存，装配入口不再可用。");
        }

        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedLiquid)
        {
            return closedLiquid;
        }

        if (count <= 0)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "添加数量必须为正。");
        }

        if (type == LiquidMark.Empty)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "不能添加空液性。");
        }

        if (!zone.AcceptedLiquids.Contains(type))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "目标区不接受该液性。");
        }

        if (count > zone.LiquidCapacity - zone.StoredLiquidCount || !zone.CanAcceptLiquid(type))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "目标区液体容量不足。");
        }

        return zone.TryAddLiquid(type, count, scope)
            ? WorldCommandResult.Success()
            : WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "液体添加失败。");
    }

    private bool IsWorkbenchSlot(Zone slot) =>
        ReferenceEquals(slot, Main) || ReferenceEquals(slot, Secondary);

    private WorldCommandResult AttachWorkbench(Zone slot, Workbench workbench, WorldTransitionScope scope)
    {
        if (!IsWorkbenchSlot(slot))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidArgument,
                "只有主工作台区或从工作台区可以装配工作台。",
                SlotRejectionCode.SlotNotSlot);
        }

        if (!_sealed)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.WorldSealed,
                "世界尚未封存，运行期不能装配工作台。",
                SlotRejectionCode.WorldNotSealed);
        }

        var check = slot.CheckAttach(workbench);
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(check.Code),
                check.Reason ?? "工作台不能装配。",
                check.Code);
        }

        if (_knownWorkbenches.TryGetValue(workbench.Id, out var known) &&
            !ReferenceEquals(known, workbench))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidArgument,
                "工作台身份重复：同一个 WorkbenchId 不能对应两个实例。",
                SlotRejectionCode.DuplicateIdentity);
        }

        var attached = slot.AttachWorkbench(workbench, scope);
        if (!attached.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(attached.Code),
                attached.Reason ?? "工作台不能装配。",
                attached.Code);
        }

        _knownWorkbenches[workbench.Id] = workbench;
        WireQueue(workbench.OperationQueue);
        scope.AddFact(new WorkbenchAttachedFact(
            workbench.Id,
            slot.Name,
            slot.Generation,
            workbench.JarCapacity,
            workbench.LiquidCapacity));
        return WorldCommandResult.Success();
    }

    private WorldCommandResult DetachWorkbench(Zone slot, WorldTransitionScope scope)
    {
        if (!IsWorkbenchSlot(slot))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidArgument,
                "只有主工作台区或从工作台区可以卸载工作台。",
                SlotRejectionCode.SlotNotSlot);
        }

        if (!_sealed)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.WorldSealed,
                "世界尚未封存，运行期不能卸载工作台。",
                SlotRejectionCode.WorldNotSealed);
        }

        if (slot.Workbench is null)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"槽位 {slot.Name} 没有工作台。",
                SlotRejectionCode.SlotEmpty);
        }

        if (HasActiveExecutionDependingOn(slot))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"槽位 {slot.Name} 仍被活动执行依赖。",
                SlotRejectionCode.ActiveExecution);
        }

        var workbench = slot.Workbench;
        var check = slot.CheckDetach();
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(check.Code),
                check.Reason ?? "工作台不能卸载。",
                check.Code);
        }

        UnwireQueue(workbench.OperationQueue);
        var detached = slot.DetachWorkbench(scope);
        if (!detached.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(detached.Code),
                detached.Reason ?? "工作台不能卸载。",
                detached.Code);
        }

        scope.AddFact(new WorkbenchDetachedFact(workbench.Id, slot.Name, slot.Generation));
        return WorldCommandResult.Success();
    }

    private static WorldCommandRejection ToCommandRejection(SlotRejectionCode code) => code switch
    {
        SlotRejectionCode.SlotNotSlot => WorldCommandRejection.InvalidArgument,
        SlotRejectionCode.InvalidArgument => WorldCommandRejection.InvalidArgument,
        SlotRejectionCode.WorkbenchAlreadyOwned => WorldCommandRejection.NotOwner,
        SlotRejectionCode.DuplicateIdentity => WorldCommandRejection.InvalidArgument,
        SlotRejectionCode.WorldNotSealed => WorldCommandRejection.WorldSealed,
        SlotRejectionCode.WorldFaulted => WorldCommandRejection.CommitFaulted,
        _ => WorldCommandRejection.InvalidState,
    };

    private static void UnwireQueue(WorkbenchOperationQueue queue) => queue.Changed = null;

    internal void RegisterExecutionDependency(int executionId, IEnumerable<Zone> zones)
    {
        var set = new HashSet<Zone>(zones, ReferenceEqualityComparer.Instance);
        _executionDependencies[executionId] = set;
    }

    internal void UnregisterExecutionDependency(int executionId) =>
        _executionDependencies.Remove(executionId);

    private bool HasActiveExecutionDependingOn(Zone slot) =>
        _executionDependencies.Values.Any(zones => zones.Contains(slot));

    /// <summary>
    /// 执行一次世界级基本转移：先验证，再修改，最后按固定区序统一发布。
    /// 拒绝的转移不得留下任何已登记变更；调用方应把可失败条件放在修改之前。
    /// </summary>
    internal WorldCommandResult RunTransition(
        TransitionKind kind,
        int? executionId,
        Func<WorldTransitionScope, WorldCommandResult> body,
        string? logicalActionId = null)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (_observerDepth > 0)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.ReentrantMutation,
                "观察回调中不能重入世界写命令。"));
        }

        if (_commandDepth > 0)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.ReentrantMutation,
                "世界写命令不能重入。"));
        }

        if (_commitFaulted)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                "世界已进入提交故障状态，拒绝新的普通提交。"));
        }

        _commandDepth++;
        try
        {
            var scope = new WorldTransitionScope(
                kind,
                executionId,
                _commitCounter + 1,
                new IntentLedger(IncarnationId, kind, logicalActionId ?? DefaultLogicalActionId(kind)));
            var identity = new CommitIdentity(
                IncarnationId,
                new CommitId(scope.CandidateCommitId),
                logicalActionId ?? DefaultLogicalActionId(kind));
            _activeScope = scope;
            WorldCommandResult result;
            try
            {
                result = body(scope);
            }
            catch (Exception exception) when (scope.ChangedZones.Count > 0 || scope.QueueChanges.Count > 0)
            {
                // 修改阶段发生程序异常：已经开始的提交不能当作普通拒绝回滚，
                // 也不应被记录为成功提交。世界进入故障状态，等待恢复方案。
                _commitCounter++;
                return Record(RecordFault(
                    scope, kind, executionId, identity, exception, CommitPhase.ResourceMutation));
            }

            if (!result.Accepted)
            {
                if (scope.ChangedZones.Count > 0 || scope.QueueChanges.Count > 0)
                {
                    var exception = new InvalidOperationException(
                        $"被拒绝的 {kind} 转移仍修改了状态，违反零副作用契约。");
                    _commitCounter++;
                    return Record(RecordFault(
                        scope, kind, executionId, identity, exception, CommitPhase.ResourceMutation));
                }

                return Record(result);
            }

            // BusinessIntent.ExpectedFactKinds 是成功提交的事实契约，不只是描述性元数据。
            // 缺失事实意味着业务状态已 Apply、但提交无法证明其声明的领域结果；必须进入
            // CommitFaulted，而不能把缺少事实的状态发布成成功提交。
            var missingExpectedFacts = scope.Ledger.Intents
                .SelectMany(intent => intent.ExpectedFactKinds)
                .GroupBy(factKind => factKind, StringComparer.Ordinal)
                .Select(group => new
                {
                    Kind = group.Key,
                    Expected = group.Count(),
                    Actual = scope.Facts.Count(fact =>
                        string.Equals(fact.Kind, group.Key, StringComparison.Ordinal)),
                })
                .Where(item => item.Actual < item.Expected)
                .ToArray();
            if (missingExpectedFacts.Length > 0)
            {
                var detail = string.Join(
                    ", ",
                    missingExpectedFacts.Select(item => $"{item.Kind}（期望 {item.Expected}，实际 {item.Actual}）"));
                _commitCounter++;
                return Record(RecordFault(
                    scope,
                    kind,
                    executionId,
                    identity,
                    new InvalidOperationException($"转移 {kind} 未产生业务意图声明的事实：{detail}。"),
                    CommitPhase.Validate));
            }

            // 先提供候选身份供只读 Validate 使用；普通拒绝不消耗正式 CommitId。
            // Validate 若抛异常，或在已修改状态后拒绝，则形成故障提交并消耗该编号。
            var participants = _commitParticipants
                .Where(participant => _participantFactKinds[participant]
                    .Any(kind => scope.Facts.Any(fact => string.Equals(fact.Kind, kind, StringComparison.Ordinal))))
                .ToList();
            // 参与者上下文携带预发布区/队列版本：CommitInfo 携带发布后版本，两者语义不同。
            IReadOnlyList<ZoneCommitInfo> participantChangedZones = Array.AsReadOnly(scope.ChangedZones
                .Select(zone => new ZoneCommitInfo(ZoneIndexOf(zone), zone.Name, ZoneVersion(zone), zone.WorkbenchId, zone.Generation))
                .OrderBy(info => info.ZoneIndex)
                .ToArray());
            IReadOnlyList<QueueVersionInfo> participantChangedQueues = Array.AsReadOnly(scope.QueueChanges
                .Select(queue => new QueueVersionInfo(QueueName(queue), queue.Version, QueueWorkbenchId(queue)))
                .ToArray());
            var participantContext = new CommitContext(
                identity.IncarnationId,
                identity.CommitId,
                kind,
                scope.HasAssignedExecutionId ? scope.ExecutionId : executionId,
                CommitPhase.Validate,
                participantChangedZones,
                participantChangedQueues);

            foreach (var participant in participants)
            {
                WorldCommandResult validation;
                try
                {
                    validation = participant.Validate(participantContext, scope.Facts);
                }
                catch (Exception exception)
                {
                    _commitCounter++;
                    return Record(RecordFault(
                        scope, kind, executionId, identity, exception, CommitPhase.Validate));
                }

                if (validation.Accepted)
                {
                    continue;
                }

                if (scope.ChangedZones.Count > 0 || scope.QueueChanges.Count > 0)
                {
                    // 参与者只能在尚未产生修改时拒绝；修改之后再拒绝属于契约违反。
                    _commitCounter++;
                    return Record(RecordFault(
                        scope, kind, executionId, identity,
                        new InvalidOperationException(
                            $"参与者 {participant.GetType().Name} 在已修改状态的提交中拒绝了 {kind}。"),
                        CommitPhase.Validate));
                }

                return Record(validation);
            }

            try
            {
                if (scope.HasAssignedExecutionId)
                {
                    // 编号只在转移成功提交时推进；提交期冲突属于故障，不是普通拒绝。
                    CommitExecutionId(scope.ExecutionId!.Value);
                }
            }
            catch (Exception exception)
            {
                _commitCounter++;
                return Record(RecordFault(
                    scope, kind, executionId, identity, exception, CommitPhase.Identity));
            }

            if (participants.Count > 0)
            {
                var applyContext = participantContext with { Phase = CommitPhase.Apply };
                var appliedParticipants = new List<string>();
                foreach (var participant in participants)
                {
                    try
                    {
                        participant.Apply(applyContext, scope.Facts);
                        appliedParticipants.Add(participant.GetType().Name);
                    }
                    catch (Exception exception)
                    {
                        _commitCounter++;
                        return Record(RecordFault(
                            scope, kind, executionId, identity, exception, CommitPhase.Apply,
                            appliedParticipants));
                    }
                }
            }

            // Validate 全部通过后才正式消耗提交编号；此前的普通拒绝不推进序列。
            _commitCounter++;
            scope.Commit();
            Publish(scope);

            var changed = scope.ChangedZones
                .Select(zone => new ZoneCommitInfo(ZoneIndexOf(zone), zone.Name, ZoneVersion(zone), zone.WorkbenchId, zone.Generation))
                .OrderBy(info => info.ZoneIndex)
                .ToList();

            // Lock 这类“提交时才分配编号”的转移，信封与观察者都应看到已提交的执行编号，
            // 而不是调用方传入的 null。
            var effectiveExecutionId = scope.HasAssignedExecutionId ? scope.ExecutionId : executionId;
            IReadOnlyList<QueueVersionInfo> changedQueues = Array.AsReadOnly(scope.QueueChanges
                .Select(queue => new QueueVersionInfo(QueueName(queue), queue.Version, QueueWorkbenchId(queue)))
                .ToArray());
            var envelope = CommitEnvelope.Create(
                identity, kind, effectiveExecutionId, scope.Facts, changed, changedQueues);
            _lastCommit = envelope;
            _commitEnvelopes.Add(envelope);
            if (_commitEnvelopes.Count > 256)
            {
                _commitEnvelopes.RemoveAt(0);
            }

            NotifyCommitted(kind, effectiveExecutionId, scope, identity, envelope.Facts, changedQueues);
            return Record(result);
        }
        finally
        {
            _activeScope = null;
            _commandDepth--;
        }
    }

    private static string DefaultLogicalActionId(TransitionKind kind) =>
        kind.ToString().ToLowerInvariant();

    private WorldCommandResult RecordFault(
        WorldTransitionScope scope,
        TransitionKind kind,
        int? executionId,
        CommitIdentity? identity,
        Exception exception,
        CommitPhase phase,
        IReadOnlyList<string>? appliedParticipants = null)
    {
        _commitFaulted = true;
        // ExecutionLock allocates its ID inside the transition scope; the caller's
        // executionId is intentionally null until that allocation has committed.
        var faultExecutionId = scope.HasAssignedExecutionId ? scope.ExecutionId : executionId;
        _commitFaults.Add(new CommitFaultRecord(
            IncarnationId,
            identity?.CommitId,
            kind,
            faultExecutionId,
            phase,
            new FaultSite(kind, phase, $"{kind}.{phase}"),
            exception.Message,
            scope.ChangedZones.Select(zone => zone.Name).ToList(),
            scope.Facts.Select(fact => fact.Kind).ToList(),
            appliedParticipants,
            scope.Ledger.Intents.Count,
            scope.Ledger.PlannedPrimitives,
            scope.Ledger.AppliedPrimitives,
            scope.Ledger.FactDrafts.Count));
        scope.Ledger.TryFault(_commitFaults.Count);

        return WorldCommandResult.Reject(
            WorldCommandRejection.CommitFaulted,
            $"提交在 {kind}.{phase} 阶段进入故障状态：{exception.Message}");
    }

    /// <summary>
    /// 在调用方建立的转移中执行一次工作台原子操作。Execution 不直接触达 Zone，
    /// 由 World 统一保持“提交协调者”的位置。
    /// </summary>
    internal WorkbenchHeadResult ApplyWorkbenchOperation(
        Zone zone,
        WorkbenchQueueEntry entry,
        WorldTransitionScope scope)
    {
        if (!Owns(zone)) throw new ArgumentException("执行工作台操作的目标区不属于该世界。", nameof(zone));
        if (zone.Workbench is null) throw new InvalidOperationException("该区域没有工作台。");
        return zone.TryApplyWorkbenchOperation(entry, scope);
    }

    /// <summary>在调用方建立的转移中执行一次工作台队首；执行归属仍由队列复核。</summary>
    internal WorkbenchHeadResult ExecuteWorkbenchQueueHead(Zone zone, WorldTransitionScope scope)
    {
        if (!Owns(zone)) throw new ArgumentException("执行工作台队首的目标区不属于该世界。", nameof(zone));
        if (zone.Workbench is null) throw new InvalidOperationException("该区域没有工作台。");
        return zone.Workbench.OperationQueue.TryExecuteHead(scope);
    }

    private void Publish(WorldTransitionScope scope)
    {
        // 固定区序让多个区的观察者看到同样的发布顺序，不依赖 HashSet 枚举顺序。
        foreach (var zone in new[] { Resource, Main, Secondary, Order })
        {
            if (scope.ChangedZones.Contains(zone))
            {
                zone.NotifyChanged();
            }
        }
    }

    private WorldCommandResult Record(WorldCommandResult result)
    {
        LastCommand = result;
        return result;
    }

    private List<string> ValidateForSeal()
    {
        var problems = new List<string>();
        var zones = new[] { Resource, Main, Secondary, Order };
        var seen = new HashSet<Jar>();

        foreach (var zone in zones)
        {
            if (zone.Jars.Count > zone.JarCapacity)
            {
                problems.Add($"{zone.Name} 的 jar 数量超过容量。");
            }

            if (zone.StoredLiquidCount < 0 || zone.StoredLiquidCount > zone.LiquidCapacity)
            {
                problems.Add($"{zone.Name} 的液体存量越界。");
            }

            if (zone.ReservedLiquidCount < 0 || zone.ReservedLiquidCount > zone.StoredLiquidCount)
            {
                problems.Add($"{zone.Name} 的液体预留越界。");
            }
            else if (zone.ReservedLiquidCount != 0)
            {
                problems.Add($"{zone.Name} 仍有 {zone.ReservedLiquidCount} 份液体预留未释放。");
            }

            foreach (var (type, count) in zone.LiquidStocks)
            {
                if (type == LiquidMark.Empty || count < 0 || (count > 0 && !zone.AcceptedLiquids.Contains(type)))
                    problems.Add($"{zone.Name} 的存量液性 {type} 不在接受集合内或数量非法。");
                var reserved = zone.ReservedLiquidCountForType(type);
                if (reserved < 0 || reserved > count)
                    problems.Add($"{zone.Name} 的 {type} 预留越界。");
            }

            foreach (var jar in zone.Jars)
            {
                if (!seen.Add(jar))
                {
                    problems.Add($"jar {jar.Type} 同时属于多个区。");
                }

                if (jar.ExecutionId is not null)
                {
                    problems.Add($"jar {jar.Type} 仍被运行中的执行占用。");
                }
            }
        }

        foreach (var zone in zones)
        {
            if (zone.Workbench is { } workbench)
            {
                if (workbench.OperationQueue.Count > 0)
                {
                    problems.Add($"{zone.Name} 的工作台 {workbench.OperationQueue.Count} 个队列项尚未清空。");
                }

                if (workbench.OperationQueue.HasPendingResults)
                {
                    problems.Add($"{zone.Name} 的工作台仍有未取走的结果缓存。");
                }
            }
        }

        return problems;
    }

    private bool AnyZoneContains(Jar jar) =>
        Resource.Jars.Contains(jar) || Main.Jars.Contains(jar) ||
        Secondary.Jars.Contains(jar) || Order.Jars.Contains(jar);

    /// <summary>
    /// 世界里是否已存在携带同一 <see cref="Jar.Id"/> 的另一只罐子。
    /// 引用重复由 <see cref="AnyZoneContains"/> 单独拒绝，因此这里排除自身引用。
    /// </summary>
    private bool AnyZoneHoldsJarId(Jar jar) =>
        ZoneHoldsJarId(Resource, jar) || ZoneHoldsJarId(Main, jar) ||
        ZoneHoldsJarId(Secondary, jar) || ZoneHoldsJarId(Order, jar);

    private static bool ZoneHoldsJarId(Zone zone, Jar jar)
    {
        foreach (var existing in zone.Jars)
        {
            if (!ReferenceEquals(existing, jar) && existing.Id == jar.Id)
            {
                return true;
            }
        }

        return false;
    }

    private bool Owns(Zone zone) =>
        ReferenceEquals(zone, Resource) || ReferenceEquals(zone, Main) ||
        ReferenceEquals(zone, Secondary) || ReferenceEquals(zone, Order);

    /// <summary>A 路线：资源区 → 主工作台区 → 订单区。</summary>
    public IReadOnlyList<Zone> RouteA => _routeAView;

    /// <summary>B 路线：资源区 → 主工作台区 → 从工作台区 → 订单区。</summary>
    public IReadOnlyList<Zone> RouteB => _routeBView;

    /// <summary>
    /// 订单实现路径：按先后经过的区。A 经主工作台区直接到订单区；
    /// B 经主工作台区、从工作台区再到订单区。路径属于订单领域，不是世界对象。
    /// </summary>
    public IReadOnlyList<Zone> RouteFor(OrderType type) => type switch
    {
        OrderType.A => _routeAView,
        OrderType.B => _routeBView,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// 全局世界版本：只读派生值，不是世界状态的一部分。
    /// 由各区的 Changed 回调递增；Execution 直接改 jar.ExecutionId 时显式调用 Touch。
    /// </summary>
    public int Version => _changeCounter;

    /// <summary>某个区自己的版本；只有该区状态变化时才递增。</summary>
    public int ZoneVersion(Zone zone) => _zoneVersions.GetValueOrDefault(zone);

    /// <summary>
    /// 订单路径版本：只覆盖该订单会经过的区（A：资源/主；B：资源/主/从）。
    /// 监视器按它缓存，路径外的区变化不会让这张订单重解。
    /// </summary>
    public int RouteVersion(OrderType type)
    {
        var hash = new HashCode();
        foreach (var zone in RouteFor(type))
        {
            hash.Add(ZoneVersion(zone));
        }

        return hash.ToHashCode();
    }

    /// <summary>执行直接改 jar 占用/释放时，通知相应区版本变化。</summary>
    internal void Touch(Zone zone)
    {
        GuardNotObserving("修改世界版本");
        Bump(zone);
    }

    private void Wire(Zone zone) => zone.Changed = () => Bump(zone);

    private void Bump(Zone zone)
    {
        _changeCounter++;
        _zoneVersions[zone] = ZoneVersion(zone) + 1;
    }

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

using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;
using V3Solving = global::AtbDuel.ResourceWorld.Core.Solving;
using V3Model = global::AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// 一个可独立运行的 V3 世界会话。宿主只通过稳定 ID、命令结果和快照与规则世界交互。
/// 会话创建线程是唯一读写线程；宿主负责显式推进，不启动后台线程。
/// </summary>
public sealed partial class V3WorldSession : IDisposable
{
    private readonly V3Domain.World _world;
    private readonly V3ContractMapper _mapper;
    private readonly V3SnapshotProjector _projector;
    private readonly V3CommitSnapshotCache _commitSnapshotCache = new();
    private readonly V3ExecutionEventProjector _executionEventProjector;
    private readonly V3ResourceAddressResolver _addressResolver;
    private readonly V3Solving.WorldScheduler _scheduler;
    private readonly int _ownerThreadId;
    private readonly V3SessionIdentityRegistry _identities = new();
    private readonly List<V3CommitRecord> _commits = [];
    private IDisposable? _commitSubscription;
    private const int CommitBufferCapacity = 256;
    private readonly List<string> _observerErrors = [];
    private bool _disposed;
    private bool _notifying;
    private bool _faulted;
    private int _schedulerTick;
    private long _sessionRevision;

    private V3WorldSession(V3WorldOptions options, Action<V3Domain.World>? configureCoreWorld = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ownerThreadId = Environment.CurrentManagedThreadId;
        Id = options.WorldId is { } pinnedWorldId && pinnedWorldId != Guid.Empty
            ? new V3WorldId(pinnedWorldId)
            : V3WorldId.New();
        _mapper = new V3ContractMapper(options.ShapeCatalog);

        var main = options.MainWorkbench is null ? null : _mapper.CreateCoreWorkbench(options.MainWorkbench);
        var secondary = options.SecondaryWorkbench is null ? null : _mapper.CreateCoreWorkbench(options.SecondaryWorkbench);
        if (main is not null && secondary is not null && main.Id == secondary.Id)
            throw new ArgumentException("主工作台与次工作台不能使用相同身份。", nameof(options));
        _world = new V3Domain.World(
            main,
            secondary,
            additionalTypeIds: _mapper.ShapeCatalog.Select(shape => new V3Domain.JarTypeId(shape.Id)),
            resourceJarCapacity: options.ResourceJarCapacity,
            resourceLiquidCapacity: options.ResourceLiquidCapacity,
            resourceAcceptedLiquids: options.ResourceAcceptedLiquids?.Select(liquid => V3ContractMapper.ToCore(liquid)));
        _projector = new V3SnapshotProjector(_world, _identities, _mapper);
        _executionEventProjector = new V3ExecutionEventProjector(_world, _mapper);
        _addressResolver = new V3ResourceAddressResolver(_world, _identities);

        // Commit participants must be registered before the first bootstrap transition.
        configureCoreWorld?.Invoke(_world);

        if (main is not null) _identities.RegisterWorkbench(main);
        if (secondary is not null) _identities.RegisterWorkbench(secondary);

        if (options.InitialResourceLiquidCount < 0)
            throw new ArgumentOutOfRangeException(nameof(options.InitialResourceLiquidCount));
        if (options.InitialResourceLiquidCount > 0)
        {
            var liquid = V3ContractMapper.ToCore(options.InitialResourceLiquidType);
            if (liquid == V3Domain.LiquidMark.Empty)
                throw new ArgumentException("初始资源区液体数量大于零时必须指定阴液或阳液。", nameof(options));
            EnsureBootstrap(_world.BootstrapAddLiquid(_world.Resource, liquid, options.InitialResourceLiquidCount));
        }

        foreach (var seed in options.InitialJars ?? Array.Empty<V3InitialJar>())
        {
            if (seed is null)
                throw new ArgumentException("初始 Jar 条目不能为空。", nameof(options));
            var zone = GetCoreZone(seed.Zone);
            if (zone.IsWorkbenchSlot && zone.Workbench is null)
                throw new ArgumentException($"初始 Jar 不能放入空工作台槽位：{seed.Zone}。", nameof(options));
            var jar = seed.Identity is { } identity
                ? new V3Domain.Jar(_mapper.ToCore(seed.Type), new V3Domain.JarId(identity))
                : new V3Domain.Jar(_mapper.ToCore(seed.Type));
            EnsureBootstrap(_world.BootstrapAddJar(zone, jar));
        }

        EnsureBootstrap(_world.Seal());
        _scheduler = new V3Solving.WorldScheduler(_world);
        _commitSubscription = _world.ObserveCommits(OnCommitted);
    }

    public static string ApiVersion => V3ApiVersion.Version;

    public V3WorldId Id { get; }

    public bool IsDisposed => _disposed;

    public event EventHandler<V3StateChangedEventArgs>? StateChanged;

    public IReadOnlyList<string> ObserverErrors
    {
        get
        {
            EnsureReadable();
            return Array.AsReadOnly(_observerErrors.ToArray());
        }
    }

    public static V3WorldSession Create(V3WorldOptions? options = null) =>
        new(options ?? new V3WorldOptions());

    /// <summary>
    /// Internal composition seam for registering Core commit participants before
    /// the first bootstrap transition. Kept internal so external hosts cannot mutate Core wiring.
    /// </summary>
    internal static V3WorldSession CreateWithCoreConfiguration(
        V3WorldOptions options,
        Action<V3Domain.World> configureCoreWorld)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configureCoreWorld);
        return new V3WorldSession(options, configureCoreWorld);
    }

    /// <summary>创建一个尚未装配的工作台实例；创建本身不改变 World，随后可 Attach 到空槽。</summary>
    public V3WorkbenchId CreateWorkbench(V3WorkbenchDefinition definition)
    {
        EnsureWritable();
        ArgumentNullException.ThrowIfNull(definition);
        var workbench = _mapper.CreateCoreWorkbench(definition);
        var id = V3ContractMapper.ToApi(workbench.Id);
        if (_identities.ContainsWorkbench(id))
            throw new ArgumentException($"Workbench 身份重复：{id}。", nameof(definition));

        _identities.RegisterWorkbench(workbench);
        NotifyStateChanged("workbench-created");
        return id;
    }

    public V3CommandResult AttachWorkbench(V3Zone slot, V3WorkbenchId workbenchId)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (slot is not (V3Zone.Main or V3Zone.Secondary))
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "只能装配到 Main 或 Secondary 工作台槽位。");
        if (!_identities.TryGetWorkbench(workbenchId, out var workbench))
            return V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Workbench：{workbenchId}。");

        var result = _world.TryAttachWorkbench(GetCoreZone(slot), workbench);
        var apiResult = Map(result);
        TrackFault(result);
        if (apiResult.Accepted) NotifyStateChanged("workbench-attached");
        return apiResult;
    }

    public V3CommandResult DetachWorkbench(V3Zone slot)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (slot is not (V3Zone.Main or V3Zone.Secondary))
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "只能卸载 Main 或 Secondary 工作台槽位。");

        var result = _world.TryDetachWorkbench(GetCoreZone(slot));
        var apiResult = Map(result);
        TrackFault(result);
        if (apiResult.Accepted) NotifyStateChanged("workbench-detached");
        return apiResult;
    }

    public V3CommandResult AddJar(
        V3ResourceAddress target,
        V3JarType type,
        out V3JarId jarId)
    {
        jarId = default;
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(target, out var zone, out var addressError)) return addressError;

        V3Domain.Jar jar;
        try { jar = new V3Domain.Jar(_mapper.ToCore(type)); }
        catch (ArgumentException exception) { return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message); }
        return AddJarToWorld(zone, jar, out jarId);
    }

    /// <summary>
    /// 以宿主指定的稳定身份创建一只 Jar，用于存档恢复与命令日志重放：
    /// 同一份日志重放后，同一只 Jar 仍然是同一只 Jar。身份已被世界里另一只 Jar 占用时按重复身份拒绝。
    /// <paramref name="identity"/> 传 <see langword="null"/> 时等价于 <see cref="AddJar(V3ResourceAddress,V3JarType,out V3JarId)"/>。
    /// </summary>
    public V3CommandResult AddJar(
        V3ResourceAddress target,
        V3JarType type,
        Guid? identity,
        out V3JarId jarId)
    {
        jarId = default;
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(target, out var zone, out var addressError)) return addressError;

        V3Domain.Jar jar;
        try
        {
            jar = identity is { } pinned
                ? new V3Domain.Jar(_mapper.ToCore(type), new V3Domain.JarId(pinned))
                : new V3Domain.Jar(ToCore(type));
        }
        catch (ArgumentException exception)
        {
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message);
        }
        return AddJarToWorld(zone, jar, out jarId);
    }

    public V3CommandResult RemoveJar(V3ResourceAddress source, V3JarId jarId)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(source, out var zone, out var addressError)) return addressError;
        if (!_world.TryGetJar(new V3Domain.JarId(jarId.Value), out var jar))
            return V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Jar：{jarId}。");

        var result = _world.TryRemoveJar(zone, jar);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted)
        {
            NotifyStateChanged("jar-removed");
        }
        return apiResult;
    }

    public V3CommandResult TransferJar(
        V3ResourceAddress source,
        V3ResourceAddress target,
        V3JarId jarId)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveCoreAddress(source, out var coreSource, out var sourceError)) return sourceError;
        if (!TryResolveCoreAddress(target, out var coreTarget, out var targetError)) return targetError;
        if (!_world.TryGetJar(new V3Domain.JarId(jarId.Value), out var jar))
            return V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Jar：{jarId}。");

        var result = _world.TryTransferJar(coreSource, coreTarget, jar);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted) NotifyStateChanged("jar-transfer-registered");
        return apiResult;
    }

    public V3CommandResult AddLiquid(V3ResourceAddress target, V3Liquid type, int count)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(target, out var zone, out var addressError)) return addressError;
        V3Domain.LiquidMark liquid;
        try { liquid = V3ContractMapper.ToCore(type); }
        catch (ArgumentOutOfRangeException exception)
        {
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message);
        }
        var result = _world.TryAddLiquid(zone, liquid, count);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted) NotifyStateChanged("liquid-added");
        return apiResult;
    }

    /// <summary>
    /// 按"区内当前液种"移除散装液。只在区内恰好只有一种液性时可用；
    /// 多液性的普通区必须用带 <paramref name="type"/> 的重载，否则返回 <see cref="V3ErrorCode.InvalidArgument"/>。
    /// </summary>
    public V3CommandResult RemoveLiquid(V3ResourceAddress source, int count)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(source, out var zone, out var addressError)) return addressError;
        var result = _world.TryRemoveLiquid(zone, count);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted) NotifyStateChanged("liquid-removed");
        return apiResult;
    }

    /// <summary>按指定液性移除散装液；多液性的普通区只能用本重载。</summary>
    public V3CommandResult RemoveLiquid(V3ResourceAddress source, V3Liquid type, int count)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(source, out var zone, out var addressError)) return addressError;
        V3Domain.LiquidMark liquid;
        try { liquid = V3ContractMapper.ToCore(type); }
        catch (ArgumentOutOfRangeException exception)
        {
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message);
        }
        var result = _world.TryRemoveLiquid(zone, liquid, count);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted) NotifyStateChanged("liquid-removed");
        return apiResult;
    }

    /// <summary>按资源地址转移一份散装液；数量单位与 Core 的单件 LiquidTransfer 一致。</summary>
    public V3CommandResult TransferLiquid(
        V3ResourceAddress source,
        V3ResourceAddress target,
        V3Liquid type)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveCoreAddress(source, out var coreSource, out var sourceError)) return sourceError;
        if (!TryResolveCoreAddress(target, out var coreTarget, out var targetError)) return targetError;

        V3Domain.LiquidMark liquid;
        try { liquid = ToCore(type); }
        catch (ArgumentOutOfRangeException exception)
        {
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message);
        }
        var result = _world.TryTransferLiquid(coreSource, coreTarget, liquid);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted) NotifyStateChanged("liquid-transfer-registered");
        return apiResult;
    }

    public V3OrderPreview PreviewOrder(V3OrderRequest request)
    {
        EnsureReadable();
        if (_faulted || _world.IsCommitFaulted)
            return RejectedPreview(V3ErrorCode.WorldFaulted, "V3 World 已进入提交故障状态。");

        var validation = TryCreateOrderDemand(request, out var demand);
        if (!validation.Accepted)
            return RejectedPreview(validation.ErrorCode, validation.Message ?? "订单需求无效。", validation.DetailCode);

        V3Solving.OrderPlanPreview prepared;
        try
        {
            prepared = V3Solving.OrderPlanPreview.Prepare(_world, demand!);
        }
        catch (InvalidOperationException exception)
        {
            return RejectedPreview(V3ErrorCode.NotFeasible, exception.Message, "OrderNotFeasible", demand!.TotalJars);
        }

        // 预检中的业务拒绝映射为 NotFeasible；预览投影/排序等程序错误必须向上传播，
        // 不能伪装成订单不可行。
        return CaptureOrderPreview(prepared);
    }

    public V3CommandResult StartOrder(V3OrderRequest request, out V3ExecutionHandle executionHandle)
    {
        executionHandle = default;
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;

        var validation = TryCreateOrderDemand(request, out var demand);
        if (!validation.Accepted) return validation;

        if (!_scheduler.TryStart(demand!, out var execution) || execution is null)
        {
            if (_world.IsCommitFaulted)
            {
                _faulted = true;
                NotifyStateChanged("order-start-faulted");
                var faultMessage = _world.LastCommand.Message;
                return V3CommandResult.Reject(
                    V3ErrorCode.WorldFaulted,
                    string.IsNullOrWhiteSpace(faultMessage)
                        ? "订单启动提交未能完成；V3 World 已进入故障状态。"
                        : faultMessage);
            }

            return V3CommandResult.Reject(V3ErrorCode.NotFeasible, "当前世界无法规划或启动该订单。");
        }

        executionHandle = V3ExecutionHandle.New();
        _identities.RegisterExecution(executionHandle, execution);
        NotifyStateChanged("order-started");
        return V3CommandResult.Success(executionHandle.Value);
    }

    /// <summary>按稳定句柄终止一个尚未结束的执行，并释放它持有的资源锁与预留。</summary>
    public V3CommandResult AbortExecution(V3ExecutionHandle handle, string reason)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (string.IsNullOrWhiteSpace(reason))
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "终止原因不能为空。");
        if (!_identities.TryGetExecution(handle, out var execution))
            return V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Execution：{handle}。");
        if (execution.State is V3Solving.ExecutionState.Delivered or V3Solving.ExecutionState.Aborted or V3Solving.ExecutionState.Failed or V3Solving.ExecutionState.Faulted)
            return V3CommandResult.Reject(V3ErrorCode.RuleRejected, "终态 Execution 不能再次终止。", "ExecutionTerminal");

        try
        {
            execution.Abort(reason);
        }
        catch (InvalidOperationException exception)
        {
            if (_world.IsCommitFaulted)
            {
                _faulted = true;
                return V3CommandResult.Reject(V3ErrorCode.WorldFaulted, exception.Message);
            }

            return V3CommandResult.Reject(V3ErrorCode.RuleRejected, exception.Message);
        }

        if (_world.IsCommitFaulted || execution.State == V3Solving.ExecutionState.Faulted)
        {
            _faulted = true;
            NotifyStateChanged("execution-abort-faulted");
            return V3CommandResult.Reject(
                V3ErrorCode.WorldFaulted,
                "终止执行的提交未能完成；V3 World 已进入故障状态。");
        }

        NotifyStateChanged("execution-aborted");
        return V3CommandResult.Success(handle.Value);
    }

    public V3SchedulerTick AdvanceTick()
    {
        EnsureWritable();
        var tick = _scheduler.Tick();
        _schedulerTick++;
        if (_world.IsCommitFaulted)
            _faulted = true;
        NotifyStateChanged("scheduler-tick");
        return new V3SchedulerTick(tick.Events, tick.Waiting, tick.Pumped, tick.Blocked,
            Array.AsReadOnly(tick.BlockReasons.ToArray()));
    }

    public IReadOnlyList<V3SchedulerTick> AdvanceTicks(int count)
    {
        EnsureWritable();
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        var results = new List<V3SchedulerTick>(count);
        for (var i = 0; i < count; i++) results.Add(AdvanceTick());
        return Array.AsReadOnly(results.ToArray());
    }

    public V3SchedulerRun RunUntilIdle(int maxTicks = 10_000)
    {
        EnsureWritable();
        if (maxTicks <= 0) throw new ArgumentOutOfRangeException(nameof(maxTicks));
        var run = _scheduler.RunUntilIdle(maxTicks);
        _schedulerTick += run.Ticks;
        if (_world.IsCommitFaulted)
            _faulted = true;
        NotifyStateChanged("scheduler-run");
        return new V3SchedulerRun(run.Ticks, run.Events, run.Blocked);
    }

    public bool TryGetExecution(V3ExecutionHandle handle, out V3ExecutionSnapshot? snapshot)
    {
        EnsureReadable();
        if (!_identities.TryGetExecution(handle, out var execution))
        {
            snapshot = null;
            return false;
        }

        snapshot = _projector.CaptureExecution(execution);
        return true;
    }

    public V3WorldSnapshot CaptureSnapshot()
    {
        EnsureReadable();
        return _projector.CaptureSnapshot(Id, _sessionRevision, _faulted || _world.IsCommitFaulted, _schedulerTick);
    }

    /// <summary>
    /// 读取 <paramref name="afterCommitId"/> 之后成功提交的公开记录（ADR-0010 D2）。
    /// 记录是向前追加的事实，只覆盖最近有界条数；返回空列表表示没有更新的提交，
    /// 不表示世界没有变化（提交缓冲被淘汰时宿主可用 CommitId 间隙判断）。
    /// </summary>
    public IReadOnlyList<V3CommitRecord> GetCommits(long afterCommitId = 0, int maxCount = 128)
    {
        EnsureReadable();
        if (maxCount <= 0) return Array.Empty<V3CommitRecord>();
        return Array.AsReadOnly(_commits
            .Where(record => record.CommitId > afterCommitId)
            .OrderBy(record => record.CommitId)
            .Take(maxCount)
            .ToArray());
    }

    /// <summary>最近一次成功提交的编号；尚无可读记录时为 0。</summary>
    public long LastCommitId
    {
        get
        {
            EnsureReadable();
            return _commits.Count == 0 ? 0 : _commits[^1].CommitId;
        }
    }

    /// <summary>
    /// 读取一次执行的全部过程事件（ADR-0010 D3）。执行进入终态后仍可查询，
    /// 使宿主能在交付之后继续读到"交付了什么"。
    /// </summary>
    public IReadOnlyList<V3ExecutionEvent> GetExecutionEvents(V3ExecutionHandle handle)
    {
        EnsureReadable();
        if (!_identities.TryGetExecution(handle, out var execution))
            throw new ArgumentException($"找不到 Execution：{handle}。", nameof(handle));

        return _executionEventProjector.Project(handle, execution, Id);
    }

    internal void EnsureCanDispose()
    {
        EnsureOwnerThread();
        if (_notifying) throw new InvalidOperationException("状态变化通知中不能关闭 V3 Session。");
    }

    public void Dispose()
    {
        if (_disposed) return;
        EnsureCanDispose();
        _disposed = true;
        StateChanged = null;
        _commitSubscription?.Dispose();
        _commitSubscription = null;
        _commits.Clear();
        _identities.Clear();
        _observerErrors.Clear();
        GC.SuppressFinalize(this);
    }

    private void OnCommitted(V3Domain.WorldCommitRecord record)
    {
        IReadOnlyList<V3ZoneSnapshot>? zones = null;
        IReadOnlyList<V3WorkbenchSnapshot>? workbenches = null;
        var snapshotCaptureFailed = record.SnapshotCaptureFailed;
        if (record.SnapshotCaptureFailed)
        {
            AddObserverError($"提交 #{record.CommitId} 快照捕获失败：记录不含区快照。");
        }

        if (record.Snapshot is { } snapshot)
        {
            try
            {
                zones = Array.AsReadOnly(snapshot.Zones
                    .Select(zone => _commitSnapshotCache.CaptureZone(zone, _projector))
                    .ToArray());
                workbenches = Array.AsReadOnly(snapshot.Zones
                    .Where(zone => zone.Workbench is not null)
                    .Select(zone => _commitSnapshotCache.CaptureWorkbench(zone, _projector))
                    .ToArray());
            }
            catch (Exception exception)
            {
                // 投影失败不能把已提交的事实从观察流里抹掉：降级为无快照记录并留下诊断。
                zones = null;
                workbenches = null;
                snapshotCaptureFailed = true;
                AddObserverError(
                    $"提交 #{record.CommitId} 快照投影失败：{exception.GetType().Name}：{exception.Message}");
            }
        }

        _commits.Add(new V3CommitRecord(
            Id,
            record.CommitId,
            record.Transition,
            record.ExecutionId,
            record.WorldVersion,
            Array.AsReadOnly(record.Facts.ToArray()),
            zones,
            snapshotCaptureFailed,
            workbenches,
            Array.AsReadOnly(record.MovementRegistrations
                .Select(item => new V3MovementRegistration(
                    item.RegistrationId,
                    item.Boundary,
                    item.Origin,
                    item.ExecutionId,
                    item.Position,
                    item.JarCount,
                    V3ContractMapper.ToApi(item.LiquidType),
                    item.LiquidCount))
                .ToArray())));

        if (_commits.Count > CommitBufferCapacity)
            _commits.RemoveRange(0, _commits.Count - CommitBufferCapacity);
    }

    private void AddObserverError(string message)
    {
        _observerErrors.Add(message);
        if (_observerErrors.Count > 32) _observerErrors.RemoveAt(0);
    }

    /// <summary>
    /// 取得罐子的对外身份。身份由 Core 侧 <see cref="V3Domain.Jar.Id"/> 派生，
    /// 因此同一只罐子在任何会话与重放中都对应同一个 <see cref="V3JarId"/>；
    /// Runtime 不再生成自己的身份，避免重放后身份漂移。
    /// </summary>
    private V3CommandResult AddJarToWorld(
        V3Domain.Zone zone,
        V3Domain.Jar jar,
        out V3JarId jarId)
    {
        jarId = V3SessionIdentityRegistry.GetJarId(jar);
        var result = _world.TryAddJar(zone, jar);
        TrackFault(result);
        if (!result.Accepted)
        {
            jarId = default;
            return Map(result);
        }

        NotifyStateChanged("jar-added");
        return V3CommandResult.Success(jarId.Value);
    }

    private V3CommandResult TryCreateOrderDemand(
        V3OrderRequest? request,
        out V3Solving.OrderDemand? demand)
    {
        demand = null;
        if (request is null || request.Counts is null || request.Counts.Count == 0)
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "订单需求不能为空.");
        if (request.Type is not (V3OrderType.A or V3OrderType.B))
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "未知订单类型。");

        try
        {
            var counts = new Dictionary<V3Domain.JarType, int>();
            foreach (var pair in request.Counts)
                counts.Add(ToCore(pair.Key), pair.Value);
            demand = new V3Solving.OrderDemand(
                request.Type == V3OrderType.A ? V3Domain.OrderType.A : V3Domain.OrderType.B,
                counts);
            if (demand.Counts.Count > 9 || demand.TotalJars > 9)
            {
                demand = null;
                return V3CommandResult.Reject(
                    V3ErrorCode.InvalidArgument,
                    $"订单最多 9 种 JarType 且总件数必须为 1–9，当前 {counts.Count} 种 / {counts.Values.Sum()} 件。");
            }
            return V3CommandResult.Success();
        }
        catch (ArgumentException exception)
        {
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message);
        }
    }

    private V3OrderPreview CaptureOrderPreview(V3Solving.OrderPlanPreview prepared) =>
        _projector.CaptureOrderPreview(prepared, _sessionRevision);

    private V3OrderPreview RejectedPreview(
        V3ErrorCode errorCode,
        string message,
        string? detailCode = null,
        int totalJars = 0) =>
        _projector.RejectedPreview(errorCode, message, _sessionRevision, detailCode, totalJars);

    private bool TryResolveAddress(V3ResourceAddress address, out V3Domain.Zone zone, out V3CommandResult error)
    {
        var resolved = _addressResolver.TryResolve(address, out zone, out _, out error);
        return resolved;
    }

    private bool TryResolveCoreAddress(
        V3ResourceAddress address,
        out V3Domain.ResourceRef resourceRef,
        out V3CommandResult error)
    {
        var resolved = _addressResolver.TryResolve(address, out _, out resourceRef, out error);
        return resolved;
    }

    private V3Domain.Zone GetCoreZone(V3Zone zone) => _addressResolver.GetCoreZone(zone);

    private V3CommandResult? CheckWritable()
    {
        if (_disposed) return V3CommandResult.Reject(V3ErrorCode.Disposed, "V3 Session 已关闭。");
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            return V3CommandResult.Reject(V3ErrorCode.WrongThread, "V3 Session 只能由创建线程读写。");
        if (_notifying) return V3CommandResult.Reject(V3ErrorCode.ReentrantMutation, "状态变化通知中不能重入写命令。");
        if (_faulted || _world.IsCommitFaulted)
            return V3CommandResult.Reject(V3ErrorCode.WorldFaulted, "V3 World 已进入提交故障状态。");
        return null;
    }

    private void EnsureWritable()
    {
        if (CheckWritable() is { } rejected)
            throw new InvalidOperationException(rejected.Message ?? rejected.ErrorCode.ToString());
    }

    private void EnsureReadable()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(V3WorldSession));
        EnsureOwnerThread();
    }

    private void EnsureOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("V3 Session 只能由创建线程访问。");
    }

    private void TrackFault(V3Domain.WorldCommandResult result)
    {
        if (result.Rejection == V3Domain.WorldCommandRejection.CommitFaulted) _faulted = true;
    }

    private void NotifyStateChanged(string reason)
    {
        _sessionRevision++;
        var handlers = StateChanged;
        if (handlers is null) return;

        _notifying = true;
        try
        {
            var args = new V3StateChangedEventArgs(Id, _world.Version, _sessionRevision, _schedulerTick, reason);
            foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<V3StateChangedEventArgs>>())
            {
                try { handler(this, args); }
                catch (Exception exception)
                {
                    AddObserverError(exception.ToString());
                }
            }
        }
        finally
        {
            _notifying = false;
        }
    }

    private static void EnsureBootstrap(V3Domain.WorldCommandResult result)
    {
        if (!result.Accepted)
            throw new ArgumentException(result.Message ?? result.Rejection.ToString());
    }

    private static V3CommandResult Map(V3Domain.WorldCommandResult result)
    {
        if (result.Accepted)
        {
            return result.MovementRegistrationId is { } registrationId &&
                   result.MovementChannelPosition is { } position
                ? V3CommandResult.Registered(registrationId, position)
                : V3CommandResult.Success();
        }
        var error = result.Rejection switch
        {
            V3Domain.WorldCommandRejection.InvalidArgument => V3ErrorCode.InvalidArgument,
            V3Domain.WorldCommandRejection.NotOwner => V3ErrorCode.RuleRejected,
            V3Domain.WorldCommandRejection.Capacity => V3ErrorCode.Capacity,
            V3Domain.WorldCommandRejection.WorldSealed => V3ErrorCode.WorldSealed,
            V3Domain.WorldCommandRejection.ReentrantMutation => V3ErrorCode.ReentrantMutation,
            V3Domain.WorldCommandRejection.CommitFaulted => V3ErrorCode.WorldFaulted,
            V3Domain.WorldCommandRejection.InvalidState or V3Domain.WorldCommandRejection.InvariantViolation => V3ErrorCode.RuleRejected,
            _ => V3ErrorCode.InternalError,
        };
        return V3CommandResult.Reject(error, result.Message ?? result.Rejection.ToString(), result.SlotCode?.ToString());
    }

    private V3Domain.JarType ToCore(V3JarType type) => _mapper.ToCore(type);
    private static V3Domain.LiquidMark ToCore(V3Liquid liquid) => V3ContractMapper.ToCore(liquid);
}

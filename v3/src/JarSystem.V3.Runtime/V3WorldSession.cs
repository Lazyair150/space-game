using JarSystem.V3.Contracts;
using V3Domain = global::JarSystem.V3.Core.Domain;
using V3Solving = global::JarSystem.V3.Core.Solving;
using V3Model = global::JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Runtime;

/// <summary>
/// 一个可独立运行的 V3 世界会话。宿主只通过稳定 ID、命令结果和快照与规则世界交互。
/// 会话创建线程是唯一读写线程；宿主负责显式推进，不启动后台线程。
/// </summary>
public sealed class V3WorldSession : IDisposable
{
    private readonly V3Domain.World _world;
    private readonly IReadOnlyList<V3ShapeDefinition> _shapeCatalog;
    private readonly Dictionary<string, V3ShapeDefinition> _shapeByName;
    private readonly Dictionary<int, V3ShapeDefinition> _shapeById;
    private readonly V3Solving.WorldScheduler _scheduler;
    private readonly int _ownerThreadId;
    private readonly Dictionary<V3WorkbenchId, V3Domain.Workbench> _workbenches = [];
    private readonly Dictionary<V3JarId, V3Domain.Jar> _jars = [];
    private readonly Dictionary<V3Domain.Jar, V3JarId> _jarIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<V3ExecutionHandle, V3Solving.Execution> _executions = [];
    private readonly Dictionary<V3Solving.Execution, V3ExecutionHandle> _executionHandles =
        new(ReferenceEqualityComparer.Instance);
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
        Id = V3WorldId.New();
        _shapeCatalog = ValidateShapeCatalog(options.ShapeCatalog);
        _shapeByName = _shapeCatalog.ToDictionary(shape => shape.Name, StringComparer.Ordinal);
        _shapeById = _shapeCatalog.ToDictionary(shape => shape.Id);

        var main = options.MainWorkbench is null ? null : CreateCoreWorkbench(options.MainWorkbench);
        var secondary = options.SecondaryWorkbench is null ? null : CreateCoreWorkbench(options.SecondaryWorkbench);
        if (main is not null && secondary is not null && main.Id == secondary.Id)
            throw new ArgumentException("主工作台与次工作台不能使用相同身份。", nameof(options));
        _world = new V3Domain.World(
            main,
            secondary,
            additionalTypeIds: _shapeCatalog.Select(shape => new V3Domain.JarTypeId(shape.Id)),
            resourceJarCapacity: options.ResourceJarCapacity,
            resourceLiquidCapacity: options.ResourceLiquidCapacity,
            resourceAcceptedLiquids: options.ResourceAcceptedLiquids?.Select(ToCore));

        // Commit participants must be registered before the first bootstrap transition.
        configureCoreWorld?.Invoke(_world);

        if (main is not null) RegisterWorkbench(main);
        if (secondary is not null) RegisterWorkbench(secondary);

        if (options.InitialResourceLiquidCount < 0)
            throw new ArgumentOutOfRangeException(nameof(options.InitialResourceLiquidCount));
        if (options.InitialResourceLiquidCount > 0)
        {
            var liquid = ToCore(options.InitialResourceLiquidType);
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
                ? new V3Domain.Jar(ToCore(seed.Type), new V3Domain.JarId(identity))
                : new V3Domain.Jar(ToCore(seed.Type));
            EnsureBootstrap(_world.BootstrapAddJar(zone, jar));
            RegisterJar(jar);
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
        var workbench = CreateCoreWorkbench(definition);
        var id = ToApi(workbench.Id);
        if (_workbenches.ContainsKey(id))
            throw new ArgumentException($"Workbench 身份重复：{id}。", nameof(definition));

        RegisterWorkbench(workbench);
        NotifyStateChanged("workbench-created");
        return id;
    }

    public V3CommandResult AttachWorkbench(V3Zone slot, V3WorkbenchId workbenchId)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (slot is not (V3Zone.Main or V3Zone.Secondary))
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "只能装配到 Main 或 Secondary 工作台槽位。");
        if (!_workbenches.TryGetValue(workbenchId, out var workbench))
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
        try { jar = new V3Domain.Jar(ToCore(type)); }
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
                ? new V3Domain.Jar(ToCore(type), new V3Domain.JarId(pinned))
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
        if (!_jars.TryGetValue(jarId, out var jar))
            return V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Jar：{jarId}。");

        var result = _world.TryRemoveJar(zone, jar);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted)
        {
            _jars.Remove(jarId);
            _jarIds.Remove(jar);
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
        if (!_jars.TryGetValue(jarId, out var jar))
            return V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Jar：{jarId}。");

        var result = _world.TryTransferJar(coreSource, coreTarget, jar);
        TrackFault(result);
        var apiResult = Map(result);
        if (apiResult.Accepted) NotifyStateChanged("jar-transferred");
        return apiResult;
    }

    public V3CommandResult AddLiquid(V3ResourceAddress target, V3Liquid type, int count)
    {
        var guard = CheckWritable();
        if (guard is { } rejected) return rejected;
        if (!TryResolveAddress(target, out var zone, out var addressError)) return addressError;
        V3Domain.LiquidMark liquid;
        try { liquid = ToCore(type); }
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
        if (apiResult.Accepted) NotifyStateChanged("liquid-transferred");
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

        V3Solving.Execution prepared;
        try
        {
            prepared = V3Solving.Execution.PrepareForStart(_world, demand!);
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
        _executions.Add(executionHandle, execution);
        _executionHandles.Add(execution, executionHandle);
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
        if (!_executions.TryGetValue(handle, out var execution))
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
        if (!_executions.TryGetValue(handle, out var execution))
        {
            snapshot = null;
            return false;
        }

        snapshot = CaptureExecution(execution);
        return true;
    }

    public V3WorldSnapshot CaptureSnapshot()
    {
        EnsureReadable();
        var zones = new[]
        {
            CaptureZone(V3Zone.Resource, _world.Resource),
            CaptureZone(V3Zone.Main, _world.Main),
            CaptureZone(V3Zone.Secondary, _world.Secondary),
            CaptureZone(V3Zone.Order, _world.Order),
        };
        var workbenches = _workbenches
            .Select(pair => CaptureWorkbench(pair.Key, pair.Value))
            .OrderBy(item => item.Id.Value)
            .ToArray();
        var executions = _executions
            .Select(pair => CaptureExecution(pair.Value))
            .ToArray();

        return new V3WorldSnapshot(
            Id,
            _world.Version,
            _sessionRevision,
            _world.IsSealed,
            _faulted || _world.IsCommitFaulted,
            _schedulerTick,
            Array.AsReadOnly(zones),
            Array.AsReadOnly(workbenches),
            Array.AsReadOnly(executions),
            _shapeCatalog);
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
        if (!_executions.TryGetValue(handle, out var execution))
            throw new ArgumentException($"找不到 Execution：{handle}。", nameof(handle));

        static V3ExecutionJar ProjectJar(V3WorldSession session, V3Domain.Jar jar) =>
            new(GetJarId(jar), session.ToApi(jar.Type).Shape, V3WorldSession.ToApi(jar.Type.Liquid));

        var events = new List<V3ExecutionEvent>(execution.Events.Count);
        foreach (var item in execution.Events)
        {
            IReadOnlyList<V3DeliveredJar>? delivered = null;
            if (item.Kind == V3Solving.ExecutionEventKind.Delivered && item.Jars is { Count: > 0 } deliveredJars)
            {
                delivered = Array.AsReadOnly(deliveredJars
                    .Select(jar => new V3DeliveredJar(GetJarId(jar), ToApi(jar.Type).Shape, ToApi(jar.Type.Liquid)))
                    .ToArray());
            }

            IReadOnlyList<V3ExecutionJar>? jars = item.Jars is { Count: > 0 } participants
                ? Array.AsReadOnly(participants.Select(jar => ProjectJar(this, jar)).ToArray())
                : null;
            IReadOnlyList<V3ExecutionJarMove>? moves = item.JarMoves is { Count: > 0 } jarMoves
                ? Array.AsReadOnly(jarMoves.Select(move => new V3ExecutionJarMove(
                    GetJarId(move.Jar),
                    ToApi(move.Type).Shape,
                    ToApi(move.Type.Liquid),
                    item.FromZone ?? string.Empty,
                    item.ToZone ?? string.Empty,
                    move.SourceIndex,
                    move.TargetIndex)).ToArray())
                : null;
            IReadOnlyList<V3ExecutionJarChange>? changes = item.JarChanges is { Count: > 0 } jarChanges
                ? Array.AsReadOnly(jarChanges.Select(change => new V3ExecutionJarChange(
                    GetJarId(change.Jar),
                    ToApi(change.Before).Shape,
                    ToApi(change.Before).Liquid,
                    ToApi(change.After).Shape,
                    ToApi(change.After).Liquid,
                    change.Zone,
                    change.SlotIndex)).ToArray())
                : null;
            var liquidMove = item.Liquid is { } liquid
                ? new V3ExecutionLiquidMove(ToApi(liquid.Type), liquid.Moved, liquid.Remaining)
                : null;
            var jarTransfer = item.JarTransfer is { } transfer
                ? new V3ExecutionJarTransfer(transfer.Requested, transfer.Moved, transfer.Remaining)
                : null;
            IReadOnlyList<V3ExecutionLiquidReservationChange>? reservationChanges =
                item.LiquidReservationChanges is { Count: > 0 } reservationItems
                    ? Array.AsReadOnly(reservationItems.Select(reservation => new V3ExecutionLiquidReservationChange(
                        ToApi(reservation.Zone),
                        ToApi(reservation.Type),
                        reservation.Reserved,
                        reservation.Consumed,
                        reservation.Released,
                        reservation.Remaining)).ToArray())
                    : null;
            IReadOnlyList<V3ExecutionJarLockChange>? lockChanges =
                item.JarLockChanges is { Count: > 0 } lockItems
                    ? Array.AsReadOnly(lockItems.Select(change => new V3ExecutionJarLockChange(
                        GetJarId(change.Jar),
                        change.Zone,
                        change.PreviousExecutionId,
                        change.ExecutionId)).ToArray())
                    : null;
            IReadOnlyList<V3ExecutionQueueCancellationChange>? queueCancellationChanges =
                item.QueueCancellationChanges is { Count: > 0 } queueItems
                    ? Array.AsReadOnly(queueItems.Select(change => new V3ExecutionQueueCancellationChange(
                        change.Zone,
                        change.CancelledEntries,
                        change.DiscardedResults,
                        change.CancelledItems is { Count: > 0 } cancelledItems
                            ? Array.AsReadOnly(cancelledItems.Select(entry => new V3ExecutionQueueEntryCancellation(
                                entry.ExecutionId, new V3JarId(entry.JarId.Value), entry.Operation.ToString())).ToArray())
                            : null,
                        change.DiscardedResultItems is { Count: > 0 } discardedItems
                            ? Array.AsReadOnly(discardedItems.Select(result => new V3ExecutionPendingResultDiscard(
                                result.ExecutionId, new V3JarId(result.JarId.Value), result.Operation.ToString(),
                                result.Executed, result.FailureReason, result.ProducedCommitId)).ToArray())
                            : null)).ToArray())
                    : null;
            var queueResultConsumed = item.QueueResultConsumed is { } consumed
                ? new V3ExecutionQueueResultConsumption(
                    consumed.ExecutionId, new V3JarId(consumed.JarId.Value), consumed.Operation.ToString(), consumed.CommitId)
                : null;
            var queueResultProduced = item.QueueResultProduced is { } produced
                ? new V3ExecutionQueueResultProduction(
                    produced.ExecutionId,
                    new V3JarId(produced.JarId.Value),
                    produced.Operation.ToString(),
                    produced.Executed,
                    produced.FailureReason,
                    produced.Before?.ToString(),
                    produced.After?.ToString(),
                    produced.ReservedLiquidConsumed,
                    produced.CommitId)
                : null;

            events.Add(new V3ExecutionEvent(
                handle,
                execution.ExecutionId,
                item.Sequence,
                item.Kind.ToString(),
                item.Description,
                item.Cost,
                item.JarCount,
                item.LiquidCount,
                item.StageIndex,
                item.FromZone,
                item.ToZone,
                delivered,
                jars,
                moves,
                changes,
                liquidMove,
                jarTransfer,
                reservationChanges,
                item.ActionIndex,
                item.ActionCount,
                item.ActionDescription,
                item.StepStatus,
                item.CanRetry,
                item.StepChecks is { Count: > 0 } checks
                    ? Array.AsReadOnly(checks.Select(check => new V3ExecutionStepCheck(
                        check.Phase, check.Code, check.Passed, check.Expected, check.Actual, check.FailureReason)).ToArray())
                    : null,
                lockChanges,
                queueCancellationChanges,
                queueResultConsumed,
                queueResultProduced,
                item.QueueEntryEnqueued is { } enqueued
                    ? new V3ExecutionQueueEntryEnqueue(
                        enqueued.ExecutionId, new V3JarId(enqueued.JarId.Value), enqueued.Operation.ToString(), enqueued.Position)
                    : null,
                item.CommitId,
                Id));
        }

        return Array.AsReadOnly(events.ToArray());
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
        _workbenches.Clear();
        _jars.Clear();
        _jarIds.Clear();
        _executions.Clear();
        _executionHandles.Clear();
        _observerErrors.Clear();
        GC.SuppressFinalize(this);
    }

    private void OnCommitted(V3Domain.WorldCommitRecord record)
    {
        IReadOnlyList<V3ZoneSnapshot>? zones = null;
        IReadOnlyList<V3WorkbenchSnapshot>? workbenches = null;
        var snapshotCaptureFailed = record.SnapshotCaptureFailed;

        try
        {
            // Delivery removes Jar objects inside Core rather than through RemoveJar.
            // Reconcile the Runtime's active identity indexes at that commit boundary;
            // historical event projection uses Core Jar.Id directly and remains valid.
            if (record.Facts.Contains("ExecutionDelivered", StringComparer.Ordinal))
            {
                ReconcileActiveJarIndexes();
            }

            if (record.Snapshot is { } snapshot)
            {
                zones = Array.AsReadOnly(snapshot.Zones.Select(CaptureCommitZone).ToArray());
                workbenches = Array.AsReadOnly(snapshot.Zones
                    .Where(zone => zone.Workbench is not null)
                    .Select(zone => CaptureCommitWorkbench(zone))
                    .ToArray());
            }
            else if (!record.SnapshotCaptureFailed)
            {
                throw new InvalidOperationException(
                    "Core 已提交记录，但未提供快照且未声明快照捕获失败。");
            }
        }
        catch (Exception exception)
        {
            // The Core transition is already committed. Never let a Runtime projection
            // exception erase its CommitId from the public append-only stream.
            // Keep the commit facts, mark the snapshot unavailable, expose the error,
            // and stop further writes because Runtime's public view is no longer trusted.
            snapshotCaptureFailed = true;
            _faulted = true;
            RecordObserverError($"Commit {record.CommitId} projection failed: {exception}");
            zones = null;
            workbenches = null;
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
            workbenches));

        if (_commits.Count > CommitBufferCapacity)
            _commits.RemoveRange(0, _commits.Count - CommitBufferCapacity);
    }

    private void ReconcileActiveJarIndexes()
    {
        var activeJars = new HashSet<V3Domain.Jar>(ReferenceEqualityComparer.Instance);
        foreach (var zone in new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order })
        {
            foreach (var jar in zone.Jars)
            {
                activeJars.Add(jar);
            }
        }

        foreach (var pair in _jarIds.ToArray())
        {
            if (activeJars.Contains(pair.Key))
            {
                continue;
            }

            _jarIds.Remove(pair.Key);
            if (_jars.TryGetValue(pair.Value, out var registered) &&
                ReferenceEquals(registered, pair.Key))
            {
                _jars.Remove(pair.Value);
            }
        }
    }

    private V3ZoneSnapshot CaptureCommitZone(V3Domain.ZoneResourceSnapshot zone)
    {
        var apiZone = zone.ZoneIndex switch
        {
            V3Model.ModelState.Resource => V3Zone.Resource,
            V3Model.ModelState.Main => V3Zone.Main,
            V3Model.ModelState.Secondary => V3Zone.Secondary,
            _ => V3Zone.Order,
        };
        var jars = zone.Jars.Select(jar => new V3JarSnapshot(
            new V3JarId(jar.JarId.Value),
            ToApi(jar.Shape, jar.Liquid),
            jar.ExecutionId is not null,
            FindExecutionHandle(jar.ExecutionId),
            jar.ExecutionId)).ToArray();
        var stocks = (zone.LiquidStocks ?? Array.Empty<V3Domain.LiquidStockSnapshot>())
            .OrderBy(stock => stock.Type)
            .Select(stock => new V3LiquidStock(
                ToApi(stock.Type), stock.Count, stock.ReservedCount, stock.AvailableCount))
            .ToArray();
        var reservations = (zone.LiquidReservationDetails ?? Array.Empty<V3Domain.LiquidReservationDetailSnapshot>())
            .Select(item => new V3Reservation(item.ExecutionId, item.Count))
            .ToArray();
        return new V3ZoneSnapshot(
            apiZone,
            zone.ZoneVersion,
            zone.JarCapacity,
            zone.LiquidCapacity,
            ToApi(zone.StoredLiquidType),
            zone.StoredLiquidCount,
            zone.ReservedLiquidCount,
            zone.AvailableLiquidCount,
            zone.Workbench is null ? null : ToApi(zone.Workbench.WorkbenchId),
            zone.Workbench is null ? 0 : FindSlotGeneration(zone.Workbench.WorkbenchId),
            Array.AsReadOnly(jars),
            Array.AsReadOnly(stocks),
            Array.AsReadOnly(reservations));
    }

    private V3WorkbenchSnapshot CaptureCommitWorkbench(V3Domain.ZoneResourceSnapshot zone)
    {
        var workbench = zone.Workbench!;
        var queue = workbench.Queue
            .Select(entry => new V3WorkbenchQueueEntry(
                entry.ExecutionId,
                entry.Operation,
                _shapeById.TryGetValue(entry.JarShape.Id, out var entryShape) ? entryShape.Name : entry.JarShape.Id.ToString(),
                ToApi(entry.JarLiquid),
                entry.JarExecutionId))
            .ToArray();
        return new V3WorkbenchSnapshot(
            ToApi(workbench.WorkbenchId),
            zone.ZoneIndex switch
            {
                V3Model.ModelState.Main => V3Zone.Main,
                V3Model.ModelState.Secondary => V3Zone.Secondary,
                _ => null,
            },
            FindSlotGeneration(workbench.WorkbenchId),
            workbench.JarCapacity,
            workbench.LiquidCapacity,
            Array.AsReadOnly(workbench.MainShapes.Select(shape => _shapeById.TryGetValue(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.ExtraShapes.Select(shape => _shapeById.TryGetValue(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.AcceptedLiquids.Select(ToApi).ToArray()),
            ToApi(workbench.StoredLiquidType),
            workbench.StoredLiquidCount,
            0,
            workbench.StoredLiquidCount,
            workbench.Queue.Count,
            zone.Jars.Count,
            Array.AsReadOnly(queue),
            workbench.PendingResultCount);
    }

    private int FindSlotGeneration(V3Domain.WorkbenchId workbenchId)
    {
        if (!_workbenches.TryGetValue(new V3WorkbenchId(workbenchId.Value), out var workbench))
            return 0;
        return _world.TryGetWorkbenchZone(workbench.Id, out var zone) && zone is not null
            ? zone.Generation
            : 0;
    }

    private V3ZoneSnapshot CaptureZone(V3Zone id, V3Domain.Zone zone)
    {
        var jars = zone.Jars.Select(jar => new V3JarSnapshot(
            GetJarId(jar),
            ToApi(jar.Type),
            jar.IsOccupied,
            FindExecutionHandle(jar.ExecutionId),
            jar.ExecutionId)).ToArray();
        var stocks = zone.LiquidStocks
            .OrderBy(pair => pair.Key)
            .Select(pair => new V3LiquidStock(
                ToApi(pair.Key),
                pair.Value,
                zone.ReservedLiquidCountForType(pair.Key),
                zone.AvailableLiquidCountFor(pair.Key)))
            .ToArray();
        var reservations = zone.LiquidReservationSnapshot()
            .Select(pair => new V3Reservation(pair.Key, pair.Value))
            .ToArray();
        return new V3ZoneSnapshot(
            id,
            _world.ZoneVersion(zone),
            zone.JarCapacity,
            zone.LiquidCapacity,
            ToApi(zone.StoredLiquidType),
            zone.StoredLiquidCount,
            zone.ReservedLiquidCount,
            zone.AvailableLiquidCount,
            zone.Workbench is null ? null : ToApi(zone.Workbench.Id),
            zone.Generation,
            Array.AsReadOnly(jars),
            Array.AsReadOnly(stocks),
            Array.AsReadOnly(reservations));
    }

    private V3WorkbenchSnapshot CaptureWorkbench(V3WorkbenchId id, V3Domain.Workbench workbench)
    {
        V3Zone? installedAt = null;
        var generation = 0;
        if (_world.TryGetWorkbenchZone(workbench.Id, out var zone) && zone is not null)
        {
            installedAt = ToApi(zone);
            generation = zone.Generation;
        }

        var queue = workbench.OperationQueue.Entries
            .Select(entry => new V3WorkbenchQueueEntry(
                entry.ExecutionId,
                entry.Operation.ToString(),
                _shapeById.TryGetValue(entry.Jar.Type.Shape.Id, out var entryShape) ? entryShape.Name : entry.Jar.Type.Shape.Id.ToString(),
                ToApi(entry.Jar.Type.Liquid),
                entry.Jar.ExecutionId))
            .ToArray();

        return new V3WorkbenchSnapshot(
            id,
            installedAt,
            generation,
            workbench.JarCapacity,
            workbench.LiquidCapacity,
            Array.AsReadOnly(workbench.MainShapes.Select(shape => _shapeById.TryGetValue(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.ExtraShapes.Select(shape => _shapeById.TryGetValue(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.AcceptedLiquids.Select(ToApi).ToArray()),
            ToApi(workbench.StoredLiquidType),
            workbench.StoredLiquidCount,
            workbench.ReservedLiquidCount,
            workbench.AvailableLiquidCount,
            workbench.OperationQueue.Count,
            workbench.Jars.Count,
            Array.AsReadOnly(queue),
            workbench.OperationQueue.PendingResultCount);
    }

    private V3ExecutionSnapshot CaptureExecution(V3Solving.Execution execution) =>
        new(
            _executionHandles[execution],
            Enum.Parse<V3ExecutionState>(execution.State.ToString()),
            execution.StepCount,
            execution.EventCount,
            execution.DeliveredJars,
            execution.TotalJars,
            execution.StageIndex,
            execution.StageName,
            execution.StageOk,
            execution.ActualCost,
            execution.ExecutionId);

    private V3ExecutionHandle? FindExecutionHandle(int? executionId)
    {
        if (executionId is null) return null;
        var execution = _executions.Values.FirstOrDefault(item => item.ExecutionId == executionId);
        return execution is null ? null : _executionHandles[execution];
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
        jarId = GetJarId(jar);
        if (_jars.TryGetValue(jarId, out var existing))
        {
            // Preserve the existing Core rejection contract for an identity that is
            // still active in the World. A stale Runtime-only entry is an invariant
            // violation and must be detected before committing a new Jar.
            if (!IsJarInWorld(existing))
                throw new InvalidOperationException($"Runtime Jar 身份索引残留：{jarId}。");

            var duplicate = _world.TryAddJar(zone, jar);
            TrackFault(duplicate);
            if (!duplicate.Accepted)
            {
                jarId = default;
                return Map(duplicate);
            }
            throw new InvalidOperationException($"Core 接受了重复 Jar 身份：{jarId}。");
        }

        // Reserve dictionary capacity and publish the paired identity indexes before
        // the Core transition. Allocation/invariant failures therefore happen before
        // the World changes. The owner-thread command is synchronous, so this
        // temporary registration is not observable by another host command.
        jarId = RegisterJar(jar);

        V3Domain.WorldCommandResult result;
        try
        {
            result = _world.TryAddJar(zone, jar);
        }
        catch
        {
            if (!_world.IsCommitFaulted) UnregisterJar(jar, jarId);
            throw;
        }

        TrackFault(result);
        if (!result.Accepted)
        {
            // CommitFaulted may have happened after Zone.ApplyAddJar. Keep the index
            // when the World is faulted because the physical Jar may already exist.
            if (!_world.IsCommitFaulted) UnregisterJar(jar, jarId);
            jarId = default;
            return Map(result);
        }

        NotifyStateChanged("jar-added");
        return V3CommandResult.Success(jarId.Value);
    }

    private bool IsJarInWorld(V3Domain.Jar jar) =>
        _world.Resource.Jars.Any(item => ReferenceEquals(item, jar)) ||
        _world.Main.Jars.Any(item => ReferenceEquals(item, jar)) ||
        _world.Secondary.Jars.Any(item => ReferenceEquals(item, jar)) ||
        _world.Order.Jars.Any(item => ReferenceEquals(item, jar));

    private V3JarId RegisterJar(V3Domain.Jar jar)
    {
        if (_jarIds.TryGetValue(jar, out var existing))
        {
            if (!_jars.TryGetValue(existing, out var registered) || !ReferenceEquals(registered, jar))
                throw new InvalidOperationException($"Jar 反向身份索引不一致：{existing}。");
            return existing;
        }

        var id = GetJarId(jar);
        if (_jars.ContainsKey(id))
            throw new InvalidOperationException($"Jar 身份重复：{id}。");

        _jars.EnsureCapacity(_jars.Count + 1);
        _jarIds.EnsureCapacity(_jarIds.Count + 1);
        _jars.Add(id, jar);
        try
        {
            _jarIds.Add(jar, id);
        }
        catch
        {
            _jars.Remove(id);
            throw;
        }

        return id;
    }

    private void UnregisterJar(V3Domain.Jar jar, V3JarId id)
    {
        if (!_jars.TryGetValue(id, out var registered) || !ReferenceEquals(registered, jar) ||
            !_jarIds.TryGetValue(jar, out var reverseId) || reverseId != id)
            throw new InvalidOperationException($"Jar 身份索引无法安全回滚：{id}。");

        _jars.Remove(id);
        _jarIds.Remove(jar);
    }

    private static V3JarId GetJarId(V3Domain.Jar jar) => new(jar.Id.Value);

    private void RegisterWorkbench(V3Domain.Workbench workbench)
    {
        var id = ToApi(workbench.Id);
        if (_workbenches.TryGetValue(id, out var existing) && !ReferenceEquals(existing, workbench))
            throw new InvalidOperationException($"Workbench 身份重复：{id}。");
        _workbenches[id] = workbench;
    }

    private V3Domain.Workbench CreateCoreWorkbench(V3WorkbenchDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.MainShapes);
        ArgumentNullException.ThrowIfNull(definition.ExtraShapes);
        ArgumentNullException.ThrowIfNull(definition.AcceptedLiquids);
        if (definition.Identity == Guid.Empty)
            throw new ArgumentException("Workbench Identity 不能是空 GUID。", nameof(definition));

        var identity = definition.Identity is { } value
            ? new V3Domain.WorkbenchId(value)
            : V3Domain.WorkbenchId.New();
        return new V3Domain.Workbench(
            definition.JarCapacity,
            definition.LiquidCapacity,
            definition.MainShapes.Select(shape => new V3Domain.ShapeId(ResolveShapeId(shape))),
            definition.ExtraShapes.Select(shape => new V3Domain.ShapeId(ResolveShapeId(shape))),
            definition.AcceptedLiquids.Select(ToCore),
            ToCore(definition.StoredLiquidType),
            definition.StoredLiquidCount,
            identity);
    }

    private int ResolveShapeId(string name) =>
        _shapeByName.TryGetValue(name, out var shape)
            ? shape.Id
            : throw new ArgumentException($"Workbench 引用了未注册形状：{name}。", nameof(name));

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
            return V3CommandResult.Success();
        }
        catch (ArgumentException exception)
        {
            return V3CommandResult.Reject(V3ErrorCode.InvalidArgument, exception.Message);
        }
    }

    private V3OrderPreview CaptureOrderPreview(V3Solving.Execution prepared)
    {
        var model = prepared.PreviewModel;
        var route = new List<V3Zone>();
        if (model.Route.Count > 0)
        {
            route.Add(ToApiZone(model.Route[0].FromZone));
            route.AddRange(model.Route.Select(boundary => ToApiZone(boundary.ToZone)));
        }

        var jarRequirements = prepared.PreviewLockedJars
            .GroupBy(item => new { Zone = ToApi(item.Zone), item.Type })
            .OrderBy(group => group.Key.Zone)
            .ThenBy(group => group.Key.Type.TypeId.Value)
            .ThenBy(group => group.Key.Type.Liquid)
            .Select(group => new V3OrderJarRequirement(group.Key.Zone, ToApi(group.Key.Type), group.Count()))
            .ToArray();

        var liquidRequirements = prepared.PreviewLiquidReservations
            .GroupBy(item => new { Zone = ToApi(item.Zone), Type = ToApi(item.Type) })
            .OrderBy(group => group.Key.Zone)
            .ThenBy(group => group.Key.Type)
            .Select(group => new V3OrderLiquidRequirement(group.Key.Zone, group.Key.Type, group.Sum(item => item.Count)))
            .ToArray();

        var actions = prepared.Plan.Actions.Select(action => action switch
        {
            V3Model.GateAction gate =>
                new V3OrderActionPreview(
                    V3OrderActionKind.Gate,
                    ToApiZone(model.Route[gate.GateIndex].FromZone),
                    ToApiZone(model.Route[gate.GateIndex].ToZone),
                    null, null, null, null,
                    ToApi(gate.LiquidType), gate.LiquidCount, 0, gate.Cost, 0, 0,
                    Array.AsReadOnly(gate.Jars.Select(pair => new V3OrderJarRequirement(
                        ToApiZone(model.Route[gate.GateIndex].FromZone),
                        ToApi(pair.Key.Type), pair.Value, pair.Key.Operated)).ToArray()),
                    gate.Describe()),
            V3Model.WorkbenchAction operation =>
                new V3OrderActionPreview(
                    V3OrderActionKind.WorkbenchOperation,
                    null, null, ToApiZone(operation.Zone),
                    operation.Kind.ToString(),
                    ToApi(operation.Source.Type), ToApi(operation.Target.Type),
                    V3Liquid.Empty, 0, operation.LiquidCost, operation.Cost, 0, 0,
                    Array.Empty<V3OrderJarRequirement>(),
                    operation.Describe()),
            V3Model.PhaseAdvanceAction phase =>
                new V3OrderActionPreview(
                    V3OrderActionKind.PhaseAdvance,
                    null, null, null, null, null, null,
                    V3Liquid.Empty, 0, 0, phase.Cost,
                    phase.FromPhase, phase.ToPhase,
                    Array.Empty<V3OrderJarRequirement>(),
                    phase.Describe()),
            _ => throw new InvalidOperationException($"未知模型动作：{action.GetType().Name}。"),
        }).ToArray();

        var liquidConsumed = prepared.Plan.Actions
            .OfType<V3Model.WorkbenchAction>()
            .Sum(action => action.LiquidCost);
        var liquidRecovered = prepared.Plan.Actions
            .OfType<V3Model.WorkbenchAction>()
            .Count(action => action.Kind == V3Domain.WorkbenchOperationKind.Drain);
        var liquidTransferred = prepared.Plan.Actions
            .OfType<V3Model.GateAction>()
            .Sum(action => action.LiquidCount);

        return new V3OrderPreview(
            true, V3ErrorCode.None, null, null,
            _world.Version, _sessionRevision,
            prepared.TotalJars, prepared.Plan.Cost,
            Array.AsReadOnly(route.ToArray()),
            Array.AsReadOnly(actions),
            Array.AsReadOnly(jarRequirements),
            Array.AsReadOnly(liquidRequirements),
            liquidConsumed, liquidRecovered, liquidTransferred);
    }

    private V3OrderPreview RejectedPreview(
        V3ErrorCode errorCode,
        string message,
        string? detailCode = null,
        int totalJars = 0) =>
        new(
            false, errorCode, message, detailCode,
            _world.Version, _sessionRevision, totalJars, 0,
            Array.Empty<V3Zone>(),
            Array.Empty<V3OrderActionPreview>(),
            Array.Empty<V3OrderJarRequirement>(),
            Array.Empty<V3OrderLiquidRequirement>(),
            0, 0, 0);

    private static V3Zone ToApiZone(int zone) => zone switch
    {
        V3Model.ModelState.Resource => V3Zone.Resource,
        V3Model.ModelState.Main => V3Zone.Main,
        V3Model.ModelState.Secondary => V3Zone.Secondary,
        V3Model.ModelState.Order => V3Zone.Order,
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

    private bool TryResolveAddress(V3ResourceAddress address, out V3Domain.Zone zone, out V3CommandResult error)
    {
        if (!address.IsValid)
        {
            zone = null!;
            error = V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "资源地址必须且只能指定 Zone 或 Workbench。");
            return false;
        }

        if (address.Zone is { } zoneId)
        {
            try
            {
                zone = GetCoreZone(zoneId);
                if (zone.IsWorkbenchSlot && zone.Workbench is null)
                {
                    error = V3CommandResult.Reject(V3ErrorCode.NotInstalled, $"工作台槽位 {zoneId} 当前为空。");
                    return false;
                }
                error = default;
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                zone = null!;
                error = V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "未知 Zone。");
                return false;
            }
        }

        var workbenchId = address.Workbench!.Value;
        if (!_workbenches.TryGetValue(workbenchId, out var workbench))
        {
            zone = null!;
            error = V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Workbench：{workbenchId}。");
            return false;
        }
        if (!_world.TryGetWorkbenchZone(workbench.Id, out var installed) || installed is null)
        {
            zone = null!;
            error = V3CommandResult.Reject(V3ErrorCode.NotInstalled, $"Workbench {workbenchId} 当前未装配。");
            return false;
        }

        zone = installed;
        error = default;
        return true;
    }

    private bool TryResolveCoreAddress(
        V3ResourceAddress address,
        out V3Domain.ResourceRef resourceRef,
        out V3CommandResult error)
    {
        if (!address.IsValid)
        {
            resourceRef = default;
            error = V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "资源地址必须且只能指定 Zone 或 Workbench。");
            return false;
        }

        if (address.Zone is { } zoneId)
        {
            try
            {
                var zone = GetCoreZone(zoneId);
                if (zone.IsWorkbenchSlot && zone.Workbench is null)
                {
                    resourceRef = default;
                    error = V3CommandResult.Reject(V3ErrorCode.NotInstalled, $"工作台槽位 {zoneId} 当前为空。");
                    return false;
                }
                resourceRef = V3Domain.ResourceRef.FromZone(zone);
                error = default;
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                resourceRef = default;
                error = V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "未知 Zone。");
                return false;
            }
        }

        var id = address.Workbench!.Value;
        if (!_workbenches.TryGetValue(id, out var workbench))
        {
            resourceRef = default;
            error = V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Workbench：{id}。");
            return false;
        }
        if (!_world.TryGetWorkbenchZone(workbench.Id, out _))
        {
            resourceRef = default;
            error = V3CommandResult.Reject(V3ErrorCode.NotInstalled, $"Workbench {id} 当前未装配。");
            return false;
        }
        resourceRef = V3Domain.ResourceRef.FromWorkbench(workbench.Id);
        error = default;
        return true;
    }

    private V3Domain.Zone GetCoreZone(V3Zone zone) => zone switch
    {
        V3Zone.Resource => _world.Resource,
        V3Zone.Main => _world.Main,
        V3Zone.Secondary => _world.Secondary,
        V3Zone.Order => _world.Order,
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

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
                    RecordObserverError(exception.ToString());
                }
            }
        }
        finally
        {
            _notifying = false;
        }
    }

    private void RecordObserverError(string message)
    {
        _observerErrors.Add(message);
        if (_observerErrors.Count > 32) _observerErrors.RemoveAt(0);
    }

    private static void EnsureBootstrap(V3Domain.WorldCommandResult result)
    {
        if (!result.Accepted)
            throw new ArgumentException(result.Message ?? result.Rejection.ToString());
    }

    private static V3CommandResult Map(V3Domain.WorldCommandResult result)
    {
        if (result.Accepted) return V3CommandResult.Success();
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

    private V3Domain.JarType ToCore(V3JarType type)
    {
        if (!_shapeByName.TryGetValue(type.Shape, out var shape))
            throw new ArgumentException($"未在当前 World ShapeCatalog 中注册形状：{type.Shape}。", nameof(type));
        return new V3Domain.JarType(new V3Domain.JarTypeId(shape.Id), ToCore(type.Liquid));
    }

    private static V3Domain.LiquidMark ToCore(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Empty => V3Domain.LiquidMark.Empty,
        V3Liquid.Yin => V3Domain.LiquidMark.Yin,
        V3Liquid.Yang => V3Domain.LiquidMark.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private V3JarType ToApi(V3Domain.ShapeId shapeId, V3Domain.LiquidMark liquid)
    {
        if (!_shapeById.TryGetValue(shapeId.Id, out var shape))
            throw new InvalidOperationException($"Core 返回了未注册的形状 ID：{shapeId.Id}。");
        return new V3JarType(shape.Name, ToApi(liquid));
    }

    private V3JarType ToApi(V3Domain.JarType type)
    {
        if (!_shapeById.TryGetValue(type.TypeId.Value, out var shape))
            throw new InvalidOperationException($"Core 返回了未注册的形状 ID：{type.TypeId.Value}。");
        return new V3JarType(shape.Name, ToApi(type.Liquid));
    }

    private static IReadOnlyList<V3ShapeDefinition> ValidateShapeCatalog(
        IReadOnlyList<V3ShapeDefinition>? definitions)
    {
        IReadOnlyList<V3ShapeDefinition> catalog = definitions ??
        [
            new V3ShapeDefinition(1, "圆", "○", "#60a5fa"),
            new V3ShapeDefinition(2, "方", "□", "#a78bfa"),
            new V3ShapeDefinition(3, "长", "▱", "#34d399"),
            new V3ShapeDefinition(4, "三角", "△", "#fbbf24"),
        ];

        if (catalog.Count == 0)
            throw new ArgumentException("ShapeCatalog 至少需要一个形状。", nameof(definitions));
        if (catalog.Any(shape => shape is null || shape.Id <= 0 || string.IsNullOrWhiteSpace(shape.Name) ||
                                 string.IsNullOrWhiteSpace(shape.Symbol) || shape.Color is null || !System.Text.RegularExpressions.Regex.IsMatch(shape.Color, "^#[0-9a-fA-F]{6}$")))
            throw new ArgumentException("形状 ID 必须为正整数，名称、符号和颜色不能为空。", nameof(definitions));
        if (catalog.Select(shape => shape.Id).Distinct().Count() != catalog.Count)
            throw new ArgumentException("ShapeCatalog 中的形状 ID 不能重复。", nameof(definitions));
        if (catalog.Select(shape => shape.Name).Distinct(StringComparer.Ordinal).Count() != catalog.Count)
            throw new ArgumentException("ShapeCatalog 中的形状名称不能重复。", nameof(definitions));
        return Array.AsReadOnly(catalog.OrderBy(shape => shape.Id).ToArray());
    }

    private static V3Liquid ToApi(V3Domain.LiquidMark liquid) => liquid switch
    {
        V3Domain.LiquidMark.Empty => V3Liquid.Empty,
        V3Domain.LiquidMark.Yin => V3Liquid.Yin,
        V3Domain.LiquidMark.Yang => V3Liquid.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private static V3WorkbenchId ToApi(V3Domain.WorkbenchId id) => new(id.Value);

    private V3Zone ToApi(V3Domain.Zone zone)
    {
        if (ReferenceEquals(zone, _world.Resource)) return V3Zone.Resource;
        if (ReferenceEquals(zone, _world.Main)) return V3Zone.Main;
        if (ReferenceEquals(zone, _world.Secondary)) return V3Zone.Secondary;
        if (ReferenceEquals(zone, _world.Order)) return V3Zone.Order;
        throw new ArgumentException("Zone 不属于该 World。", nameof(zone));
    }
}

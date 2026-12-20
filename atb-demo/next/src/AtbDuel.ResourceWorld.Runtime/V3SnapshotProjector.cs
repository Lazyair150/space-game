using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;
using V3Solving = global::AtbDuel.ResourceWorld.Core.Solving;
using V3Model = global::AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// Read-only projection from one Core World/Execution observation into public Contracts.
/// It owns no state and never issues commands or captures a second snapshot.
/// </summary>
internal sealed class V3SnapshotProjector
{
    private readonly V3Domain.World _world;
    private readonly V3SessionIdentityRegistry _identities;
    private readonly V3ContractMapper _mapper;

    public V3SnapshotProjector(
        V3Domain.World world,
        V3SessionIdentityRegistry identities,
        V3ContractMapper mapper)
    {
        _world = world;
        _identities = identities;
        _mapper = mapper;
    }

    public V3WorldSnapshot CaptureSnapshot(V3WorldId id, long sessionRevision, bool faulted, int schedulerTick)
    {
        var zones = new[]
        {
            CaptureZone(V3Zone.Resource, _world.Resource),
            CaptureZone(V3Zone.Main, _world.Main),
            CaptureZone(V3Zone.Secondary, _world.Secondary),
            CaptureZone(V3Zone.Order, _world.Order),
        };
        var workbenches = _identities.Workbenches
            .Select(pair => CaptureWorkbench(pair.Key, pair.Value))
            .OrderBy(item => item.Id.Value)
            .ToArray();
        var executions = _identities.Executions.Select(pair => CaptureExecution(pair.Value)).ToArray();
        return new V3WorldSnapshot(
            id, _world.Version, sessionRevision, _world.IsSealed, faulted, schedulerTick,
            Array.AsReadOnly(zones), Array.AsReadOnly(workbenches), Array.AsReadOnly(executions),
            _mapper.ShapeCatalog);
    }

    public V3ZoneSnapshot CaptureCommitZone(
        V3Domain.ZoneResourceSnapshot zone,
        Func<V3Domain.JarResourceSnapshot, V3JarSnapshot>? projectJar = null)
    {
        projectJar ??= CaptureCommitJar;
        var apiZone = V3ContractMapper.ToApiZone(zone.ZoneIndex);
        var jars = zone.Jars.Select(projectJar).ToArray();
        var stocks = (zone.LiquidStocks ?? Array.Empty<V3Domain.LiquidStockSnapshot>())
            .OrderBy(stock => stock.Type)
            .Select(stock => new V3LiquidStock(
                V3ContractMapper.ToApi(stock.Type), stock.Count, stock.ReservedCount, stock.AvailableCount))
            .ToArray();
        var reservations = (zone.LiquidReservationDetails ?? Array.Empty<V3Domain.LiquidReservationDetailSnapshot>())
            .Select(item => new V3Reservation(item.ExecutionId, item.Count)).ToArray();
        return new V3ZoneSnapshot(
            apiZone, zone.ZoneVersion, zone.JarCapacity, zone.LiquidCapacity,
            V3ContractMapper.ToApi(zone.StoredLiquidType), zone.StoredLiquidCount,
            zone.ReservedLiquidCount, zone.AvailableLiquidCount,
            zone.Workbench is null ? null : V3ContractMapper.ToApi(zone.Workbench.WorkbenchId),
            zone.Workbench is null ? 0 : FindSlotGeneration(zone.Workbench.WorkbenchId),
            Array.AsReadOnly(jars), Array.AsReadOnly(stocks), Array.AsReadOnly(reservations),
            Array.AsReadOnly(zone.AcceptedLiquids.Select(V3ContractMapper.ToApi).ToArray()));
    }

    internal V3JarSnapshot CaptureCommitJar(V3Domain.JarResourceSnapshot jar) =>
        new(
            new V3JarId(jar.JarId.Value),
            _mapper.ToApi(new V3Domain.ShapeId(jar.Shape.Id), jar.Liquid),
            jar.ExecutionId is not null,
            _identities.FindExecutionHandle(jar.ExecutionId),
            jar.ExecutionId);

    public V3WorkbenchSnapshot CaptureCommitWorkbench(V3Domain.ZoneResourceSnapshot zone)
    {
        var workbench = zone.Workbench!;
        var queue = workbench.Queue.Select(entry => new V3WorkbenchQueueEntry(
            entry.ExecutionId, entry.Operation,
            _mapper.TryGetShape(entry.JarShape.Id, out var entryShape) ? entryShape.Name : entry.JarShape.Id.ToString(),
            V3ContractMapper.ToApi(entry.JarLiquid), entry.JarExecutionId)).ToArray();
        return new V3WorkbenchSnapshot(
            V3ContractMapper.ToApi(workbench.WorkbenchId),
            zone.ZoneIndex switch
            {
                V3Model.ModelState.Main => V3Zone.Main,
                V3Model.ModelState.Secondary => V3Zone.Secondary,
                _ => null,
            },
            FindSlotGeneration(workbench.WorkbenchId),
            workbench.JarCapacity,
            workbench.LiquidCapacity,
            Array.AsReadOnly(workbench.MainShapes.Select(shape =>
                _mapper.TryGetShape(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.ExtraShapes.Select(shape =>
                _mapper.TryGetShape(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.AcceptedLiquids.Select(V3ContractMapper.ToApi).ToArray()),
            V3ContractMapper.ToApi(workbench.StoredLiquidType),
            // 预留账本跟随资源持有者：工作台区的预留与可用量就是该区的预留与可用量。
            // 提交快照必须与 CaptureWorkbench 的实时路径同口径，不得硬编码为 0。
            workbench.StoredLiquidCount, zone.ReservedLiquidCount, zone.AvailableLiquidCount,
            workbench.Queue.Count, zone.Jars.Count, Array.AsReadOnly(queue), workbench.PendingResultCount);
    }

    public V3ExecutionSnapshot CaptureExecution(V3Solving.Execution execution) =>
        new(
            _identities.GetExecutionHandle(execution),
            ToApiState(execution.State),
            execution.StepCount,
            execution.EventCount,
            execution.DeliveredJars,
            execution.TotalJars,
            execution.StageIndex,
            execution.StageName,
            execution.StageOk,
            execution.ActualCost,
            execution.ExecutionId);

    /// <summary>
    /// Core 与契约两侧的执行状态显式映射。不使用 <c>Enum.Parse</c>：
    /// 按成员名字符串匹配会把编译期检查换成运行期字符串耦合，
    /// 两侧成员分叉时要么抛异常、要么静默错配。
    /// </summary>
    private static V3ExecutionState ToApiState(V3Solving.ExecutionState state) => state switch
    {
        V3Solving.ExecutionState.Created => V3ExecutionState.Created,
        V3Solving.ExecutionState.Locked => V3ExecutionState.Locked,
        V3Solving.ExecutionState.Ready => V3ExecutionState.Ready,
        V3Solving.ExecutionState.WaitingBench => V3ExecutionState.WaitingBench,
        V3Solving.ExecutionState.Operating => V3ExecutionState.Operating,
        V3Solving.ExecutionState.Gate => V3ExecutionState.Gate,
        V3Solving.ExecutionState.Delivered => V3ExecutionState.Delivered,
        V3Solving.ExecutionState.Aborted => V3ExecutionState.Aborted,
        V3Solving.ExecutionState.Failed => V3ExecutionState.Failed,
        V3Solving.ExecutionState.Faulted => V3ExecutionState.Faulted,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "未知的 Core 执行状态。"),
    };

    public V3OrderPreview CaptureOrderPreview(V3Solving.OrderPlanPreview prepared, long sessionRevision)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        var model = prepared.Model;
        var route = new List<V3Zone>();
        if (model.Route.Count > 0)
        {
            route.Add(V3ContractMapper.ToApiZone(model.Route[0].FromZone));
            route.AddRange(model.Route.Select(boundary => V3ContractMapper.ToApiZone(boundary.ToZone)));
        }

        var jarRequirements = prepared.LockedJars
            .GroupBy(item => new { Zone = _mapper.ToApi(item.Zone, _world), item.Type })
            .OrderBy(group => group.Key.Zone)
            .ThenBy(group => group.Key.Type.TypeId.Value)
            .ThenBy(group => group.Key.Type.Liquid)
            .Select(group => new V3OrderJarRequirement(group.Key.Zone, _mapper.ToApi(group.Key.Type), group.Count()))
            .ToArray();

        var liquidRequirements = prepared.LiquidReservations
            .GroupBy(item => new { Zone = _mapper.ToApi(item.Zone, _world), Type = V3ContractMapper.ToApi(item.Type) })
            .OrderBy(group => group.Key.Zone)
            .ThenBy(group => group.Key.Type)
            .Select(group => new V3OrderLiquidRequirement(group.Key.Zone, group.Key.Type, group.Sum(item => item.Count)))
            .ToArray();

        var actions = prepared.Plan.Actions.Select(action => action switch
        {
            V3Model.GateAction gate =>
                new V3OrderActionPreview(
                    V3OrderActionKind.Gate,
                    V3ContractMapper.ToApiZone(model.Route[gate.GateIndex].FromZone),
                    V3ContractMapper.ToApiZone(model.Route[gate.GateIndex].ToZone),
                    null, null, null, null,
                    V3ContractMapper.ToApi(gate.LiquidType), gate.LiquidCount, 0, gate.Cost, 0, 0,
                    Array.AsReadOnly(gate.Jars.Select(pair => new V3OrderJarRequirement(
                        V3ContractMapper.ToApiZone(model.Route[gate.GateIndex].FromZone),
                        _mapper.ToApi(pair.Key.Type), pair.Value, pair.Key.Operated)).ToArray()),
                    gate.Describe()),
            V3Model.WorkbenchAction operation =>
                new V3OrderActionPreview(
                    V3OrderActionKind.WorkbenchOperation,
                    null, null, V3ContractMapper.ToApiZone(operation.Zone),
                    operation.Kind.ToString(),
                    _mapper.ToApi(operation.Source.Type), _mapper.ToApi(operation.Target.Type),
                    V3Liquid.Empty, 0, operation.LiquidCost, operation.Cost, 0, 0,
                    Array.Empty<V3OrderJarRequirement>(), operation.Describe()),
            V3Model.PhaseAdvanceAction phase =>
                new V3OrderActionPreview(
                    V3OrderActionKind.PhaseAdvance,
                    null, null, null, null, null, null,
                    V3Liquid.Empty, 0, 0, phase.Cost, phase.FromPhase, phase.ToPhase,
                    Array.Empty<V3OrderJarRequirement>(), phase.Describe()),
            _ => throw new InvalidOperationException($"未知模型动作：{action.GetType().Name}。"),
        }).ToArray();

        var liquidConsumed = prepared.Plan.Actions.OfType<V3Model.WorkbenchAction>().Sum(action => action.LiquidCost);
        var liquidRecovered = prepared.Plan.Actions.OfType<V3Model.WorkbenchAction>()
            .Count(action => action.Kind == V3Domain.WorkbenchOperationKind.Drain);
        var liquidTransferred = prepared.Plan.Actions.OfType<V3Model.GateAction>().Sum(action => action.LiquidCount);
        return new V3OrderPreview(
            true, V3ErrorCode.None, null, null, _world.Version, sessionRevision,
            prepared.TotalJars, prepared.Plan.Cost,
            Array.AsReadOnly(route.ToArray()), Array.AsReadOnly(actions),
            Array.AsReadOnly(jarRequirements), Array.AsReadOnly(liquidRequirements),
            liquidConsumed, liquidRecovered, liquidTransferred);
    }

    public V3OrderPreview RejectedPreview(
        V3ErrorCode errorCode, string message, long sessionRevision, string? detailCode = null, int totalJars = 0) =>
        new(
            false, errorCode, message, detailCode, _world.Version, sessionRevision, totalJars, 0,
            Array.Empty<V3Zone>(), Array.Empty<V3OrderActionPreview>(),
            Array.Empty<V3OrderJarRequirement>(), Array.Empty<V3OrderLiquidRequirement>(), 0, 0, 0);

    internal int SlotGeneration(V3Domain.WorkbenchId workbenchId) => FindSlotGeneration(workbenchId);

    private int FindSlotGeneration(V3Domain.WorkbenchId workbenchId)
    {
        if (!_identities.TryGetWorkbench(new V3WorkbenchId(workbenchId.Value), out var workbench))
            return 0;
        return _world.TryGetWorkbenchZone(workbench.Id, out var zone) && zone is not null ? zone.Generation : 0;
    }

    private V3ZoneSnapshot CaptureZone(V3Zone id, V3Domain.Zone zone)
    {
        var jars = zone.Jars.Select(jar => new V3JarSnapshot(
            V3SessionIdentityRegistry.GetJarId(jar),
            _mapper.ToApi(jar.Type),
            jar.IsOccupied,
            _identities.FindExecutionHandle(jar.ExecutionId),
            jar.ExecutionId)).ToArray();
        var stocks = zone.LiquidStocks.OrderBy(pair => pair.Key).Select(pair => new V3LiquidStock(
            V3ContractMapper.ToApi(pair.Key), pair.Value,
            zone.ReservedLiquidCountForType(pair.Key), zone.AvailableLiquidCountFor(pair.Key))).ToArray();
        var reservations = zone.LiquidReservationSnapshot()
            .Select(pair => new V3Reservation(pair.Key, pair.Value)).ToArray();
        return new V3ZoneSnapshot(
            id, _world.ZoneVersion(zone), zone.JarCapacity, zone.LiquidCapacity,
            V3ContractMapper.ToApi(zone.StoredLiquidType), zone.StoredLiquidCount,
            zone.ReservedLiquidCount, zone.AvailableLiquidCount,
            zone.Workbench is null ? null : V3ContractMapper.ToApi(zone.Workbench.Id),
            zone.Generation, Array.AsReadOnly(jars), Array.AsReadOnly(stocks), Array.AsReadOnly(reservations),
            Array.AsReadOnly(zone.AcceptedLiquids.OrderBy(value => value).Select(V3ContractMapper.ToApi).ToArray()));
    }

    private V3WorkbenchSnapshot CaptureWorkbench(V3WorkbenchId id, V3Domain.Workbench workbench)
    {
        V3Zone? installedAt = null;
        var generation = 0;
        if (_world.TryGetWorkbenchZone(workbench.Id, out var zone) && zone is not null)
        {
            installedAt = _mapper.ToApi(zone, _world);
            generation = zone.Generation;
        }
        var queue = workbench.OperationQueue.Entries.Select(entry => new V3WorkbenchQueueEntry(
            entry.ExecutionId, entry.Operation.ToString(),
            _mapper.TryGetShape(entry.Jar.Type.Shape.Id, out var entryShape) ? entryShape.Name : entry.Jar.Type.Shape.Id.ToString(),
            V3ContractMapper.ToApi(entry.Jar.Type.Liquid), entry.Jar.ExecutionId)).ToArray();
        return new V3WorkbenchSnapshot(
            id, installedAt, generation, workbench.JarCapacity, workbench.LiquidCapacity,
            Array.AsReadOnly(workbench.MainShapes.Select(shape =>
                _mapper.TryGetShape(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.ExtraShapes.Select(shape =>
                _mapper.TryGetShape(shape.Id, out var item) ? item.Name : shape.Id.ToString()).ToArray()),
            Array.AsReadOnly(workbench.AcceptedLiquids.Select(V3ContractMapper.ToApi).ToArray()),
            V3ContractMapper.ToApi(workbench.StoredLiquidType),
            workbench.StoredLiquidCount, workbench.ReservedLiquidCount, workbench.AvailableLiquidCount,
            workbench.OperationQueue.Count, workbench.Jars.Count, Array.AsReadOnly(queue),
            workbench.OperationQueue.PendingResultCount);
    }
}

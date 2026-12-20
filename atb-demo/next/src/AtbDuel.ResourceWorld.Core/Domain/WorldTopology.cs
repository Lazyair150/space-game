using System.Collections.ObjectModel;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// World 的拓扑/身份目录模块：管理固定四区路线、Workbench 身份目录与安装槽位查询。
/// 它只保存拓扑引用和身份索引，不拥有 Zone 库存、Workbench 运行状态或提交状态。
/// </summary>
internal sealed class WorldTopology
{
    private const int ResourceZoneIndex = 0;
    private const int MainZoneIndex = 1;
    private const int SecondaryZoneIndex = 2;
    private const int OrderZoneIndex = 3;

    private readonly Zone _resource;
    private readonly Zone _main;
    private readonly Zone _secondary;
    private readonly Zone _order;
    private readonly Zone[] _routeA;
    private readonly Zone[] _routeB;
    private readonly IReadOnlyList<Zone> _routeAView;
    private readonly IReadOnlyList<Zone> _routeBView;
    private readonly HashSet<JarTypeId> _additionalJarTypeIds;
    private readonly Dictionary<WorkbenchId, Workbench> _knownWorkbenches = [];

    public WorldTopology(
        Zone resource,
        Zone main,
        Zone secondary,
        Zone order,
        IEnumerable<JarTypeId>? additionalTypeIds)
    {
        _resource = resource;
        _main = main;
        _secondary = secondary;
        _order = order;
        _additionalJarTypeIds = (additionalTypeIds ?? Array.Empty<JarTypeId>())
            .Where(typeId => typeId.Value > 0)
            .ToHashSet();

        _routeA = [_resource, _main, _order];
        _routeB = [_resource, _main, _secondary, _order];
        _routeAView = Array.AsReadOnly(_routeA);
        _routeBView = Array.AsReadOnly(_routeB);
    }

    public IReadOnlyList<Zone> RouteA => _routeAView;
    public IReadOnlyList<Zone> RouteB => _routeBView;

    public IReadOnlyList<Zone> RouteFor(OrderType type) => type switch
    {
        OrderType.A => _routeAView,
        OrderType.B => _routeBView,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public IReadOnlySet<JarTypeId> KnownJarTypeIds
    {
        get
        {
            var ids = new HashSet<JarTypeId>(_additionalJarTypeIds);
            foreach (var workbench in new[] { _main.Workbench, _secondary.Workbench })
            {
                if (workbench is null)
                {
                    continue;
                }

                ids.UnionWith(workbench.MainTypeIds);
                ids.UnionWith(workbench.ExtraTypeIds);
            }

            return new ReadOnlySet<JarTypeId>(ids);
        }
    }

    public IReadOnlyList<Workbench> KnownWorkbenches => _knownWorkbenches.Values.ToArray();

    public bool TryGetWorkbench(WorkbenchId id, out Workbench? workbench) =>
        _knownWorkbenches.TryGetValue(id, out workbench);

    public bool TryGetWorkbenchZone(WorkbenchId id, out Zone? zone)
    {
        zone = null;
        if (_main.Workbench is not null && _main.Workbench.Id == id)
        {
            zone = _main;
            return true;
        }

        if (_secondary.Workbench is not null && _secondary.Workbench.Id == id)
        {
            zone = _secondary;
            return true;
        }

        return false;
    }

    public bool HasConflictingWorkbenchIdentity(Workbench workbench) =>
        _knownWorkbenches.TryGetValue(workbench.Id, out var known) &&
        !ReferenceEquals(known, workbench);

    public void RegisterKnownWorkbench(Workbench? workbench)
    {
        if (workbench is null)
        {
            return;
        }

        if (HasConflictingWorkbenchIdentity(workbench))
        {
            throw new InvalidOperationException("工作台身份重复：同一个 WorkbenchId 不能对应两个实例。");
        }

        _knownWorkbenches[workbench.Id] = workbench;
    }

    public string QueueName(WorkbenchOperationQueue queue) =>
        queue == _main.Workbench?.OperationQueue
            ? "Main"
            : queue == _secondary.Workbench?.OperationQueue ? "Secondary" : "Unknown";

    public WorkbenchId? QueueWorkbenchId(WorkbenchOperationQueue queue)
    {
        foreach (var workbench in _knownWorkbenches.Values)
        {
            if (ReferenceEquals(workbench.OperationQueue, queue))
            {
                return workbench.Id;
            }
        }

        return null;
    }

    public bool IsWorkbenchSlot(Zone slot) =>
        ReferenceEquals(slot, _main) || ReferenceEquals(slot, _secondary);

    public int ZoneIndexOf(Zone zone)
    {
        if (ReferenceEquals(zone, _resource)) return ResourceZoneIndex;
        if (ReferenceEquals(zone, _main)) return MainZoneIndex;
        if (ReferenceEquals(zone, _secondary)) return SecondaryZoneIndex;
        if (ReferenceEquals(zone, _order)) return OrderZoneIndex;
        throw new InvalidOperationException("区域不属于此 World。");
    }

    public static void UnwireQueue(WorkbenchOperationQueue queue) => queue.Changed = null;
}

using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>模型世界：工作台快照、路线边界、需求、初始标记；不保留领域对象。</summary>
public sealed class ModelWorld
{
    private readonly ModelState _initial;
    private ModelWorld(
        ModelWorkbench? main,
        ModelWorkbench? secondary,
        IReadOnlyList<ModelBoundary> route,
        IReadOnlyDictionary<JarType, int> demand,
        ModelState initial)
    {
        Main = main;
        Secondary = secondary;
        Route = Array.AsReadOnly(route.ToArray());
        Demand = new ReadOnlyDictionary<JarType, int>(new Dictionary<JarType, int>(demand));
        _initial = initial.Clone();
    }

    public ModelWorkbench? Main { get; }

    public ModelWorkbench? Secondary { get; }

    public IReadOnlyList<ModelBoundary> Route { get; }

    public IReadOnlyDictionary<JarType, int> Demand { get; }

    public ModelState Initial => _initial.Clone();

    public int PhaseCount => (Route.Count * 2) - 1;

    public static ModelWorld From(World world, OrderDemand order)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);

        var zoneIndex = new Dictionary<Zone, int>
        {
            [world.Resource] = ModelState.Resource,
            [world.Main] = ModelState.Main,
            [world.Secondary] = ModelState.Secondary,
            [world.Order] = ModelState.Order,
        };

        var zones = world.RouteFor(order.Type);
        var route = new List<ModelBoundary>(zones.Count - 1);
        for (var index = 0; index < zones.Count - 1; index++)
        {
            var from = zones[index];
            var to = zones[index + 1];

            // 订单区没有工作台。到订单区的最后一段受“最后一台工作台”的 jar 容量限制，
            // 这是订单实现路径的规则，不是订单区自己的容量。散装液不进入订单区。
            // 空槽位不允许 jar/散装液进入、离开或经过，模型里用零容量边界表达。
            var toOrder = ReferenceEquals(to, world.Order);
            var toEmptySlot = to.IsWorkbenchSlot && to.Workbench is null;
            var fromEmptySlot = from.IsWorkbenchSlot && from.Workbench is null;
            var jarCapacity = toOrder
                ? fromEmptySlot ? 0 : from.Workbench?.JarCapacity ?? int.MaxValue
                : toEmptySlot ? 0 : to.JarCapacity;
            var liquidCapacity = toOrder || toEmptySlot || fromEmptySlot ? 0 : to.LiquidCapacity;
            var accepted = toOrder || toEmptySlot || fromEmptySlot
                ? (IReadOnlySet<LiquidMark>)new HashSet<LiquidMark>()
                : to.AcceptedLiquids;

            route.Add(new ModelBoundary(
                zoneIndex[from],
                zoneIndex[to],
                from.Name,
                to.Name,
                jarCapacity,
                liquidCapacity,
                accepted,
                to.IsWorkbenchSlot && to.Workbench is not null,
                from.Workbench?.Id,
                to.Workbench?.Id));
        }

        var initial = new ModelState();
        // Resource is multi-liquid. Workbench zones remain single-liquid because each
        // Workbench instance has one configured StoredLiquidType.
        CopyZone(initial, ModelState.Resource, world.Resource, includeAllLiquids: true);
        CopyZone(initial, ModelState.Main, world.Main);
        CopyZone(initial, ModelState.Secondary, world.Secondary);
        CopyZone(initial, ModelState.Order, world.Order);

        return new ModelWorld(
            ModelWorkbench.From(world.Main.Workbench),
            ModelWorkbench.From(world.Secondary.Workbench),
            route,
            new Dictionary<JarType, int>(order.Counts),
            initial);
    }

    public int OperationsZone(int phase) => Route[(phase - 1) / 2].ToZone;

    public ModelWorkbench? WorkbenchAt(int zone) => zone switch
    {
        ModelState.Main => Main,
        ModelState.Secondary => Secondary,
        _ => null,
    };

    private static void CopyZone(ModelState state, int index, Zone zone, bool includeAllLiquids = false)
    {
        foreach (var jar in zone.Jars)
        {
            // 锁定的 Jar 对本执行不可用，但物理上仍占槽；它进入占位计数而不是可用计数。
            if (jar.ExecutionId is not null)
            {
                state.AddBlockedJar(index, 1);
                continue;
            }
            state.AddJar(index, new ModelJar(jar.Type, false), 1);
        }

        var stocks = zone.LiquidStocks
            .Select(pair => new KeyValuePair<LiquidMark, int>(pair.Key, zone.AvailableLiquidCountFor(pair.Key)))
            .Where(static pair => pair.Value > 0)
            .ToDictionary(static pair => pair.Key, static pair => pair.Value);
        if (!includeAllLiquids && stocks.Count > 1)
            throw new InvalidOperationException($"工作台区 {zone.Name} 不能在模型中持有多种液体。");

        // 预留液体同样不进可用集合，但要计入物理容量。
        foreach (var (type, stored) in zone.LiquidStocks)
        {
            var available = zone.AvailableLiquidCountFor(type);
            state.AddBlockedLiquid(index, type, stored - available);
        }
        state.SetLiquids(index, stocks);
        if (zone.Workbench is { } workbench)
            state.SetLiquidType(index, workbench.StoredLiquidType);
    }
}

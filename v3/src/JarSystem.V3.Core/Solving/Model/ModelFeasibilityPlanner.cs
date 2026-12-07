using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>
/// 一只订单 Jar 在规则世界中的来源解释。SourceZone 使用 ModelState 的区域编号；
/// OperationZone 为 null 表示原样交付，否则表示该 Jar 在该工作台恰好操作一次。
/// </summary>
public sealed record ModelJarLineage(
    int SourceZone,
    JarType SourceType,
    int? OperationZone,
    JarType? TargetType,
    WorkbenchOperationKind? OperationKind,
    int LiquidCost,
    int LiquidDelta,
    bool IsHelper = false);

/// <summary>一条与当前库存无关的订单规则路径。</summary>
public sealed class ModelFeasibilityPath
{
    private readonly ModelJarLineage[] _jars;

    internal ModelFeasibilityPath(IEnumerable<ModelJarLineage> jars, int lastWorkbenchZone)
    {
        _jars = jars.ToArray();
        LastWorkbenchZone = lastWorkbenchZone;
        Jars = Array.AsReadOnly(_jars);
        Cost = _jars.Sum(jar => jar.IsHelper
            ? jar.OperationZone!.Value - jar.SourceZone + 1
            : LastWorkbenchZone + 1 - jar.SourceZone + (jar.OperationZone is null ? 0 : 1));
        SourceJars = _jars
            .GroupBy(jar => (jar.SourceZone, jar.SourceType))
            .ToDictionary(group => group.Key, group => group.Count());
        Operations = Array.AsReadOnly(_jars
            .Where(jar => jar.OperationZone is not null)
            .ToArray());
        RequiredLiquid = _jars
            .Where(jar => jar.OperationZone is not null)
            .GroupBy(jar => jar.OperationZone!.Value)
            .ToDictionary(group => group.Key, group => Math.Max(0, group.Sum(jar => jar.LiquidDelta)));
        // Helper Drain 不依赖 Jar 类型编号；签名将具体 helper 类型归一化为通配哨兵，
        // 使库存中不同编号的同液性满 Jar 表示同一条规则路径。
        Signature = string.Join("|", _jars
            .OrderBy(jar => jar.SourceZone)
            .ThenBy(jar => jar.IsHelper ? 0 : jar.SourceType.Shape.Id)
            .ThenBy(jar => jar.SourceType.Liquid)
            .ThenBy(jar => jar.OperationZone)
            .ThenBy(jar => jar.IsHelper ? 0 : jar.TargetType?.Shape.Id)
            .ThenBy(jar => jar.TargetType?.Liquid)
            .ThenBy(jar => jar.IsHelper)
            .Select(jar =>
            {
                var sourceType = jar.IsHelper
                    ? new JarType(default, jar.SourceType.Liquid)
                    : jar.SourceType;
                var targetType = jar.IsHelper
                    ? new JarType(default, LiquidMark.Empty)
                    : jar.TargetType;
                return $"{jar.SourceZone}:{sourceType}:{jar.OperationZone}:{targetType}:{jar.OperationKind}:{jar.IsHelper}";
            }));
    }

    public IReadOnlyList<ModelJarLineage> Jars { get; }
    public IReadOnlyDictionary<(int Zone, JarType Type), int> SourceJars { get; }
    public IReadOnlyList<ModelJarLineage> Operations { get; }
    public IReadOnlyDictionary<int, int> RequiredLiquid { get; }
    public int LastWorkbenchZone { get; }
    public int Cost { get; }
    public string Signature { get; }

    public int PredictedCost(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!TryResolveLiquidFlow(world, out var transfers, out _))
            return int.MaxValue;
        return Cost + transfers.Values.Sum(transfer => transfer.Count);
    }

    /// <summary>检查该路径最终交付的 Jar 多重集是否与指定订单完全一致。</summary>
    public bool MatchesOrder(OrderDemand order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var actual = _jars
            .Where(jar => !jar.IsHelper)
            .GroupBy(jar => jar.OperationZone is null ? jar.SourceType : jar.TargetType!.Value)
            .ToDictionary(group => group.Key, group => group.Count());
        return actual.Count == order.Counts.Count &&
               order.Counts.All(pair => actual.GetValueOrDefault(pair.Key) == pair.Value);
    }

    /// <summary>检查当前世界是否满足这条规则路径的初始资源条件；不改变世界。</summary>
    public bool Matches(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        foreach (var zoneRequirement in SourceJars.GroupBy(item => item.Key.Zone))
        {
            var zone = ZoneAt(world, zoneRequirement.Key);
            var remainingByType = zone.Jars
                .Where(jar => jar.ExecutionId is null)
                .GroupBy(jar => jar.Type)
                .ToDictionary(group => group.Key, group => group.Count());

            // 先分配精确类型需求，剩余 Jar 才能被“任意同液性”辅助 Drain 使用。
            foreach (var requirement in zoneRequirement.Where(item => item.Key.Type.Shape.Id != 0))
            {
                var available = remainingByType.GetValueOrDefault(requirement.Key.Type);
                if (available < requirement.Value) return false;
                remainingByType[requirement.Key.Type] = available - requirement.Value;
            }

            foreach (var wildcard in zoneRequirement
                         .Where(item => item.Key.Type.Shape.Id == 0)
                         .GroupBy(item => item.Key.Type.Liquid))
            {
                var required = wildcard.Sum(item => item.Value);
                var available = remainingByType
                    .Where(item => item.Key.Liquid == wildcard.Key)
                    .Sum(item => item.Value);
                if (available < required) return false;
            }
        }

        // 上游来源的 Jar 到达工作台时会占用额外槽位；工作台本地来源已经计入当前占用。
        for (var zoneIndex = ModelState.Main; zoneIndex <= LastWorkbenchZone; zoneIndex++)
        {
            var incoming = _jars.Count(jar =>
                jar.SourceZone < zoneIndex &&
                (!jar.IsHelper || jar.OperationZone!.Value >= zoneIndex));
            var zone = ZoneAt(world, zoneIndex);
            if (zone.Jars.Count + incoming > zone.JarCapacity) return false;
        }

        return TryResolveLiquidFlow(world, out _, out _);
    }

    /// <summary>把被监视器选中的规则路径具体化为执行器使用的事件计划。</summary>
    public ModelPlan BuildPlan(ModelWorld model, World world)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(world);
        if (model.Route.Count != LastWorkbenchZone + 1)
            throw new ArgumentException("模型路线与规则路径不一致。", nameof(model));

        if (!TryResolveLiquidFlow(world, out var liquidTransfers, out var scheduledOperations))
            throw new InvalidOperationException("当前液体资源无法满足规则路径。");

        var actions = new List<ModelAction>();
        for (var gateIndex = 0; gateIndex < model.Route.Count; gateIndex++)
        {
            var boundary = model.Route[gateIndex];
            var payload = new Dictionary<ModelJar, int>();
            foreach (var lineage in _jars.Where(jar => jar.IsHelper
                         ? jar.SourceZone <= boundary.FromZone && jar.OperationZone!.Value > boundary.FromZone
                         : jar.SourceZone <= boundary.FromZone))
            {
                var operated = lineage.OperationZone is { } operationZone &&
                    operationZone <= boundary.FromZone;
                var type = operated ? lineage.TargetType!.Value : lineage.SourceType;
                var key = new ModelJar(type, operated);
                payload[key] = payload.GetValueOrDefault(key) + 1;
            }

            var liquid = liquidTransfers.GetValueOrDefault(gateIndex);
            actions.Add(new GateAction(
                gateIndex,
                boundary.FromName,
                boundary.ToName,
                payload,
                liquid.Count > 0 ? liquid.Type : LiquidMark.Empty,
                liquid.Count));

            if (gateIndex == model.Route.Count - 1) continue;

            var workbenchZone = boundary.ToZone;
            var ordered = scheduledOperations.GetValueOrDefault(workbenchZone)
                ?? Array.Empty<ModelJarLineage>();

            foreach (var operation in ordered)
            {
                actions.Add(new WorkbenchAction(
                    workbenchZone,
                    workbenchZone == ModelState.Main ? "主工作台" : "从工作台",
                    operation.OperationKind!.Value,
                    new ModelJar(operation.SourceType, false),
                    new ModelJar(operation.TargetType!.Value, true),
                    operation.LiquidCost));
            }

            actions.Add(new PhaseAdvanceAction(
                (gateIndex * 2) + 1,
                (gateIndex * 2) + 2));
        }

        return new ModelPlan(actions, actions.Sum(action => action.Cost));
    }

    private bool TryResolveLiquidFlow(
        World world,
        out Dictionary<int, (LiquidMark Type, int Count)> gateTransfers,
        out Dictionary<int, IReadOnlyList<ModelJarLineage>> scheduledOperations)
    {
        gateTransfers = new Dictionary<int, (LiquidMark Type, int Count)>();
        scheduledOperations = new Dictionary<int, IReadOnlyList<ModelJarLineage>>();

        var main = world.Main.Workbench;
        if (main is null) return false;
        var mainOps = Operations.Where(item => item.OperationZone == ModelState.Main).ToArray();
        var mainNet = mainOps.Sum(item => item.LiquidDelta);
        var mainLocal = world.Main.AvailableLiquidCountFor(main.StoredLiquidType);
        var mainTransfer = 0;
        var secondaryTransfer = 0;

        if (LastWorkbenchZone == ModelState.Secondary)
        {
            var secondary = world.Secondary.Workbench;
            if (secondary is null) return false;
            var secondaryOps = Operations.Where(item => item.OperationZone == ModelState.Secondary).ToArray();
            var secondaryNet = secondaryOps.Sum(item => item.LiquidDelta);
            var secondaryLocal = world.Secondary.AvailableLiquidCountFor(secondary.StoredLiquidType);
            secondaryTransfer = Math.Max(0, secondaryNet - secondaryLocal);

            if (secondaryTransfer > 0 &&
                (main.StoredLiquidType != secondary.StoredLiquidType ||
                 !secondary.AcceptedLiquids.Contains(main.StoredLiquidType)))
                return false;
            if (world.Secondary.StoredLiquidCount + secondaryTransfer > secondary.LiquidCapacity)
                return false;

            mainTransfer = Math.Max(0, mainNet + secondaryTransfer - mainLocal);
            if (!TrySchedule(
                    mainOps,
                    mainLocal + mainTransfer,
                    world.Main.StoredLiquidCount + mainTransfer,
                    main.LiquidCapacity,
                    out var orderedMain,
                    out var mainLiquidAfterOperations))
                return false;
            if (mainLiquidAfterOperations < secondaryTransfer)
                return false;
            if (!TrySchedule(
                    secondaryOps,
                    secondaryLocal + secondaryTransfer,
                    world.Secondary.StoredLiquidCount + secondaryTransfer,
                    secondary.LiquidCapacity,
                    out var orderedSecondary,
                    out _))
                return false;

            scheduledOperations[ModelState.Main] = orderedMain;
            scheduledOperations[ModelState.Secondary] = orderedSecondary;
        }
        else
        {
            mainTransfer = Math.Max(0, mainNet - mainLocal);
            if (!TrySchedule(
                    mainOps,
                    mainLocal + mainTransfer,
                    world.Main.StoredLiquidCount + mainTransfer,
                    main.LiquidCapacity,
                    out var orderedMain,
                    out _))
                return false;
            scheduledOperations[ModelState.Main] = orderedMain;
        }

        if (world.Main.StoredLiquidCount + mainTransfer > main.LiquidCapacity)
            return false;
        if (mainTransfer > 0)
        {
            if (!main.AcceptedLiquids.Contains(main.StoredLiquidType) ||
                world.Resource.AvailableLiquidCountFor(main.StoredLiquidType) < mainTransfer)
                return false;
            gateTransfers[0] = (main.StoredLiquidType, mainTransfer);
        }

        if (secondaryTransfer > 0)
            gateTransfers[1] = (main.StoredLiquidType, secondaryTransfer);

        return true;
    }

    internal static bool TrySchedule(
        IEnumerable<ModelJarLineage> source,
        int initialAvailable,
        int initialOccupancy,
        int capacity,
        out IReadOnlyList<ModelJarLineage> ordered,
        out int finalAvailable)
    {
        var pending = source.ToList();
        var result = new List<ModelJarLineage>(pending.Count);
        var available = initialAvailable;
        var occupancy = initialOccupancy;

        if (available < 0 || occupancy < available || occupancy > capacity)
        {
            ordered = Array.Empty<ModelJarLineage>();
            finalAvailable = available;
            return false;
        }

        while (pending.Count > 0)
        {
            var index = pending.FindIndex(item => item.LiquidDelta == 1 && available > 0);
            if (index >= 0)
            {
                available--;
                occupancy--;
            }
            else
            {
                index = pending.FindIndex(item => item.LiquidDelta == -1 && occupancy < capacity);
                if (index >= 0)
                {
                    available++;
                    occupancy++;
                }
                else
                {
                    index = pending.FindIndex(item => item.LiquidDelta == 0);
                }
            }

            if (index < 0)
            {
                ordered = Array.Empty<ModelJarLineage>();
                finalAvailable = available;
                return false;
            }

            result.Add(pending[index]);
            pending.RemoveAt(index);
        }

        ordered = Array.AsReadOnly(result.ToArray());
        finalAvailable = available;
        return true;
    }

    private static Zone ZoneAt(World world, int index) => index switch
    {
        ModelState.Resource => world.Resource,
        ModelState.Main => world.Main,
        ModelState.Secondary => world.Secondary,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };
}

/// <summary>规则求解结果。Paths 是完整枚举时的全部合法来源组合，不依赖世界库存。</summary>
public sealed class ModelFeasibilityResult
{
    internal ModelFeasibilityResult(
        IReadOnlyList<ModelFeasibilityPath> paths,
        bool isComplete,
        string? rejection)
    {
        Paths = Array.AsReadOnly(paths.ToArray());
        IsComplete = isComplete;
        Rejection = rejection;
    }

    public IReadOnlyList<ModelFeasibilityPath> Paths { get; }
    public bool IsComplete { get; }
    public string? Rejection { get; }
    public bool CanBeFeasible => Paths.Count > 0;
}

/// <summary>
/// 规则求解器：只读取订单、路线与工作台配置，不读取任何区域的 Jar 或液体库存。
/// 每只 Jar 最多经历一次工作台操作；结果枚举所有合法来源/操作组合。
/// </summary>
internal static class ModelFeasibilityPlanner
{
    public static ModelFeasibilityResult Solve(World world, OrderDemand order, int maxPaths = 100_000)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);
        if (maxPaths <= 0) throw new ArgumentOutOfRangeException(nameof(maxPaths));

        var mainWorkbench = world.Main.Workbench;
        if (mainWorkbench is null)
            return Reject("主工作台槽位为空。");

        var lastZone = order.Type == OrderType.A ? ModelState.Main : ModelState.Secondary;
        var secondaryWorkbench = order.Type == OrderType.B ? world.Secondary.Workbench : null;
        if (order.Type == OrderType.B && secondaryWorkbench is null)
            return Reject("从工作台槽位为空：B 类订单需要从工作台。");

        var lastBench = lastZone == ModelState.Main ? mainWorkbench : secondaryWorkbench;
        if (lastBench is null || order.TotalJars > lastBench.JarCapacity)
            return Reject("订单不可行：Jar 总数超过最终交付工作台的 Jar 槽容量。");

        var benches = new List<(int Zone, Workbench Bench)> { (ModelState.Main, mainWorkbench) };
        if (secondaryWorkbench is not null)
            benches.Add((ModelState.Secondary, secondaryWorkbench));

        // 类型编号目录来自世界中已装配工作台的固定配置，与当前 Jar 库存无关。
        var knownTypes = mainWorkbench.MainShapes
            .Concat(mainWorkbench.ExtraShapes)
            .Concat(secondaryWorkbench?.MainShapes ?? Array.Empty<ShapeId>())
            .Concat(secondaryWorkbench?.ExtraShapes ?? Array.Empty<ShapeId>())
            .Distinct()
            .ToArray();

        var unique = new Dictionary<string, ModelFeasibilityPath>(StringComparer.Ordinal);
        var current = new List<ModelJarLineage>();
        var truncated = false;

        var demands = order.Counts.OrderBy(pair => pair.Key.Shape.Id)
            .ThenBy(pair => pair.Key.Liquid).ToArray();

        void Combine(int demandIndex, int copyIndex, int minOptionIndex)
        {
            if (truncated) return;

            if (demandIndex == demands.Length)
            {
                AddHelperVariants(0);
                return;
            }

            var (target, count) = demands[demandIndex];
            if (copyIndex == count)
            {
                Combine(demandIndex + 1, 0, 0);
                return;
            }

            var options = Options(target, benches, knownTypes)
                .OrderBy(option => lastZone + 1 - option.SourceZone +
                    (option.OperationZone is null ? 0 : 1))
                .ThenByDescending(option => option.SourceZone)
                .ThenBy(option => option.OperationZone ?? int.MaxValue)
                .ThenBy(option => option.SourceType.Shape.Id)
                .ThenBy(option => option.SourceType.Liquid)
                .ToArray();

            for (var optionIndex = minOptionIndex; optionIndex < options.Length; optionIndex++)
            {
                var option = options[optionIndex];
                current.Add(option with { });
                if (PartialDemandCapacityAllows(current, benches))
                    Combine(demandIndex, copyIndex + 1, optionIndex);
                current.RemoveAt(current.Count - 1);
                if (truncated) return;
            }
        }

        void AddHelperVariants(int benchIndex)
        {
            if (truncated) return;
            if (benchIndex == benches.Count)
            {
                var path = new ModelFeasibilityPath(current, lastZone);
                if (!CapacityRulesAllow(path, benches)) return;
                var key = PathKey(path);
                if (unique.ContainsKey(key)) return;
                if (unique.Count >= maxPaths)
                {
                    truncated = true;
                    return;
                }
                unique.Add(key, path);
                return;
            }

            var (zone, bench) = benches[benchIndex];
            var localNet = current
                .Where(jar => !jar.IsHelper && jar.OperationZone == zone)
                .Sum(jar => jar.LiquidDelta);
            var downstreamConsumption = benches
                .Where(next => next.Zone > zone)
                .Sum(next => Math.Max(0, current
                    .Where(jar => !jar.IsHelper && jar.OperationZone == next.Zone)
                    .Sum(jar => jar.LiquidDelta)));
            var demandOccupancy = current.Count(jar => !jar.IsHelper && jar.SourceZone <= zone);
            var maxHelpers = Math.Min(
                Math.Max(0, localNet + downstreamConsumption),
                Math.Max(0, bench.JarCapacity - demandOccupancy));
            // Drain 对 Jar 类型编号没有限制；使用 0 号哨兵表示任意同液性满 Jar。
            // 该旧枚举接口保留符号路径，库存匹配器会在运行时绑定实际来源类型。
            var helperSource = new JarType(default, bench.StoredLiquidType);
            var helperOptions = (
                from sourceZone in Enumerable.Range(ModelState.Resource, zone - ModelState.Resource + 1)
                select new ModelJarLineage(
                    sourceZone,
                    helperSource,
                    zone,
                    new JarType(default, LiquidMark.Empty),
                    WorkbenchOperationKind.Drain,
                    0,
                    -1,
                    IsHelper: true)).ToArray();

            bool CanAddHelper(ModelJarLineage helper)
            {
                foreach (var (checkZone, checkBench) in benches)
                {
                    if (helper.SourceZone > checkZone || helper.OperationZone!.Value < checkZone) continue;
                    var occupancy = current.Count(jar =>
                        !jar.IsHelper && jar.SourceZone <= checkZone ||
                        jar.IsHelper && jar.SourceZone <= checkZone && jar.OperationZone!.Value >= checkZone);
                    if (occupancy + 1 > checkBench.JarCapacity) return false;
                }
                return true;
            }

            void AddCopies(int remaining, int minOptionIndex)
            {
                if (truncated) return;
                if (remaining == 0)
                {
                    AddHelperVariants(benchIndex + 1);
                    return;
                }

                for (var optionIndex = minOptionIndex; optionIndex < helperOptions.Length; optionIndex++)
                {
                    var helper = helperOptions[optionIndex];
                    if (!CanAddHelper(helper)) continue;
                    current.Add(helper with { });
                    AddCopies(remaining - 1, optionIndex);
                    current.RemoveAt(current.Count - 1);
                    if (truncated) return;
                }
            }

            for (var count = 0; count <= maxHelpers; count++)
            {
                AddCopies(count, 0);
                if (truncated) return;
            }
        }

        Combine(0, 0, 0);
        return new ModelFeasibilityResult(unique.Values
            .OrderBy(path => path.Cost)
            .ThenBy(PathKey, StringComparer.Ordinal)
            .ToArray(), !truncated, null);

        ModelFeasibilityResult Reject(string reason) =>
            new(Array.Empty<ModelFeasibilityPath>(), true, reason);
    }

    private static IEnumerable<ModelJarLineage> Options(
        JarType target,
        IReadOnlyList<(int Zone, Workbench Bench)> benches,
        IReadOnlyList<ShapeId> knownTypes)
    {
        // 原样来源：可在资源区、主台或（B 类）从台直接存在。
        for (var sourceZone = ModelState.Resource; sourceZone <= benches[^1].Zone; sourceZone++)
            yield return new ModelJarLineage(sourceZone, target, null, null, null, 0, 0);

        foreach (var (operationZone, bench) in benches)
        {
            var sourceTypes = knownTypes
                .SelectMany(shape => new[]
                {
                    new JarType(shape, LiquidMark.Empty),
                    new JarType(shape, bench.StoredLiquidType),
                })
                .Distinct();

            foreach (var source in sourceTypes)
            {
                var isDrain = target.IsEmpty &&
                    source.Shape == target.Shape &&
                    source.Liquid == bench.StoredLiquidType;
                if (!bench.CanProduce(target, source, out var liquidCost) && !isDrain) continue;
                var kind = target.Liquid != LiquidMark.Empty
                    ? WorkbenchOperationKind.Fill
                    : isDrain
                        ? WorkbenchOperationKind.Drain
                        : WorkbenchOperationKind.Reshape;
                var liquidDelta = kind switch
                {
                    WorkbenchOperationKind.Drain => -1,
                    WorkbenchOperationKind.Fill => 1,
                    WorkbenchOperationKind.Reshape when source.IsEmpty => 1,
                    _ => 0,
                };

                for (var sourceZone = ModelState.Resource; sourceZone <= operationZone; sourceZone++)
                {
                    yield return new ModelJarLineage(
                        sourceZone, source, operationZone, target, kind, liquidCost, liquidDelta);
                }
            }
        }
    }

    private static bool PartialDemandCapacityAllows(
        IReadOnlyList<ModelJarLineage> current,
        IReadOnlyList<(int Zone, Workbench Bench)> benches)
    {
        foreach (var (zone, bench) in benches)
        {
            var occupancy = current.Count(jar => !jar.IsHelper && jar.SourceZone <= zone);
            if (occupancy > bench.JarCapacity) return false;
        }

        return true;
    }

    private static bool CapacityRulesAllow(
        ModelFeasibilityPath path,
        IReadOnlyList<(int Zone, Workbench Bench)> benches)
    {
        foreach (var (zone, bench) in benches)
        {
            var occupancy = path.Jars.Count(jar => !jar.IsHelper && jar.SourceZone <= zone) +
                path.Jars.Count(jar => jar.IsHelper &&
                    jar.SourceZone <= zone && jar.OperationZone!.Value >= zone);
            if (occupancy > bench.JarCapacity) return false;

            var operations = path.Operations
                .Where(operation => operation.OperationZone == zone)
                .ToArray();
            var netLiquid = operations.Sum(operation => operation.LiquidDelta);
            if (netLiquid > bench.LiquidCapacity || netLiquid < -bench.LiquidCapacity)
                return false;
            var minimumInitial = Math.Max(0, netLiquid);
            if (!ModelFeasibilityPath.TrySchedule(
                    operations,
                    minimumInitial,
                    minimumInitial,
                    bench.LiquidCapacity,
                    out _,
                    out _))
                return false;
        }

        return true;
    }

    private static string PathKey(ModelFeasibilityPath path) => path.Signature;
}

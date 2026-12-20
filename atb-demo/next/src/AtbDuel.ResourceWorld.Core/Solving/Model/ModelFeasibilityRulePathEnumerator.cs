using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

internal static class ModelFeasibilityRulePathEnumerator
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

        // 类型编号目录属于 World 固定配置，不读取当前 Jar 库存。
        var knownTypes = world.KnownJarTypeIds.ToArray();

        var unique = new Dictionary<string, ModelFeasibilityPath>(StringComparer.Ordinal);
        var current = new List<ModelJarLineage>();
        var truncated = false;

        var demands = order.Counts.OrderBy(pair => pair.Key.TypeId.Value)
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
                .ThenBy(option => option.SourceType.TypeId.Value)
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
        IReadOnlyList<JarTypeId> knownTypes)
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
                    source.TypeId == target.TypeId &&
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
            if (!ModelWorkbenchLiquidScheduler.TrySchedule(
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

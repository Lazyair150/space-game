using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>
/// 在因子化规则空间上按当前库存寻找最低代价的具体路径。
/// 搜索只展开当前世界实际拥有的来源 Jar，并在递归过程中应用库存与槽位剪枝；
/// 它不会先生成完整的规则路径笛卡尔积。
/// </summary>
internal static class ModelFeasibilityMatcher
{
    public static ModelFeasibilityPath? FindBest(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace rules)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(rules);
        if (!rules.IsStructurallyFeasible ||
            rules.OrderType != order.Type ||
            rules.RequiredJarCount != order.TotalJars)
            return null;

        var demandCounts = order.Counts;
        if (rules.DemandGroups.Count != demandCounts.Count ||
            rules.DemandGroups.Any(group =>
                !demandCounts.TryGetValue(group.Target, out var count) || count != group.Count))
            return null;

        var available = new Dictionary<(int Zone, JarType Type), int>();
        for (var zone = ModelState.Resource; zone <= rules.FinalWorkbenchZone; zone++)
        {
            foreach (var jar in ZoneAt(world, zone).Jars.Where(jar => jar.ExecutionId is null))
            {
                var key = (zone, jar.Type);
                available[key] = available.GetValueOrDefault(key) + 1;
            }
        }

        var current = new List<ModelJarLineage>();
        ModelFeasibilityPath? best = null;
        var bestCost = int.MaxValue;
        var groups = rules.DemandGroups
            .Select(group => new
            {
                Group = group,
                Options = group.Alternatives
                    .OrderBy(option => DemandCost(option, rules.FinalWorkbenchZone))
                    .ThenBy(option => option.SourceZone)
                    .ThenBy(option => option.SourceType.Shape.Kind)
                    .ThenBy(option => option.SourceType.Liquid)
                    .ToArray(),
            })
            .ToArray();
        var minimumRemainingCost = new int[groups.Length + 1];
        for (var index = groups.Length - 1; index >= 0; index--)
        {
            var minimum = groups[index].Options.Length == 0
                ? int.MaxValue
                : groups[index].Options.Min(option => DemandCost(option, rules.FinalWorkbenchZone));
            minimumRemainingCost[index] = minimum == int.MaxValue
                ? int.MaxValue
                : minimumRemainingCost[index + 1] + minimum * groups[index].Group.Count;
        }

        SearchDemandGroup(0, 0, 0);
        return best;

        void SearchDemandGroup(int groupIndex, int copyIndex, int minOptionIndex)
        {
            if (groupIndex == groups.Length)
            {
                SearchHelpers(0, 0, 0);
                return;
            }

            var entry = groups[groupIndex];
            if (copyIndex == entry.Group.Count)
            {
                SearchDemandGroup(groupIndex + 1, 0, 0);
                return;
            }

            var lowerBound = minimumRemainingCost[groupIndex + 1] +
                             (entry.Group.Count - copyIndex - 1) *
                             (entry.Options.Length == 0
                                 ? int.MaxValue
                                 : entry.Options.Min(option => DemandCost(option, rules.FinalWorkbenchZone)));
            if (best is not null && lowerBound < int.MaxValue &&
                current.Sum(option => DemandCost(option, rules.FinalWorkbenchZone)) + lowerBound > bestCost)
                return;

            for (var optionIndex = minOptionIndex; optionIndex < entry.Options.Length; optionIndex++)
            {
                var option = entry.Options[optionIndex];
                var sourceKey = (option.SourceZone, option.SourceType);
                if (available.GetValueOrDefault(sourceKey) <= 0)
                    continue;

                available[sourceKey]--;
                current.Add(option);
                if (PartialDemandCapacityAllows(current, rules.Workbenches))
                    SearchDemandGroup(groupIndex, copyIndex + 1, optionIndex);
                current.RemoveAt(current.Count - 1);
                available[sourceKey]++;
            }
        }

        void SearchHelpers(int benchIndex, int remaining, int minOptionIndex)
        {
            if (benchIndex == rules.Workbenches.Count)
            {
                var path = new ModelFeasibilityPath(current, rules.FinalWorkbenchZone);
                if (!path.MatchesOrder(order) || !path.Matches(world))
                    return;

                var cost = path.PredictedCost(world);
                if (cost < bestCost ||
                    cost == bestCost && (best is null ||
                        string.CompareOrdinal(path.Signature, best.Signature) < 0))
                {
                    best = path;
                    bestCost = cost;
                }

                return;
            }

            var bench = rules.Workbenches[benchIndex];
            if (remaining == 0 && minOptionIndex == 0)
            {
                var localNet = current
                    .Where(jar => !jar.IsHelper && jar.OperationZone == bench.Zone)
                    .Sum(jar => jar.LiquidDelta);
                var downstreamConsumption = rules.Workbenches
                    .Where(next => next.Zone > bench.Zone)
                    .Sum(next => Math.Max(0, current
                        .Where(jar => !jar.IsHelper && jar.OperationZone == next.Zone)
                        .Sum(jar => jar.LiquidDelta)));
                var demandOccupancy = current.Count(jar => !jar.IsHelper && jar.SourceZone <= bench.Zone);
                var maxHelpers = Math.Min(
                    Math.Max(0, localNet + downstreamConsumption),
                    Math.Max(0, bench.JarCapacity - demandOccupancy));

                for (var count = 0; count <= maxHelpers; count++)
                    SearchHelpers(benchIndex, count, 0);
                return;
            }

            if (remaining == 0)
            {
                SearchHelpers(benchIndex + 1, 0, 0);
                return;
            }

            var options = bench.HelperDrainAlternatives;
            for (var optionIndex = minOptionIndex; optionIndex < options.Count; optionIndex++)
            {
                var helper = options[optionIndex];
                var sourceKey = (helper.SourceZone, helper.SourceType);
                if (available.GetValueOrDefault(sourceKey) <= 0 || !CanAddHelper(helper))
                    continue;

                var helperCost = helper.OperationZone!.Value - helper.SourceZone + 1;
                var currentCost = current.Sum(item => item.IsHelper
                    ? item.OperationZone!.Value - item.SourceZone + 1
                    : DemandCost(item, rules.FinalWorkbenchZone));
                if (best is not null && currentCost + helperCost > bestCost)
                    continue;

                available[sourceKey]--;
                current.Add(helper);
                SearchHelpers(benchIndex, remaining - 1, optionIndex);
                current.RemoveAt(current.Count - 1);
                available[sourceKey]++;
            }
        }

        bool CanAddHelper(ModelJarLineage helper)
        {
            foreach (var bench in rules.Workbenches)
            {
                if (helper.SourceZone > bench.Zone || helper.OperationZone!.Value < bench.Zone)
                    continue;

                var occupancy = current.Count(jar =>
                    !jar.IsHelper && jar.SourceZone <= bench.Zone ||
                    jar.IsHelper && jar.SourceZone <= bench.Zone && jar.OperationZone!.Value >= bench.Zone);
                if (occupancy + 1 > bench.JarCapacity)
                    return false;
            }

            return true;
        }
    }

    private static int DemandCost(ModelJarLineage option, int finalZone) =>
        finalZone + 1 - option.SourceZone + (option.OperationZone is null ? 0 : 1);

    private static bool PartialDemandCapacityAllows(
        IReadOnlyList<ModelJarLineage> current,
        IReadOnlyList<ModelWorkbenchRuleSpace> benches)
    {
        foreach (var bench in benches)
        {
            var occupancy = current.Count(jar => !jar.IsHelper && jar.SourceZone <= bench.Zone);
            if (occupancy > bench.JarCapacity)
                return false;
        }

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

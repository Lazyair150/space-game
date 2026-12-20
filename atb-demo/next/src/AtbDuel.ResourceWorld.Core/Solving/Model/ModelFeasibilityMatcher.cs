using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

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
        ModelFeasibilityRuleSpace rules) =>
        FindBest(world, order, rules, out _);

    public static ModelFeasibilityPath? FindBest(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace rules,
        out ModelFeasibilitySearchMetrics metrics)
    {
        metrics = new ModelFeasibilitySearchMetrics(0, 0, 0, 0, 0, 0);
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
        long visitedNodes = 0;
        long inventoryPruned = 0;
        long sharedInventoryPruned = 0;
        long capacityPruned = 0;
        long costBoundPruned = 0;
        long completeCandidates = 0;

        // 每个工作台只排序一次，递归层共享同一候选数组，索引语义始终稳定。
        var helperOptionsByBench = rules.Workbenches
            .Select(bench => bench.HelperDrainAlternatives
                .SelectMany(rule => available
                    .Where(pair =>
                        pair.Key.Zone == rule.SourceZone &&
                        pair.Key.Type.Liquid == bench.StoredLiquidType &&
                        pair.Value > 0)
                    .Select(pair => rule with
                    {
                        SourceType = pair.Key.Type,
                        TargetType = new JarType(pair.Key.Type.TypeId, LiquidMark.Empty),
                    }))
                .OrderBy(helper => helper.OperationZone!.Value - helper.SourceZone + 1)
                .ThenBy(helper => helper.SourceZone)
                .ThenBy(helper => helper.SourceType.TypeId.Value)
                .ThenBy(helper => helper.SourceType.Liquid)
                .ToArray())
            .ToArray();
        // 先按当前库存删除不可能的单 Jar 分支，再用最少候选优先（MRV）降低分支因子。
        // 同一需求组内仍按稳定顺序枚举，minOptionIndex 用于消除相同 Jar 的排列对称。
        inventoryPruned += rules.DemandGroups.Sum(group =>
            group.Alternatives.Count(option =>
                available.GetValueOrDefault((option.SourceZone, option.SourceType)) <= 0));
        var groups = rules.DemandGroups
            .Select(group =>
            {
                var options = group.Alternatives
                    .Where(option => available.GetValueOrDefault((option.SourceZone, option.SourceType)) > 0)
                    .OrderBy(option => DemandCost(option, rules.FinalWorkbenchZone))
                    .ThenBy(option => option.SourceZone)
                    .ThenBy(option => option.SourceType.TypeId.Value)
                    .ThenBy(option => option.SourceType.Liquid)
                    .ThenBy(option => option.OperationZone)
                    .ToArray();
                var sourceKeys = options
                    .Select(option => (option.SourceZone, option.SourceType))
                    .Distinct()
                    .ToArray();
                return new
                {
                    Group = group,
                    Options = options,
                    SourceKeys = sourceKeys,
                    AvailableJarCount = sourceKeys.Sum(key => available.GetValueOrDefault(key)),
                };
            })
            // MRV 使用实际可分配 Jar 数量，而不是单 Jar 规则分支数；
            // 同一来源 Jar 对应多个操作选项时，不会虚增可用库存。
            .OrderBy(entry => entry.AvailableJarCount)
            .ThenBy(entry => entry.Options.Length)
            .ThenBy(entry => entry.Group.Target.TypeId.Value)
            .ThenBy(entry => entry.Group.Target.Liquid)
            .ToArray();

        var inventoryImpossibleGroups = groups
            .Where(entry => entry.Options.Length == 0 || entry.AvailableJarCount < entry.Group.Count)
            .ToArray();
        if (inventoryImpossibleGroups.Length > 0)
        {
            inventoryPruned += inventoryImpossibleGroups.Sum(entry =>
                Math.Max(1, entry.Group.Count - entry.AvailableJarCount));
            metrics = new ModelFeasibilitySearchMetrics(
                visitedNodes, inventoryPruned, sharedInventoryPruned, capacityPruned, costBoundPruned, completeCandidates);
            return null;
        }

        // 下界只包含每组最便宜的来源代价，忽略液体闸门与辅助 Jar 代价，
        // 因此不会高估任何完整路径的总代价。使用 long 避免空分支/大需求时溢出。
        var minimumRemainingCost = new long[groups.Length + 1];
        for (var index = groups.Length - 1; index >= 0; index--)
        {
            var minimum = groups[index].Options.Min(option => DemandCost(option, rules.FinalWorkbenchZone));
            minimumRemainingCost[index] =
                minimumRemainingCost[index + 1] + (long)minimum * groups[index].Group.Count;
        }

        var currentDemandCost = 0;
        var currentHelperCost = 0;
        SearchDemandGroup(0, 0, 0);
        metrics = new ModelFeasibilitySearchMetrics(
            visitedNodes, inventoryPruned, sharedInventoryPruned, capacityPruned, costBoundPruned, completeCandidates);
        return best;

        void SearchDemandGroup(int groupIndex, int copyIndex, int minOptionIndex)
        {
            visitedNodes++;
            if (groupIndex == groups.Length)
            {
                SearchHelpers(0);
                return;
            }

            var entry = groups[groupIndex];
            if (copyIndex == entry.Group.Count)
            {
                SearchDemandGroup(groupIndex + 1, 0, 0);
                return;
            }

            var remainingCopies = entry.Group.Count - copyIndex;
            var availableForGroup = entry.SourceKeys.Sum(key => available.GetValueOrDefault(key));
            if (availableForGroup < remainingCopies)
            {
                inventoryPruned++;
                return;
            }

            // 单组库存上限无法发现跨需求组争抢同一来源 Jar 的情况；
            // 用小规模二分图最大匹配检查剩余需求能否分配给互不重复的物理 Jar。
            if (!CanSatisfyRemainingDemand(groupIndex, copyIndex, minOptionIndex))
            {
                sharedInventoryPruned++;
                return;
            }

            var minimumOptionCost = entry.Options.Min(option => DemandCost(option, rules.FinalWorkbenchZone));
            var lowerBound = minimumRemainingCost[groupIndex + 1] +
                             (long)(entry.Group.Count - copyIndex - 1) * minimumOptionCost;
            if (best is not null && currentDemandCost + lowerBound > bestCost)
            {
                costBoundPruned++;
                return;
            }

            for (var optionIndex = minOptionIndex; optionIndex < entry.Options.Length; optionIndex++)
            {
                var option = entry.Options[optionIndex];
                var sourceKey = (option.SourceZone, option.SourceType);
                if (available.GetValueOrDefault(sourceKey) <= 0)
                {
                    inventoryPruned++;
                    continue;
                }

                available[sourceKey]--;
                current.Add(option with { });
                currentDemandCost += DemandCost(option, rules.FinalWorkbenchZone);
                if (PartialDemandCapacityAllows(current, rules.Workbenches))
                    SearchDemandGroup(groupIndex, copyIndex + 1, optionIndex);
                else
                    capacityPruned++;
                currentDemandCost -= DemandCost(option, rules.FinalWorkbenchZone);
                current.RemoveAt(current.Count - 1);
                available[sourceKey]++;
            }
        }

        bool CanSatisfyRemainingDemand(int groupIndex, int copyIndex, int minOptionIndex)
        {
            var demandOptions = new List<HashSet<(int Zone, JarType Type)>>();
            for (var index = groupIndex; index < groups.Length; index++)
            {
                var remaining = index == groupIndex
                    ? groups[index].Group.Count - copyIndex
                    : groups[index].Group.Count;
                var optionStart = index == groupIndex ? minOptionIndex : 0;
                var sourceKeys = groups[index].Options
                    .Skip(optionStart)
                    .Select(option => (Zone: option.SourceZone, Type: option.SourceType))
                    .Where(key => available.GetValueOrDefault(key) > 0)
                    .ToHashSet();

                for (var copy = 0; copy < remaining; copy++)
                    demandOptions.Add(sourceKeys);
            }

            if (demandOptions.Count == 0)
                return true;

            // 将同一来源键的库存展开为最多等于剩余需求数的物理 Jar 槽，
            // 防止同一只 Jar 因为能满足多个需求组而被重复分配。
            var sourceSlots = new List<(int Zone, JarType Type)>();
            foreach (var key in demandOptions.SelectMany(options => options).Distinct()
                         .OrderBy(key => key.Zone)
                         .ThenBy(key => key.Type.TypeId.Value)
                         .ThenBy(key => key.Type.Liquid))
            {
                // 每个来源键最多展开为需求总数份，但不能用一个来源键的
                // 大库存提前占满数组，否则会漏掉其它需求组独有的来源键。
                var count = Math.Min(available.GetValueOrDefault(key), demandOptions.Count);
                for (var copy = 0; copy < count; copy++)
                    sourceSlots.Add(key);
            }

            if (sourceSlots.Count < demandOptions.Count)
                return false;

            // Kuhn augmenting-path matching；需求数最多为模板 Jar 数，网络很小。
            var orderedDemandOptions = demandOptions
                .OrderBy(options => options.Count)
                .ToArray();
            var slotAssignments = Enumerable.Repeat(-1, sourceSlots.Count).ToArray();

            for (var demandIndex = 0; demandIndex < orderedDemandOptions.Length; demandIndex++)
            {
                var visitedSlots = new bool[sourceSlots.Count];
                if (!TryAssignSourceSlot(demandIndex, visitedSlots))
                    return false;
            }

            return true;

            bool TryAssignSourceSlot(int demandIndex, bool[] visitedSlots)
            {
                for (var slotIndex = 0; slotIndex < sourceSlots.Count; slotIndex++)
                {
                    if (visitedSlots[slotIndex] ||
                        !orderedDemandOptions[demandIndex].Contains(sourceSlots[slotIndex]))
                        continue;

                    visitedSlots[slotIndex] = true;
                    var previousDemand = slotAssignments[slotIndex];
                    if (previousDemand < 0 || TryAssignSourceSlot(previousDemand, visitedSlots))
                    {
                        slotAssignments[slotIndex] = demandIndex;
                        return true;
                    }
                }

                return false;
            }
        }

        void SearchHelpers(int benchIndex)
        {
            visitedNodes++;
            if (benchIndex == rules.Workbenches.Count)
            {
                completeCandidates++;
                var path = new ModelFeasibilityPath(current, rules.FinalWorkbenchZone);
                if (!ModelFeasibilityPathEvaluator.MatchesOrder(path, order) ||
                    !ModelFeasibilityPathEvaluator.Matches(path, world))
                    return;

                var cost = ModelFeasibilityPathEvaluator.PredictedCost(path, world);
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
                ChooseHelpers(benchIndex, count, 0);
        }

        void ChooseHelpers(int benchIndex, int remaining, int minOptionIndex)
        {
            visitedNodes++;
            if (remaining == 0)
            {
                SearchHelpers(benchIndex + 1);
                return;
            }

            var bench = rules.Workbenches[benchIndex];
            // 辅助 Jar 优先从更靠近操作台的区域取用，尽早找到低代价上界以触发分支定界。
            var options = helperOptionsByBench[benchIndex];
            for (var optionIndex = minOptionIndex; optionIndex < options.Length; optionIndex++)
            {
                var helper = options[optionIndex];
                var sourceKey = (helper.SourceZone, helper.SourceType);
                if (available.GetValueOrDefault(sourceKey) <= 0)
                {
                    inventoryPruned++;
                    continue;
                }

                if (!CanAddHelper(helper))
                {
                    capacityPruned++;
                    continue;
                }

                var helperCost = helper.OperationZone!.Value - helper.SourceZone + 1;
                if (best is not null &&
                    currentDemandCost + currentHelperCost + helperCost > bestCost)
                {
                    costBoundPruned++;
                    continue;
                }

                available[sourceKey]--;
                current.Add(helper with { });
                currentHelperCost += helperCost;
                ChooseHelpers(benchIndex, remaining - 1, optionIndex);
                currentHelperCost -= helperCost;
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

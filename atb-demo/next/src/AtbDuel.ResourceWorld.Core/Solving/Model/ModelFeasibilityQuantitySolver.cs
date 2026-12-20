using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 数量型规则空间匹配器。
/// 同一需求组按各规则选项分配数量，不按需求 Jar 副本枚举排列；
/// 规范化状态记录剩余资源、工作台占槽和液体操作计数。
/// 旧 ModelFeasibilityMatcher 保留为内部差分基准；物化每个 Jar 副本时必须创建独立
/// lineage 对象，因为 Execution 使用引用身份把 lineage 绑定到真实 Jar 实例。
/// </summary>
internal static class ModelFeasibilityQuantitySolver
{
    private readonly record struct SourceKey(int Zone, JarType Type);

    private sealed record DemandGroupState(
        ModelDemandRuleGroup Group,
        ModelJarLineage[] Options);

    private sealed record PrefixMemo(int Cost, string Signature);

    public static ModelFeasibilityPath? FindBest(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace rules,
        out ModelFeasibilitySearchMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(rules);

        long visited = 0, inventoryPruned = 0, sharedPruned = 0;
        long capacityPruned = 0, costPruned = 0, complete = 0;
        metrics = new ModelFeasibilitySearchMetrics(0, 0, 0, 0, 0, 0);

        if (!rules.IsStructurallyFeasible ||
            rules.OrderType != order.Type ||
            rules.RequiredJarCount != order.TotalJars ||
            rules.DemandGroups.Count != order.Counts.Count ||
            rules.DemandGroups.Any(group =>
                !order.Counts.TryGetValue(group.Target, out var count) || count != group.Count))
            return null;

        var inventory = new Dictionary<SourceKey, int>();
        for (var zone = ModelState.Resource; zone <= rules.FinalWorkbenchZone; zone++)
        foreach (var jar in ZoneAt(world, zone).Jars.Where(jar => jar.ExecutionId is null))
        {
            var key = new SourceKey(zone, jar.Type);
            inventory[key] = inventory.GetValueOrDefault(key) + 1;
        }

        var demandGroups = rules.DemandGroups
            .Select(group => new DemandGroupState(
                group,
                group.Alternatives
                    .Where(option => inventory.GetValueOrDefault(
                        new SourceKey(option.SourceZone, option.SourceType)) > 0)
                    .OrderBy(option => DemandCost(option, rules.FinalWorkbenchZone))
                    .ThenBy(option => option.SourceZone)
                    .ThenBy(option => option.SourceType.TypeId.Value)
                    .ThenBy(option => option.SourceType.Liquid)
                    .ThenBy(option => option.OperationZone)
                    .ThenBy(option => option.TargetType?.TypeId.Value ?? 0)
                    .ToArray()))
            .OrderBy(entry => entry.Options
                .Select(option => new SourceKey(option.SourceZone, option.SourceType))
                .Distinct()
                .Sum(key => inventory.GetValueOrDefault(key)))
            .ThenBy(entry => entry.Options.Length)
            .ThenBy(entry => entry.Group.Target.TypeId.Value)
            .ThenBy(entry => entry.Group.Target.Liquid)
            .ToArray();

        if (demandGroups.Any(entry =>
                entry.Options.Length == 0 ||
                entry.Options.Select(option => new SourceKey(option.SourceZone, option.SourceType))
                    .Distinct().Sum(key => inventory.GetValueOrDefault(key)) < entry.Group.Count))
        {
            metrics = Snapshot();
            return null;
        }

        // 只把当前订单可能消耗的资源放入状态向量：
        // 需求选项来源 + 能为任一工作台提供匹配液性的辅助 Drain 来源。
        // 其它库存不影响当前订单的未来动作，不应扩大规范化状态键。
        var relevantResourceKeys = demandGroups
            .SelectMany(entry => entry.Options)
            .Select(option => new SourceKey(option.SourceZone, option.SourceType))
            .ToHashSet();
        foreach (var bench in rules.Workbenches)
        foreach (var helperRule in bench.HelperDrainAlternatives)
        foreach (var key in inventory.Keys)
        {
            if (key.Zone == helperRule.SourceZone &&
                key.Type.Liquid == bench.StoredLiquidType)
                relevantResourceKeys.Add(key);
        }

        var resourceKeys = relevantResourceKeys
            .OrderBy(key => key.Zone)
            .ThenBy(key => key.Type.TypeId.Value)
            .ThenBy(key => key.Type.Liquid)
            .ToArray();
        var resourceIndex = resourceKeys
            .Select((key, index) => (key, index))
            .ToDictionary(pair => pair.key, pair => pair.index);
        var inventoryVector = resourceKeys.Select(key => inventory[key]).ToArray();

        var benchCount = rules.Workbenches.Count;
        // 工作台区在规划开始时的物理占用：槽内全部 Jar，含被其它执行锁定的。
        // 口径与 ModelFeasibilityPathEvaluator.Matches 的 zone.Jars.Count 一致。
        var benchExisting = rules.Workbenches
            .Select(bench => ZoneAt(world, bench.Zone).Jars.Count)
            .ToArray();
        // 规划只会新增“来自上游”的 Jar；来源等于本区的 Jar 已经计入 benchExisting，
        // 不能再算一次，否则会把可行分支误剪。
        var benchIncoming = new int[benchCount];
        var benchFills = new int[benchCount];
        var benchDrains = new int[benchCount];

        var helperOptions = rules.Workbenches.Select(bench =>
            bench.HelperDrainAlternatives
                .SelectMany(rule => resourceKeys
                    .Where(key => key.Zone == rule.SourceZone &&
                                 key.Type.Liquid == bench.StoredLiquidType)
                    .Select(key => rule with
                    {
                        SourceType = key.Type,
                        TargetType = new JarType(key.Type.TypeId, LiquidMark.Empty),
                    }))
                .OrderBy(helper => helper.OperationZone!.Value - helper.SourceZone + 1)
                .ThenBy(helper => helper.SourceZone)
                .ThenBy(helper => helper.SourceType.TypeId.Value)
                .ThenBy(helper => helper.SourceType.Liquid)
                .ToArray())
            .ToArray();

        var current = new List<ModelJarLineage>(order.TotalJars + rules.Workbenches.Sum(item => item.MaximumHelperCount));
        var memo = new Dictionary<string, PrefixMemo>(StringComparer.Ordinal);
        ModelFeasibilityPath? best = null;
        var bestCost = int.MaxValue;
        var demandCost = 0;
        var helperCost = 0;

        SearchDemandGroup(0);
        metrics = Snapshot();
        return best;

        void SearchDemandGroup(int groupIndex)
        {
            visited++;
            if (groupIndex == demandGroups.Length)
            {
                SearchHelpers(0);
                return;
            }

            AllocateGroupOption(groupIndex, 0, demandGroups[groupIndex].Group.Count);
        }

        void AllocateGroupOption(int groupIndex, int optionIndex, int remaining)
        {
            visited++;
            var entry = demandGroups[groupIndex];
            if (remaining == 0)
            {
                SearchDemandGroup(groupIndex + 1);
                return;
            }

            if (optionIndex >= entry.Options.Length)
            {
                inventoryPruned++;
                return;
            }

            var option = entry.Options[optionIndex];
            var sourceKey = new SourceKey(option.SourceZone, option.SourceType);
            var sourceIndex = resourceIndex[sourceKey];
            var maxCount = Math.Min(remaining, inventoryVector[sourceIndex]);
            if (maxCount == 0)
            {
                AllocateGroupOption(groupIndex, optionIndex + 1, remaining);
                return;
            }

            // 每个规则选项一次性分配 0..N 个同类 Jar，避免逐副本的排列分支。
            for (var count = maxCount; count >= 0; count--)
            {
                if (count > 0)
                {
                    inventoryVector[sourceIndex] -= count;
                    for (var copy = 0; copy < count; copy++)
                        current.Add(option with { });
                    ApplyDemandEffects(option, count, +1);
                    demandCost += DemandCost(option, rules.FinalWorkbenchZone) * count;
                }

                var nextRemaining = remaining - count;
                var key = StateKey(groupIndex, optionIndex + 1, nextRemaining);
                var prefix = PrefixSignature();
                var dominated = memo.TryGetValue(key, out var known) &&
                    (known.Cost < demandCost ||
                     known.Cost == demandCost &&
                     string.CompareOrdinal(known.Signature, prefix) <= 0);

                if (dominated)
                {
                    sharedPruned++;
                }
                else if (best is not null && demandCost > bestCost)
                {
                    costPruned++;
                }
                else if (PartialCapacityAllows())
                {
                    memo[key] = new PrefixMemo(demandCost, prefix);
                    AllocateGroupOption(groupIndex, optionIndex + 1, nextRemaining);
                }
                else
                {
                    capacityPruned++;
                }

                if (count > 0)
                {
                    demandCost -= DemandCost(option, rules.FinalWorkbenchZone) * count;
                    ApplyDemandEffects(option, count, -1);
                    current.RemoveRange(current.Count - count, count);
                    inventoryVector[sourceIndex] += count;
                }
            }
        }

        void SearchHelpers(int benchIndex)
        {
            visited++;
            if (benchIndex == rules.Workbenches.Count)
            {
                complete++;
                var path = new ModelFeasibilityPath(current, rules.FinalWorkbenchZone);
                if (!rules.ContainsPath(path) ||
                    !path.MatchesOrder(order) ||
                    !path.Matches(world))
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
            var localConsumption = current
                .Where(jar => !jar.IsHelper && jar.OperationZone == bench.Zone)
                .Sum(jar => jar.LiquidDelta);
            var downstreamConsumption = rules.Workbenches
                .Where(next => next.Zone > bench.Zone)
                .Sum(next => Math.Max(0, current
                    .Where(jar => !jar.IsHelper && jar.OperationZone == next.Zone)
                    .Sum(jar => jar.LiquidDelta)));
            var incoming = IncomingAt(bench.Zone);
            // 辅助 Jar 的上限：液体需求决定总量；容量只限制“从上游进入本区”的那部分，
            // 来源等于本区的辅助 Jar 已在规划开始时占槽，不新增占位。
            var incomingRoom = Math.Max(0, bench.JarCapacity - benchExisting[benchIndex] - incoming);
            var localSupply = ZoneAt(world, bench.Zone).Jars
                .Count(jar => jar.ExecutionId is null && jar.Type.Liquid == bench.StoredLiquidType);
            var maxHelpers = Math.Min(
                Math.Max(0, localConsumption + downstreamConsumption),
                incomingRoom + localSupply);

            for (var count = 0; count <= maxHelpers; count++)
                ChooseHelpers(benchIndex, count, 0);
        }

        void ChooseHelpers(int benchIndex, int remaining, int minOptionIndex)
        {
            visited++;
            if (remaining == 0)
            {
                SearchHelpers(benchIndex + 1);
                return;
            }

            var bench = rules.Workbenches[benchIndex];
            var options = helperOptions[benchIndex];
            for (var index = minOptionIndex; index < options.Length; index++)
            {
                var helper = options[index];
                var sourceKey = new SourceKey(helper.SourceZone, helper.SourceType);
                var sourceIndex = resourceIndex[sourceKey];
                if (inventoryVector[sourceIndex] <= 0)
                {
                    inventoryPruned++;
                    continue;
                }
                if (!CanAddHelper(helper))
                {
                    capacityPruned++;
                    continue;
                }

                var cost = helper.OperationZone!.Value - helper.SourceZone + 1;
                if (best is not null && demandCost + helperCost + cost > bestCost)
                {
                    costPruned++;
                    continue;
                }

                inventoryVector[sourceIndex]--;
                current.Add(helper with { });
                helperCost += cost;
                ChooseHelpers(benchIndex, remaining - 1, index);
                helperCost -= cost;
                current.RemoveAt(current.Count - 1);
                inventoryVector[sourceIndex]++;
            }
        }

        bool CanAddHelper(ModelJarLineage helper)
        {
            for (var index = 0; index < rules.Workbenches.Count; index++)
            {
                var bench = rules.Workbenches[index];
                if (helper.SourceZone > bench.Zone || helper.OperationZone!.Value < bench.Zone)
                    continue;

                // 来源等于本区的辅助 Jar 已在 benchExisting 里占槽，不新增占位。
                var added = helper.SourceZone < bench.Zone ? 1 : 0;
                if (benchExisting[index] + IncomingAt(bench.Zone) + added > bench.JarCapacity)
                    return false;
            }
            return true;
        }

        /// <summary>已规划的、会从上游进入该区的 Jar 数；口径与 Matches 的 incoming 一致。</summary>
        int IncomingAt(int zone) => current.Count(jar =>
            jar.SourceZone < zone &&
            (!jar.IsHelper || jar.OperationZone!.Value >= zone));

        void ApplyDemandEffects(ModelJarLineage option, int count, int direction)
        {
            for (var index = 0; index < rules.Workbenches.Count; index++)
            {
                var bench = rules.Workbenches[index];
                if (option.SourceZone < bench.Zone)
                    benchIncoming[index] += direction * count;
                if (option.OperationZone == bench.Zone)
                {
                    if (option.LiquidDelta == 1) benchFills[index] += direction * count;
                    if (option.LiquidDelta == -1) benchDrains[index] += direction * count;
                }
            }
        }

        bool PartialCapacityAllows()
        {
            for (var index = 0; index < rules.Workbenches.Count; index++)
            {
                if (benchExisting[index] + benchIncoming[index] > rules.Workbenches[index].JarCapacity)
                    return false;
            }
            return true;
        }

        string StateKey(int groupIndex, int optionIndex, int remaining)
        {
            return string.Concat(
                groupIndex, "/", optionIndex, "/", remaining, "|",
                string.Join(",", inventoryVector), "|",
                string.Join(",", benchIncoming), "|",
                string.Join(",", benchFills), "|",
                string.Join(",", benchDrains));
        }

        string PrefixSignature() => string.Join(";", current
            .Where(jar => !jar.IsHelper)
            .Select(LineageKey)
            .OrderBy(value => value, StringComparer.Ordinal));

        string LineageKey(ModelJarLineage jar) =>
            $"{jar.SourceZone}:{jar.SourceType.TypeId.Value}:{(int)jar.SourceType.Liquid}:" +
            $"{jar.OperationZone?.ToString() ?? "-"}:{jar.TargetType?.TypeId.Value.ToString() ?? "-"}:" +
            $"{(jar.TargetType is { } target ? (int)target.Liquid : -1)}:{(int?)jar.OperationKind ?? -1}";

        ModelFeasibilitySearchMetrics Snapshot() =>
            new(visited, inventoryPruned, sharedPruned, capacityPruned, costPruned, complete);
    }

    private static int DemandCost(ModelJarLineage option, int finalZone) =>
        finalZone + 1 - option.SourceZone + (option.OperationZone is null ? 0 : 1);

    private static Zone ZoneAt(World world, int index) => index switch
    {
        ModelState.Resource => world.Resource,
        ModelState.Main => world.Main,
        ModelState.Secondary => world.Secondary,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };
}

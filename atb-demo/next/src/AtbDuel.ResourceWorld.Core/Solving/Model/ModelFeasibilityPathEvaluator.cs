using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 规则路径评估器：将库存无关的规则路径与实时 World 快照进行只读匹配，
/// 并计算液体供给代价。它不修改 World，也不创建执行计划。
/// </summary>
internal static class ModelFeasibilityPathEvaluator
{
    public static int PredictedCost(ModelFeasibilityPath path, World world)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(world);
        if (!ModelLiquidFlowAllocator.TryResolve(world, path.LastWorkbenchZone, path.Operations, out var transfers, out _))
        {
            return int.MaxValue;
        }

        return path.Cost + transfers.Values.Sum(transfer => transfer.Count);
    }

    /// <summary>检查该路径最终交付的 Jar 多重集是否与指定订单完全一致。</summary>
    public static bool MatchesOrder(ModelFeasibilityPath path, OrderDemand order)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(order);
        var actual = path.Jars
            .Where(jar => !jar.IsHelper)
            .GroupBy(jar => jar.OperationZone is null ? jar.SourceType : jar.TargetType!.Value)
            .ToDictionary(group => group.Key, group => group.Count());
        return actual.Count == order.Counts.Count &&
               order.Counts.All(pair => actual.GetValueOrDefault(pair.Key) == pair.Value);
    }

    /// <summary>检查当前世界是否满足这条规则路径的初始资源条件；不改变世界。</summary>
    public static bool Matches(ModelFeasibilityPath path, World world)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(world);

        foreach (var zoneRequirement in path.SourceJars.GroupBy(item => item.Key.Zone))
        {
            var zone = ZoneAt(world, zoneRequirement.Key);
            var remainingByType = zone.Jars
                .Where(jar => jar.ExecutionId is null)
                .GroupBy(jar => jar.Type)
                .ToDictionary(group => group.Key, group => group.Count());

            // 先分配精确类型需求，剩余 Jar 才能被“任意同液性”辅助 Drain 使用。
            foreach (var requirement in zoneRequirement.Where(item => item.Key.Type.TypeId.Value != 0))
            {
                var available = remainingByType.GetValueOrDefault(requirement.Key.Type);
                if (available < requirement.Value)
                {
                    return false;
                }

                remainingByType[requirement.Key.Type] = available - requirement.Value;
            }

            foreach (var wildcard in zoneRequirement
                         .Where(item => item.Key.Type.TypeId.Value == 0)
                         .GroupBy(item => item.Key.Type.Liquid))
            {
                var required = wildcard.Sum(item => item.Value);
                var available = remainingByType
                    .Where(item => item.Key.Liquid == wildcard.Key)
                    .Sum(item => item.Value);
                if (available < required)
                {
                    return false;
                }
            }
        }

        // 上游来源的 Jar 到达工作台时会占用额外槽位；工作台本地来源已经计入当前占用。
        for (var zoneIndex = ModelState.Main; zoneIndex <= path.LastWorkbenchZone; zoneIndex++)
        {
            var incoming = path.Jars.Count(jar =>
                jar.SourceZone < zoneIndex &&
                (!jar.IsHelper || jar.OperationZone!.Value >= zoneIndex));
            var zone = ZoneAt(world, zoneIndex);
            if (zone.Jars.Count + incoming > zone.JarCapacity)
            {
                return false;
            }
        }

        return ModelLiquidFlowAllocator.TryResolve(
            world, path.LastWorkbenchZone, path.Operations, out _, out _);
    }

    private static Zone ZoneAt(World world, int index) => index switch
    {
        ModelState.Resource => world.Resource,
        ModelState.Main => world.Main,
        ModelState.Secondary => world.Secondary,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };
}

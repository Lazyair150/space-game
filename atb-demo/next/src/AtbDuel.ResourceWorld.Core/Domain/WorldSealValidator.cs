namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 封存前的不变量校验：只读检查容量、液体存量/预留、Jar 唯一归属与执行占用，
/// 以及工作台队列与结果缓存是否清空。它不修改世界、不决定命令结果语义，
/// 只返回人类可读的问题列表；是否拒绝封存仍由 World 决定。
/// </summary>
internal static class WorldSealValidator
{
    public static List<string> Validate(IReadOnlyList<Zone> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);

        var problems = new List<string>();
        var seen = new HashSet<Jar>();

        foreach (var zone in zones)
        {
            if (zone.Jars.Count > zone.JarCapacity)
            {
                problems.Add($"{zone.Name} 的 jar 数量超过容量。");
            }

            if (zone.StoredLiquidCount < 0 || zone.StoredLiquidCount > zone.LiquidCapacity)
            {
                problems.Add($"{zone.Name} 的液体存量越界。");
            }

            if (zone.ReservedLiquidCount < 0 || zone.ReservedLiquidCount > zone.StoredLiquidCount)
            {
                problems.Add($"{zone.Name} 的液体预留越界。");
            }
            else if (zone.ReservedLiquidCount != 0)
            {
                problems.Add($"{zone.Name} 仍有 {zone.ReservedLiquidCount} 份液体预留未释放。");
            }

            foreach (var (type, count) in zone.LiquidStocks)
            {
                if (type == LiquidMark.Empty || count < 0 || (count > 0 && !zone.AcceptedLiquids.Contains(type)))
                    problems.Add($"{zone.Name} 的存量液性 {type} 不在接受集合内或数量非法。");
                var reserved = zone.ReservedLiquidCountForType(type);
                if (reserved < 0 || reserved > count)
                    problems.Add($"{zone.Name} 的 {type} 预留越界。");
            }

            foreach (var jar in zone.Jars)
            {
                if (!seen.Add(jar))
                {
                    problems.Add($"jar {jar.Type} 同时属于多个区。");
                }

                if (jar.ExecutionId is not null)
                {
                    problems.Add($"jar {jar.Type} 仍被运行中的执行占用。");
                }
            }
        }

        foreach (var zone in zones)
        {
            if (zone.Workbench is { } workbench)
            {
                if (workbench.OperationQueue.Count > 0)
                {
                    problems.Add($"{zone.Name} 的工作台 {workbench.OperationQueue.Count} 个队列项尚未清空。");
                }

                if (workbench.OperationQueue.HasPendingResults)
                {
                    problems.Add($"{zone.Name} 的工作台仍有未取走的结果缓存。");
                }
            }
        }

        return problems;
    }
}

using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 只读的世界不变式检查。对应 Petri 网的 place invariant：不搬动、不修复，
/// 只报告“某个事实被破坏”。调用方决定是否中止。
/// </summary>
internal static class WorldInvariants
{
    public static IReadOnlyList<string> Check(World world) => Check(world, null);

    /// <summary>
    /// 在基础世界不变式之外，核对宿主提供的执行集合与资源预留、Jar 锁和队列关系。
    /// 执行集合由协调者持有，因此 World 单独并不拥有完整的执行生命周期视图。
    /// </summary>
    public static IReadOnlyList<string> Check(World world, IEnumerable<Execution>? executions)
    {
        ArgumentNullException.ThrowIfNull(world);
        var problems = new List<string>();
        var zones = new[] { world.Resource, world.Main, world.Secondary, world.Order };
        var owners = new Dictionary<Jar, Zone>(ReferenceEqualityComparer.Instance);

        foreach (var zone in zones)
        {
            if (zone.Jars.Count > zone.JarCapacity)
                problems.Add($"{zone.Name} 的 jar 数 {zone.Jars.Count} 超过容量 {zone.JarCapacity}");
            if (zone.StoredLiquidCount < 0)
                problems.Add($"{zone.Name} 的散装液数量为负：{zone.StoredLiquidCount}");
            if (zone.LiquidCapacity >= 0 && zone.StoredLiquidCount > zone.LiquidCapacity)
                problems.Add($"{zone.Name} 的散装液 {zone.StoredLiquidCount} 超过容量 {zone.LiquidCapacity}");
            if (zone.ReservedLiquidCount < 0 || zone.ReservedLiquidCount > zone.StoredLiquidCount)
                problems.Add($"{zone.Name} 的预留液 {zone.ReservedLiquidCount} 不在 0..{zone.StoredLiquidCount} 内");
            foreach (var (type, count) in zone.LiquidStocks)
            {
                if (type == LiquidMark.Empty || count < 0 || (count > 0 && !zone.AcceptedLiquids.Contains(type)))
                    problems.Add($"{zone.Name} 存有非法或不接受的液性 {type}：{count}");
                var reserved = zone.ReservedLiquidCountForType(type);
                if (reserved < 0 || reserved > count)
                    problems.Add($"{zone.Name} 的 {type} 预留 {reserved} 不在 0..{count} 内");
            }

            if (zone.IsWorkbenchSlot && zone.Workbench is null)
            {
                if (zone.Jars.Count > 0)
                    problems.Add($"{zone.Name} 是空槽位但仍有 {zone.Jars.Count} 只 jar");
                if (zone.StoredLiquidCount > 0)
                    problems.Add($"{zone.Name} 是空槽位但仍有 {zone.StoredLiquidCount} 份散装液");
            }

            foreach (var (executionId, count) in zone.LiquidReservationSnapshot())
            {
                if (executionId <= 0 || count <= 0)
                    problems.Add($"{zone.Name} 存在非法预留项：ExecutionId={executionId}, Count={count}");
            }

            foreach (var jar in zone.Jars)
            {
                if (owners.TryGetValue(jar, out var first))
                    problems.Add($"jar {jar.Type} 同时在 {first.Name} 与 {zone.Name}");
                else
                    owners[jar] = zone;
            }
        }

        if (executions is null) return problems;

        var byId = new Dictionary<int, Execution>();
        foreach (var execution in executions)
        {
            if (execution.ExecutionId is not { } id)
            {
                problems.Add($"执行实例处于 {execution.State}，但没有 ExecutionId");
                continue;
            }

            if (!byId.TryAdd(id, execution))
                problems.Add($"ExecutionId {id} 被多个执行实例重复使用");

            // Faulted 是终态（与 Execution.IsTerminal / WorldScheduler.IsTerminal 一致），
            // 但它不经过终态清理：世界已故障，不能再写世界，
            // 因此它持有的锁与预留是设计意图的冻结残留，不作为不变量破坏报告。
            if (execution.State == ExecutionState.Faulted) continue;

            var terminal = execution.State is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed;
            if (terminal && execution.LockedJars.Count != 0)
                problems.Add($"终态执行 #{id} 仍跟踪 {execution.LockedJars.Count} 只锁定 Jar");

            if (terminal && zones.Any(zone =>
                zone.Workbench?.OperationQueue.HasPendingResultForExecution(id) == true))
                problems.Add($"终态执行 #{id} 仍残留工作台队列结果缓存");

            foreach (var jar in execution.LockedJars)
            {
                var occurrenceCount = zones.Sum(zone => zone.Jars.Count(item => ReferenceEquals(item, jar)));
                if (occurrenceCount != 1 || jar.ExecutionId != id)
                    problems.Add($"执行 #{id} 的锁定 Jar {jar.Type} 不再唯一归属或锁定身份不匹配");
            }
        }

        foreach (var zone in zones)
        {
            foreach (var (executionId, count) in zone.LiquidReservationSnapshot())
            {
                if (!byId.TryGetValue(executionId, out var execution))
                    problems.Add($"{zone.Name} 的预留 {count} 份液体属于未知执行 #{executionId}");
                else if (execution.State is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed)
                    problems.Add($"{zone.Name} 的终态执行 #{executionId} 仍残留 {count} 份液体预留");
            }

            if (zone.Workbench is null) continue;
            foreach (var entry in zone.Workbench.OperationQueue.Entries)
            {
                // Faulted 执行的队列项同样属于冻结残留：世界已故障，它不会再被泵动或清理。
                if (byId.TryGetValue(entry.ExecutionId, out var owner) && owner.State == ExecutionState.Faulted)
                    continue;

                if (!byId.TryGetValue(entry.ExecutionId, out var execution) ||
                    execution.State is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed)
                {
                    problems.Add($"{zone.Name} 队列项引用了不存在或已终止的执行 #{entry.ExecutionId}");
                    continue;
                }

                if (entry.Jar.ExecutionId != entry.ExecutionId ||
                    !execution.LockedJars.Contains(entry.Jar))
                    problems.Add($"{zone.Name} 队列项的 Jar 不属于执行 #{entry.ExecutionId} 的锁定集合");
            }
        }

        return problems;
    }
}

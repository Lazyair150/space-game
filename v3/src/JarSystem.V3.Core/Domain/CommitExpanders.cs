namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 域提供的展开器。展开只读世界状态并返回冻结的 <see cref="ExpansionResult"/>；
/// 业务拒绝通过 <see cref="ExpansionOutcome.Rejected"/> 返回，失败时不留下任何阴影变更。
/// </summary>
internal static class CommitExpanders
{
    /// <summary>
    /// Gate 业务意图展开：候选校验 → Accepted Prefix（只按目标 Jar 容量截断）→
    /// 液体量 → 液体接受/容量 → 冻结。
    /// </summary>
    public static ExpansionOutcome ExpandGate(
        string from,
        string to,
        Zone source,
        Zone target,
        int jarCapacity,
        int liquidCapacity,
        IReadOnlySet<LiquidMark> acceptedLiquids,
        IReadOnlyList<Jar> requested,
        LiquidMark liquidType,
        int liquidCount,
        int executionId,
        int availableLiquid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(acceptedLiquids);
        ArgumentNullException.ThrowIfNull(requested);

        var freeSlots = Math.Max(0, jarCapacity - target.Jars.Count);
        var accepted = Math.Min(requested.Count, freeSlots);
        if (accepted == 0 && requested.Count > 0)
        {
            return ExpansionOutcome.Rejected(WorldCommandResult.Reject(
                WorldCommandRejection.Capacity,
                $"闸门 {from}→{to} 放不下：目的区容量 {jarCapacity}，" +
                $"已有 {target.Jars.Count}，要放 {requested.Count}。"));
        }

        if (liquidCount > 0)
        {
            if (!acceptedLiquids.Contains(liquidType))
            {
                return ExpansionOutcome.Rejected(WorldCommandResult.Reject(
                    WorldCommandRejection.InvalidArgument,
                    $"闸门 {from}→{to} 不接受 {liquidType}。"));
            }

            if (target.StoredLiquidCount + liquidCount > liquidCapacity)
            {
                return ExpansionOutcome.Rejected(WorldCommandResult.Reject(
                    WorldCommandRejection.Capacity,
                    $"闸门 {from}→{to} 散装液放不下：目的区容量 {liquidCapacity}，" +
                    $"已有 {target.StoredLiquidCount}，要放 {liquidCount}。"));
            }

            if (availableLiquid < liquidCount)
            {
                return ExpansionOutcome.Rejected(WorldCommandResult.Reject(
                    WorldCommandRejection.Capacity,
                    $"闸门 {from}→{to} 散装液不足：请求 {liquidCount}，" +
                    $"源区可用 {availableLiquid}。"));
            }
        }

        var acceptedJars = requested.Take(accepted).ToList();
        var ops = new List<PrimitiveOp>(acceptedJars.Count + 1);
        foreach (var jar in acceptedJars)
        {
            ops.Add(new JarTransferOp(source, target, jar, executionId));
        }

        if (liquidCount > 0)
        {
            ops.Add(new ReservedLiquidTransferOp(source, target, liquidType, executionId, liquidCount));
        }

        var partial = accepted < requested.Count;
        return ExpansionOutcome.Accepted(new ExpansionResult(
            ops,
            [new FactCandidate("GateOpened", null)],
            partial,
            partial ? StopReason.TargetJarCapacityReached : StopReason.None,
            [
                new ReadDependency(DependencyKind.ZoneJarCount, target.Name, target.Jars.Count),
                new ReadDependency(DependencyKind.ZoneLiquidCount, target.Name, target.StoredLiquidCount),
                new ReadDependency(DependencyKind.ZoneLiquidCount, source.Name, source.StoredLiquidCount),
            ]));
    }
}

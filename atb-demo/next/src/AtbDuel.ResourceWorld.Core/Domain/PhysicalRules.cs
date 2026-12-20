namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>一条路线边界声明的容量与可接受液性上界（ADR-0022）。</summary>
internal readonly record struct BoundaryLimits(
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlySet<LiquidMark> AcceptedLiquids);

/// <summary>单只 jar 跨区移动的规则判定分类；调用方映射为各自的拒绝类型与消息。</summary>
internal enum JarMoveCheck
{
    None,
    SourceSlotClosed,
    TargetSlotClosed,
    SourceMissing,
    JarOccupiedByOtherExecution,
    DeclaredJarCapacityReached,
    TargetCapacityReached,
}

/// <summary>
/// 物理前置条件单一来源（ADR-0022）：模型路线边界声明、区 Check、移动通道逐个体判定
/// 共用这里的无状态纯规则。消息文本与拒绝分类由各阶段自行映射，不在此重复编码。
/// </summary>
internal static class PhysicalRules
{
    private static readonly IReadOnlySet<LiquidMark> NoAcceptedLiquids = new HashSet<LiquidMark>();

    /// <summary>
    /// 路线边界声明：到订单区的最后一段受最后一台工作台的 jar 容量限制且不接受散装液；
    /// 空槽位以零容量边界表达。模型与移动登记声明共用此式。
    /// </summary>
    internal static BoundaryLimits RouteBoundaryLimits(Zone from, Zone to, bool toOrder)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var fromEmptySlot = from.IsWorkbenchSlot && from.Workbench is null;
        var toEmptySlot = to.IsWorkbenchSlot && to.Workbench is null;
        var jarCapacity = toOrder
            ? fromEmptySlot ? 0 : from.Workbench?.JarCapacity ?? int.MaxValue
            : toEmptySlot ? 0 : to.JarCapacity;
        var liquidCapacity = toOrder || toEmptySlot || fromEmptySlot ? 0 : to.LiquidCapacity;
        var accepted = toOrder || toEmptySlot || fromEmptySlot
            ? NoAcceptedLiquids
            : to.AcceptedLiquids;
        return new BoundaryLimits(jarCapacity, liquidCapacity, accepted);
    }

    /// <summary>目标区是否还能接受这一只 jar（空槽关闭、未持有、容量上界）。</summary>
    internal static bool CanAcceptJar(Zone target, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);
        if (target.IsWorkbenchSlot && target.Workbench is null)
        {
            return false;
        }

        return !target.Jars.Contains(jar) && target.Jars.Count < target.JarCapacity;
    }

    /// <summary>
    /// 单只 jar 跨区移动的固定顺序前置检查：源/目标空槽、源包含、占用归属、
    /// 边界声明容量、目标区实际接受容量。Zone 与移动通道使用同一判定。
    /// </summary>
    internal static JarMoveCheck CheckJarMove(
        Zone source,
        Zone target,
        Jar jar,
        int? executionId,
        int? declaredJarCapacity = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);

        if (source.IsWorkbenchSlot && source.Workbench is null)
        {
            return JarMoveCheck.SourceSlotClosed;
        }

        if (target.IsWorkbenchSlot && target.Workbench is null)
        {
            return JarMoveCheck.TargetSlotClosed;
        }

        if (!source.Jars.Contains(jar))
        {
            return JarMoveCheck.SourceMissing;
        }

        if (jar.ExecutionId is not null && jar.ExecutionId != executionId)
        {
            return JarMoveCheck.JarOccupiedByOtherExecution;
        }

        if (declaredJarCapacity is { } capacity && target.Jars.Count >= capacity)
        {
            return JarMoveCheck.DeclaredJarCapacityReached;
        }

        if (!target.CanAcceptJar(jar))
        {
            return JarMoveCheck.TargetCapacityReached;
        }

        return JarMoveCheck.None;
    }

    /// <summary>目标区在给定容量上界下是否还能容纳 count 份散装液。</summary>
    internal static bool HasLiquidCapacity(Zone target, int count, int liquidCapacity)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.StoredLiquidCount + count <= liquidCapacity;
    }

    /// <summary>
    /// 目标区是否接受并可容纳 count 份（至少 1 份）散装液：空槽关闭、液性集、
    /// 容量上界（同一阈值式）以及工作台单液种匹配。
    /// </summary>
    internal static bool CanAcceptLiquid(
        Zone target,
        LiquidMark type,
        int count,
        int liquidCapacity,
        IReadOnlySet<LiquidMark> acceptedLiquids)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(acceptedLiquids);

        if (target.IsWorkbenchSlot && target.Workbench is null)
        {
            return false;
        }

        if (type == LiquidMark.Empty || !acceptedLiquids.Contains(type))
        {
            return false;
        }

        var additional = count < 1 ? 1 : count;
        if (!HasLiquidCapacity(target, additional, liquidCapacity))
        {
            return false;
        }

        return target.Workbench is null || target.Workbench.StoredLiquidType == type;
    }
}

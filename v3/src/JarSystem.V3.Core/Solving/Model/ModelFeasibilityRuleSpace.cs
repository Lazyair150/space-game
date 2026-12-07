using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>
/// 一组同类型订单 Jar 的规则分支。Alternatives 是单只 Jar 的合法来源/操作选项，
/// Count 表示需要从该集合中选择多少次；这里不构造 Count 次选择的笛卡尔积。
/// </summary>
public sealed class ModelDemandRuleGroup
{
    internal ModelDemandRuleGroup(JarType target, int count, IEnumerable<ModelJarLineage> alternatives)
    {
        Target = target;
        Count = count;
        Alternatives = Array.AsReadOnly(alternatives.ToArray());
    }

    public JarType Target { get; }
    public int Count { get; }
    public IReadOnlyList<ModelJarLineage> Alternatives { get; }
}

/// <summary>
/// 一个工作台的规则约束与辅助 Drain 候选。辅助候选是可重复选择的单 Jar 规则，
/// 数量上限由工作台容量约束；具体需要几个辅助 Jar 取决于最终选择的需求操作和液体流转。
/// </summary>
public sealed class ModelWorkbenchRuleSpace
{
    internal ModelWorkbenchRuleSpace(
        int zone,
        Workbench workbench,
        IEnumerable<ModelJarLineage> helperDrainAlternatives)
    {
        Zone = zone;
        JarCapacity = workbench.JarCapacity;
        LiquidCapacity = workbench.LiquidCapacity;
        StoredLiquidType = workbench.StoredLiquidType;
        AcceptedLiquids = new ReadOnlySet<LiquidMark>(new HashSet<LiquidMark>(workbench.AcceptedLiquids));
        HelperDrainAlternatives = Array.AsReadOnly(helperDrainAlternatives.ToArray());
    }

    public int Zone { get; }
    public int JarCapacity { get; }
    public int LiquidCapacity { get; }
    public LiquidMark StoredLiquidType { get; }
    public IReadOnlySet<LiquidMark> AcceptedLiquids { get; }
    public IReadOnlyList<ModelJarLineage> HelperDrainAlternatives { get; }

    /// <summary>辅助 Jar 的硬上限；实际可用上限还受需求 Jar 的占槽情况约束。</summary>
    public int MaximumHelperCount => JarCapacity;
}

/// <summary>
/// 与库存无关的压缩规则空间。
///
/// 它只保存每种需求 Jar 的单 Jar 规则选项、工作台约束和辅助 Drain 规则，
/// 不将不同 Jar 的选项展开成完整组合。库存匹配与具体路径物化由后续求解阶段完成。
/// </summary>
public sealed class ModelFeasibilityRuleSpace
{
    private ModelFeasibilityRuleSpace(
        OrderType orderType,
        int finalWorkbenchZone,
        int finalWorkbenchJarCapacity,
        IEnumerable<ModelDemandRuleGroup> demandGroups,
        IEnumerable<ModelWorkbenchRuleSpace> workbenches,
        string? rejection)
    {
        OrderType = orderType;
        FinalWorkbenchZone = finalWorkbenchZone;
        FinalWorkbenchJarCapacity = finalWorkbenchJarCapacity;
        DemandGroups = Array.AsReadOnly(demandGroups.ToArray());
        Workbenches = Array.AsReadOnly(workbenches.ToArray());
        Rejection = rejection;
    }

    public OrderType OrderType { get; }
    public int FinalWorkbenchZone { get; }
    public int FinalWorkbenchJarCapacity { get; }
    public IReadOnlyList<ModelDemandRuleGroup> DemandGroups { get; }
    public IReadOnlyList<ModelWorkbenchRuleSpace> Workbenches { get; }
    public string? Rejection { get; }
    public bool IsStructurallyFeasible => Rejection is null;
    public int RequiredJarCount => DemandGroups.Sum(group => group.Count);

    /// <summary>检查一条具体路径是否属于本规则空间，不枚举其他路径组合。</summary>
    public bool ContainsPath(ModelFeasibilityPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!IsStructurallyFeasible || path.LastWorkbenchZone != FinalWorkbenchZone)
            return false;

        var selectedDemandCounts = new Dictionary<JarType, int>();
        foreach (var lineage in path.Jars)
        {
            if (lineage.IsHelper)
            {
                var bench = Workbenches.FirstOrDefault(item => item.Zone == lineage.OperationZone);
                if (bench is null ||
                    !bench.HelperDrainAlternatives.Any(rule =>
                        rule.SourceZone == lineage.SourceZone &&
                        rule.OperationZone == lineage.OperationZone &&
                        rule.SourceType.Liquid == lineage.SourceType.Liquid &&
                        lineage.SourceType.Liquid == bench.StoredLiquidType &&
                        lineage.TargetType == new JarType(lineage.SourceType.Shape, LiquidMark.Empty) &&
                        lineage.OperationKind == WorkbenchOperationKind.Drain))
                    return false;
                continue;
            }

            var deliveredType = lineage.OperationZone is null
                ? lineage.SourceType
                : lineage.TargetType ?? default;
            var group = DemandGroups.FirstOrDefault(item => item.Target == deliveredType);
            if (group is null || !group.Alternatives.Contains(lineage))
                return false;
            selectedDemandCounts[deliveredType] =
                selectedDemandCounts.GetValueOrDefault(deliveredType) + 1;
        }

        return DemandGroups.All(group =>
            selectedDemandCounts.GetValueOrDefault(group.Target) == group.Count);
    }

    /// <summary>
    /// 构造完整的因子化规则空间。该方法不读取区域 Jar 或液体库存，
    /// 也不枚举需求 Jar 之间、需求 Jar 与辅助 Jar 之间的组合。
    /// </summary>
    public static ModelFeasibilityRuleSpace Create(World world, OrderDemand order)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);

        var main = world.Main.Workbench;
        var lastZone = order.Type == OrderType.A ? ModelState.Main : ModelState.Secondary;
        var secondary = order.Type == OrderType.B ? world.Secondary.Workbench : null;
        var finalBench = order.Type == OrderType.A ? main : secondary;

        if (main is null)
            return Empty(order, lastZone, 0, "主工作台槽位为空。");
        if (order.Type == OrderType.B && secondary is null)
            return Empty(order, lastZone, 0, "从工作台槽位为空：B 类订单需要从工作台。");
        if (finalBench is null || order.TotalJars > finalBench.JarCapacity)
            return Empty(order, lastZone, finalBench?.JarCapacity ?? 0,
                "订单不可行：Jar 总数超过最终交付工作台的 Jar 槽容量。");

        var benches = new List<(int Zone, Workbench Bench)> { (ModelState.Main, main) };
        if (secondary is not null)
            benches.Add((ModelState.Secondary, secondary));

        // 类型编号目录来自世界中已装配工作台的固定配置，而非当前 Jar 库存。
        // 即使 A 路线不经过从台，从台配置仍可声明世界中存在的 Jar 类型编号。
        var knownTypes = main.MainShapes
            .Concat(main.ExtraShapes)
            .Concat(secondary?.MainShapes ?? Array.Empty<ShapeId>())
            .Concat(secondary?.ExtraShapes ?? Array.Empty<ShapeId>())
            .Distinct()
            .ToArray();

        var groups = order.Counts
            .OrderBy(pair => pair.Key.Shape.Id)
            .ThenBy(pair => pair.Key.Liquid)
            .Select(pair => new ModelDemandRuleGroup(
                pair.Key,
                pair.Value,
                BuildDemandAlternatives(pair.Key, benches, knownTypes)))
            .ToArray();

        var workbenchRules = benches.Select(pair => new ModelWorkbenchRuleSpace(
            pair.Zone,
            pair.Bench,
            BuildHelperAlternatives(pair.Zone, pair.Bench))).ToArray();

        return new ModelFeasibilityRuleSpace(
            order.Type, lastZone, finalBench.JarCapacity, groups, workbenchRules, null);
    }

    private static ModelFeasibilityRuleSpace Empty(
        OrderDemand order,
        int lastZone,
        int finalCapacity,
        string rejection) =>
        new(order.Type, lastZone, finalCapacity, Array.Empty<ModelDemandRuleGroup>(),
            Array.Empty<ModelWorkbenchRuleSpace>(), rejection);

    private static IEnumerable<ModelJarLineage> BuildDemandAlternatives(
        JarType target,
        IReadOnlyList<(int Zone, Workbench Bench)> benches,
        IReadOnlyList<ShapeId> knownTypes)
    {
        var finalZone = benches[^1].Zone;
        for (var sourceZone = ModelState.Resource; sourceZone <= finalZone; sourceZone++)
            yield return new ModelJarLineage(sourceZone, target, null, null, null, 0, 0);

        foreach (var (operationZone, bench) in benches)
        {
            var sourceTypes = knownTypes
                .SelectMany(typeId => new[]
                {
                    new JarType(typeId, LiquidMark.Empty),
                    new JarType(typeId, bench.StoredLiquidType),
                });

            foreach (var source in sourceTypes)
            {
                var isDrain = target.IsEmpty &&
                    source.Shape == target.Shape &&
                    source.Liquid == bench.StoredLiquidType;
                if (!bench.CanProduce(target, source, out var liquidCost) && !isDrain)
                    continue;

                var operation = target.Liquid != LiquidMark.Empty
                    ? WorkbenchOperationKind.Fill
                    : isDrain
                        ? WorkbenchOperationKind.Drain
                        : WorkbenchOperationKind.Reshape;
                var liquidDelta = operation switch
                {
                    WorkbenchOperationKind.Drain => -1,
                    WorkbenchOperationKind.Fill => 1,
                    WorkbenchOperationKind.Reshape when source.IsEmpty => 1,
                    _ => 0,
                };

                for (var sourceZone = ModelState.Resource; sourceZone <= operationZone; sourceZone++)
                {
                    yield return new ModelJarLineage(
                        sourceZone, source, operationZone, target, operation, liquidCost, liquidDelta);
                }
            }
        }
    }

    private static IEnumerable<ModelJarLineage> BuildHelperAlternatives(int zone, Workbench bench)
    {
        // Drain 不依赖 Jar 类型编号；用 0 号哨兵表达“任意同液性的满 Jar”。
        // 具体库存匹配时才把哨兵绑定到实际来源 Jar 的编号。
        var source = new JarType(default, bench.StoredLiquidType);
        var target = new JarType(default, LiquidMark.Empty);
        for (var sourceZone = ModelState.Resource; sourceZone <= zone; sourceZone++)
        {
            yield return new ModelJarLineage(
                sourceZone,
                source,
                zone,
                target,
                WorkbenchOperationKind.Drain,
                0,
                -1,
                IsHelper: true);
        }
    }
}

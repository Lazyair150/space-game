using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 一只订单 Jar 在规则世界中的来源解释。SourceZone 使用 ModelState 的区域编号；
/// OperationZone 为 null 表示原样交付，否则表示该 Jar 在该工作台恰好操作一次。
/// </summary>
internal sealed record ModelJarLineage(
    int SourceZone,
    JarType SourceType,
    int? OperationZone,
    JarType? TargetType,
    WorkbenchOperationKind? OperationKind,
    int LiquidCost,
    int LiquidDelta,
    bool IsHelper = false);

/// <summary>一条与当前库存无关的订单规则路径。</summary>
internal sealed class ModelFeasibilityPath
{
    internal ModelFeasibilityPath(IEnumerable<ModelJarLineage> jars, int lastWorkbenchZone)
    {
        var jarArray = jars.ToArray();
        LastWorkbenchZone = lastWorkbenchZone;
        Jars = Array.AsReadOnly(jarArray);
        Cost = jarArray.Sum(jar => jar.IsHelper
            ? jar.OperationZone!.Value - jar.SourceZone + 1
            : LastWorkbenchZone + 1 - jar.SourceZone + (jar.OperationZone is null ? 0 : 1));
        SourceJars = jarArray
            .GroupBy(jar => (jar.SourceZone, jar.SourceType))
            .ToDictionary(group => group.Key, group => group.Count());
        Operations = Array.AsReadOnly(jarArray
            .Where(jar => jar.OperationZone is not null)
            .ToArray());
        RequiredLiquid = jarArray
            .Where(jar => jar.OperationZone is not null)
            .GroupBy(jar => jar.OperationZone!.Value)
            .ToDictionary(group => group.Key, group => Math.Max(0, group.Sum(jar => jar.LiquidDelta)));
        // Helper Drain 不依赖 Jar 类型编号；签名将具体 helper 类型归一化为通配哨兵，
        // 使库存中不同编号的同液性满 Jar 表示同一条规则路径。
        Signature = string.Join("|", jarArray
            .OrderBy(jar => jar.SourceZone)
            .ThenBy(jar => jar.IsHelper ? 0 : jar.SourceType.TypeId.Value)
            .ThenBy(jar => jar.SourceType.Liquid)
            .ThenBy(jar => jar.OperationZone)
            .ThenBy(jar => jar.IsHelper ? 0 : jar.TargetType?.TypeId.Value)
            .ThenBy(jar => jar.TargetType?.Liquid)
            .ThenBy(jar => jar.IsHelper)
            .Select(jar =>
            {
                var sourceType = jar.IsHelper
                    ? new JarType(default, jar.SourceType.Liquid)
                    : jar.SourceType;
                var targetType = jar.IsHelper
                    ? new JarType(default, LiquidMark.Empty)
                    : jar.TargetType;
                return $"{jar.SourceZone}:{sourceType}:{jar.OperationZone}:{targetType}:{jar.OperationKind}:{jar.IsHelper}";
            }));
    }

    public IReadOnlyList<ModelJarLineage> Jars { get; }
    public IReadOnlyDictionary<(int Zone, JarType Type), int> SourceJars { get; }
    public IReadOnlyList<ModelJarLineage> Operations { get; }
    public IReadOnlyDictionary<int, int> RequiredLiquid { get; }
    public int LastWorkbenchZone { get; }
    public int Cost { get; }
    public string Signature { get; }

    public int PredictedCost(World world) => ModelFeasibilityPathEvaluator.PredictedCost(this, world);

    /// <summary>检查该路径最终交付的 Jar 多重集是否与指定订单完全一致。</summary>
    public bool MatchesOrder(OrderDemand order) => ModelFeasibilityPathEvaluator.MatchesOrder(this, order);

    /// <summary>检查当前世界是否满足这条规则路径的初始资源条件；不改变世界。</summary>
    public bool Matches(World world) => ModelFeasibilityPathEvaluator.Matches(this, world);

    /// <summary>把被监视器选中的规则路径具体化为执行器使用的事件计划。</summary>
    public ModelPlan BuildPlan(ModelWorld model, World world) =>
        ModelPlanBuilder.Build(this, model, world);
}

/// <summary>规则求解结果。Paths 是完整枚举时的全部合法来源组合，不依赖世界库存。</summary>
internal sealed class ModelFeasibilityResult
{
    internal ModelFeasibilityResult(
        IReadOnlyList<ModelFeasibilityPath> paths,
        bool isComplete,
        string? rejection)
    {
        Paths = Array.AsReadOnly(paths.ToArray());
        IsComplete = isComplete;
        Rejection = rejection;
    }

    public IReadOnlyList<ModelFeasibilityPath> Paths { get; }
    public bool IsComplete { get; }
    public string? Rejection { get; }
    public bool CanBeFeasible => Paths.Count > 0;
}

/// <summary>
/// 规则求解器：只读取订单、路线与工作台配置，不读取任何区域的 Jar 或液体库存。
/// 每只 Jar 最多经历一次工作台操作；结果枚举所有合法来源/操作组合。
/// </summary>
internal static class ModelFeasibilityPlanner
{
    public static ModelFeasibilityResult Solve(World world, OrderDemand order, int maxPaths = 100_000) =>
        ModelFeasibilityRulePathEnumerator.Solve(world, order, maxPaths);
}

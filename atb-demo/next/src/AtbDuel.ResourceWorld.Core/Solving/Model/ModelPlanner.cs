using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 订单规则求解器：根据订单需求、固定路线和工作台参数反向描述合法规则空间。
/// 不读取当前 Jar 或散装液库存；库存只由 Monitor 匹配、由 Execution 复核。
/// </summary>
internal static class ModelPlanner
{
    /// <summary>
    /// 构造完整的因子化规则空间。此操作只建立单 Jar 选项与约束，不展开路径组合。
    /// </summary>
    public static ModelFeasibilityRuleSpace BuildRuleSpace(World world, OrderDemand order) =>
        ModelFeasibilityRuleSpace.Create(world, order);

    /// <summary>在数量型规范化状态空间中按当前库存选择最低代价的具体路径。</summary>
    public static ModelFeasibilityPath? FindBestMatchingPath(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace ruleSpace) =>
        ModelFeasibilityQuantitySolver.FindBest(world, order, ruleSpace, out _);

    /// <summary>选择最低代价路径，同时返回数量型状态搜索诊断计数。</summary>
    public static ModelFeasibilityPath? FindBestMatchingPath(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace ruleSpace,
        out ModelFeasibilitySearchMetrics metrics) =>
        ModelFeasibilityQuantitySolver.FindBest(world, order, ruleSpace, out metrics);

    /// <summary>旧逐副本 Matcher：仅供差分验证与回归对照使用。</summary>
    internal static ModelFeasibilityPath? FindBestMatchingPathLegacy(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace ruleSpace) =>
        ModelFeasibilityMatcher.FindBest(world, order, ruleSpace);

    /// <summary>旧 Matcher 诊断读出：保留原有剪枝计数口径供差分测试使用。</summary>
    internal static ModelFeasibilityPath? FindBestMatchingPathLegacy(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace ruleSpace,
        out ModelFeasibilitySearchMetrics metrics) =>
        ModelFeasibilityMatcher.FindBest(world, order, ruleSpace, out metrics);

    /// <summary>显式数量求解入口，供新旧实现差分验证。</summary>
    internal static ModelFeasibilityPath? FindBestMatchingPathByQuantity(
        World world,
        OrderDemand order,
        ModelFeasibilityRuleSpace ruleSpace,
        out ModelFeasibilitySearchMetrics metrics) =>
        ModelFeasibilityQuantitySolver.FindBest(world, order, ruleSpace, out metrics);

    /// <summary>
    /// 兼容接口：将规则空间物化为具体路径。maxPaths 是诊断/兼容枚举上限，
    /// 不代表规则空间本身的完整性。
    /// </summary>
    public static ModelFeasibilityResult Solve(
        World world,
        OrderDemand order,
        int maxPaths = 100_000) =>
        ModelFeasibilityPlanner.Solve(world, order, maxPaths);
}

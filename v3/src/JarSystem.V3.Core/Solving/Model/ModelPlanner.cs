using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>
/// 订单规则求解器：根据订单需求、固定路线和工作台参数反向枚举全部合法来源/操作组合。
/// 不读取当前 Jar 或散装液库存；库存只由 Monitor 匹配、由 Execution 复核。
/// </summary>
public static class ModelPlanner
{
    public static ModelFeasibilityResult Solve(
        World world,
        OrderDemand order,
        int maxPaths = 100_000) =>
        ModelFeasibilityPlanner.Solve(world, order, maxPaths);
}

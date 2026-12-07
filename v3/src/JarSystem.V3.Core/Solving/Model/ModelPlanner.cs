using JarSystem.V3.Core.Domain;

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

/// <summary>
/// 模型状态转移的纯函数。它只供阶段重放使用，不负责推导订单可行性路径。
/// </summary>
internal static class ModelStateTransitions
{
    internal static void ApplyGate(
        ModelState state,
        ModelBoundary gate,
        IReadOnlyDictionary<ModelJar, int> jars,
        LiquidMark liquidType,
        int liquidCount)
    {
        foreach (var (jar, count) in jars)
        {
            state.RemoveJar(gate.FromZone, jar, count);
            state.AddJar(gate.ToZone, jar, count);
        }

        if (liquidCount > 0)
        {
            state.RemoveLiquid(gate.FromZone, liquidType, liquidCount);
            state.AddLiquid(gate.ToZone, liquidType, liquidCount);
        }
    }

    internal static void ApplyWorkbench(ModelState state, WorkbenchAction action)
    {
        state.RemoveJar(action.Zone, action.Source, 1);
        state.AddJar(action.Zone, action.Target, 1);

        switch (action.Kind)
        {
            case WorkbenchOperationKind.Fill:
                state.RemoveLiquid(action.Zone, state.LiquidTypeOf(action.Zone), 1);
                break;
            case WorkbenchOperationKind.Drain:
                state.AddLiquid(action.Zone, state.LiquidTypeOf(action.Zone), 1);
                break;
            case WorkbenchOperationKind.Reshape when action.LiquidCost == 1:
                state.RemoveLiquid(action.Zone, state.LiquidTypeOf(action.Zone), 1);
                break;
        }
    }
}

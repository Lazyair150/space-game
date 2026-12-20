using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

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

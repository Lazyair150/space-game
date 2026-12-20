using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 将已选定的库存匹配路径物化为 Execution 可消费的动作序列。
/// 不选择来源、不重新求解库存，也不修改 World。
/// </summary>
internal static class ModelPlanBuilder
{
    public static ModelPlan Build(
        ModelFeasibilityPath path,
        ModelWorld model,
        World world)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(world);
        if (model.Route.Count != path.LastWorkbenchZone + 1)
            throw new ArgumentException("模型路线与规则路径不一致。", nameof(model));

        if (!ModelLiquidFlowAllocator.TryResolve(world, path.LastWorkbenchZone, path.Operations, out var liquidTransfers, out var scheduledOperations))
            throw new InvalidOperationException("当前液体资源无法满足规则路径。");

        var actions = new List<ModelAction>();
        for (var gateIndex = 0; gateIndex < model.Route.Count; gateIndex++)
        {
            var boundary = model.Route[gateIndex];
            var payload = new Dictionary<ModelJar, int>();
            foreach (var lineage in path.Jars.Where(jar => jar.IsHelper
                         ? jar.SourceZone <= boundary.FromZone && jar.OperationZone!.Value > boundary.FromZone
                         : jar.SourceZone <= boundary.FromZone))
            {
                var operated = lineage.OperationZone is { } operationZone &&
                    operationZone <= boundary.FromZone;
                var type = operated ? lineage.TargetType!.Value : lineage.SourceType;
                var key = new ModelJar(type, operated);
                payload[key] = payload.GetValueOrDefault(key) + 1;
            }

            var liquid = liquidTransfers.GetValueOrDefault(gateIndex);
            actions.Add(new GateAction(
                gateIndex,
                boundary.FromName,
                boundary.ToName,
                payload,
                liquid.Count > 0 ? liquid.Type : LiquidMark.Empty,
                liquid.Count));

            if (gateIndex == model.Route.Count - 1) continue;

            var workbenchZone = boundary.ToZone;
            var ordered = scheduledOperations.GetValueOrDefault(workbenchZone)
                ?? Array.Empty<ModelJarLineage>();

            foreach (var operation in ordered)
            {
                actions.Add(new WorkbenchAction(
                    workbenchZone,
                    workbenchZone == ModelState.Main ? "主工作台" : "从工作台",
                    operation.OperationKind!.Value,
                    new ModelJar(operation.SourceType, false),
                    new ModelJar(operation.TargetType!.Value, true),
                    operation.LiquidCost));
            }

            actions.Add(new PhaseAdvanceAction(
                (gateIndex * 2) + 1,
                (gateIndex * 2) + 2));
        }

        return new ModelPlan(actions, actions.Sum(action => action.Cost));
    }

}

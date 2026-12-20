using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 阶段条件评估器：把一个阶段的资源要求与当前 World 快照只读对照，
/// 产出「预测要求」与「实际可用」的偏差。它不修改世界、不推进游标、不裁决执行，
/// 因此结果只用于预测轨迹与实际轨迹的观察对照。
/// </summary>
internal static class ExecutionStageEvaluator
{
    public static StageCheckResult Evaluate(
        ModelStage stage,
        Func<int, Zone> zoneResolver,
        int? executionId,
        ExecutionResourceBindings resources)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(zoneResolver);
        ArgumentNullException.ThrowIfNull(resources);

        var problems = new List<string>();
        foreach (var requirement in stage.Requirements)
        {
            var zone = zoneResolver(requirement.Zone);
            if (requirement.JarType is not null)
            {
                var usable = zone.Jars.Count(jar =>
                    (jar.ExecutionId is null || jar.ExecutionId == executionId) &&
                    jar.Type == requirement.JarType &&
                    resources.IsOperated(jar) == requirement.Operated);
                if (usable < requirement.JarCount)
                {
                    problems.Add(
                        $"{zone.Name} 需要 {requirement.JarType}{(requirement.Operated ? "（已操作）" : "（未操作）")}" +
                        $"×{requirement.JarCount}，可用 {usable}");
                }
            }
            else
            {
                // 按液性分账：多液种资源区的 StoredLiquidType 返回 Empty，不能作为判断依据。
                var own = executionId is { } id ? zone.ReservedLiquidCountFor(id, requirement.LiquidType) : 0;
                var stored = zone.LiquidCount(requirement.LiquidType);
                var available = zone.AvailableLiquidCountFor(requirement.LiquidType) + own;
                if (stored < requirement.LiquidCount || available < requirement.LiquidCount)
                {
                    problems.Add(
                        $"{zone.Name} 需要 {requirement.LiquidType}×{requirement.LiquidCount}" +
                        $"（该液性总量 {stored}，可用 {available}）");
                }
            }
        }

        return new StageCheckResult(stage.Index, stage.Name, problems.Count == 0, problems);
    }
}

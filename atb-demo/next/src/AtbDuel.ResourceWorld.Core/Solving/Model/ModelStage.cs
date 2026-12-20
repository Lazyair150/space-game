using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 一个阶段对世界的一条要求：某区至少要有多少只某种 jar，或多少份某种散装液。
/// 只要求“动作开始前必须有的资源”，不要求整个区的完整标记，因此允许多余资源与替换单位。
/// </summary>
internal sealed record StageRequirement(
    int Zone,
    JarType? JarType,
    int JarCount,
    LiquidMark LiquidType,
    int LiquidCount,
    bool Operated = false);

/// <summary>
/// 订单实现过程中的一个阶段：第 <paramref name="Index"/> 个真实动作执行前，
/// 世界里必须达到的最小资源要求。阶段不占时间，也不是世界事件。
/// </summary>
internal sealed record ModelStage(int Index, string Name, IReadOnlyList<StageRequirement> Requirements);

/// <summary>阶段检查的只读结果；检查本身不改变世界、不结束执行。</summary>
internal sealed record StageCheckResult(
    int Index,
    string Name,
    bool Satisfied,
    IReadOnlyList<string> Problems);

/// <summary>从模型计划重放出每步动作的前置资源要求。</summary>
internal static class ModelStages
{
    public static IReadOnlyList<ModelStage> Build(ModelWorld world, IReadOnlyList<ModelAction> actions)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(actions);

        var stages = new List<ModelStage>();
        var state = world.Initial.Clone();
        var index = 0;

        foreach (var action in actions)
        {
            switch (action)
            {
                case PhaseAdvanceAction phase:
                    state.SetPhase(phase.ToPhase);
                    break;

                case GateAction gate:
                {
                    var boundary = world.Route[gate.GateIndex];
                    var requirements = new List<StageRequirement>();
                    foreach (var (jar, count) in gate.Jars
                                 .OrderBy(static pair => pair.Key.Type.TypeId.Value.ToString("D10"), StringComparer.Ordinal)
                                 .ThenBy(static pair => pair.Key.Type.Liquid)
                                 .ThenBy(static pair => pair.Key.Operated))
                    {
                        requirements.Add(new StageRequirement(
                            boundary.FromZone, jar.Type, count, LiquidMark.Empty, 0, jar.Operated));
                    }

                    if (gate.LiquidCount > 0)
                    {
                        requirements.Add(new StageRequirement(
                            boundary.FromZone, null, 0, gate.LiquidType, gate.LiquidCount));
                    }

                    stages.Add(new ModelStage(index++, gate.Describe(), requirements));
                    ModelStateTransitions.ApplyGate(state, boundary, gate.Jars, gate.LiquidType, gate.LiquidCount);
                    break;
                }

                case WorkbenchAction operation:
                {
                    var requirements = new List<StageRequirement>
                    {
                        new(operation.Zone, operation.Source.Type, 1, LiquidMark.Empty, 0, operation.Source.Operated),
                    };
                    if (operation.LiquidCost > 0)
                    {
                        requirements.Add(new StageRequirement(
                            operation.Zone, null, 0, state.LiquidTypeOf(operation.Zone), operation.LiquidCost));
                    }

                    stages.Add(new ModelStage(index++, operation.Describe(), requirements));
                    ModelStateTransitions.ApplyWorkbench(state, operation);
                    break;
                }
            }
        }

        return stages;
    }
}

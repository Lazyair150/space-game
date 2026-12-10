using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

/// <summary>
/// 交付验收的纯领域评估结果。它描述候选交付批次是否满足订单数量与完整 JarType 向量，
/// 不执行 World 写入，也不决定 Execution 的终态。
/// </summary>
internal sealed record ExecutionDeliveryAssessment(
    int ExpectedJarCount,
    int ActualJarCount,
    bool JarCountMatches,
    bool DemandVectorMatches,
    IReadOnlyDictionary<JarType, int> ActualCounts)
{
    public bool Accepted => JarCountMatches && DemandVectorMatches;
}

/// <summary>
/// 交付验收策略：只比较实际候选 Jar 与订单需求，不访问或修改 World。
/// 订单终态和物理交付提交仍由 Execution / World 负责。
/// </summary>
internal static class ExecutionDeliveryPolicy
{
    public static ExecutionDeliveryAssessment Assess(
        IReadOnlyList<Jar> delivered,
        OrderDemand order)
    {
        ArgumentNullException.ThrowIfNull(delivered);
        ArgumentNullException.ThrowIfNull(order);

        var actual = new Dictionary<JarType, int>();
        foreach (var jar in delivered)
        {
            actual[jar.Type] = actual.GetValueOrDefault(jar.Type) + 1;
        }

        var vectorMatches = actual.Count == order.Counts.Count &&
                            order.Counts.All(pair =>
                                actual.TryGetValue(pair.Key, out var count) && count == pair.Value);

        return new ExecutionDeliveryAssessment(
            order.TotalJars,
            delivered.Count,
            delivered.Count == order.TotalJars,
            vectorMatches,
            new ReadOnlyDictionary<JarType, int>(actual));
    }

    public static bool MatchesDemand(
        IReadOnlyList<Jar> delivered,
        IReadOnlyDictionary<JarType, int> demand)
    {
        ArgumentNullException.ThrowIfNull(delivered);
        ArgumentNullException.ThrowIfNull(demand);

        var actual = new Dictionary<JarType, int>();
        foreach (var jar in delivered)
        {
            actual[jar.Type] = actual.GetValueOrDefault(jar.Type) + 1;
        }

        return actual.Count == demand.Count &&
               demand.All(pair => actual.TryGetValue(pair.Key, out var count) && count == pair.Value);
    }
}

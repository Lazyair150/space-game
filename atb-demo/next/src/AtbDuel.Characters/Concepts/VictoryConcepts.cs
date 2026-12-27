namespace AtbDuel.Characters;

/// <summary>对局在回合结算节点如何判定胜负。</summary>
public enum VictoryCriterion
{
    /// <summary>标准淘汰规则：双方均存活则继续，双方全灭则平局，仅一方存活则该方获胜。</summary>
    Elimination = 0,

    /// <summary>首个伤亡规则：首先出现伤亡的一方判负；若本回合没有唯一的伤亡方则继续。</summary>
    FirstFall = 1,
}

/// <summary>
/// 规则策略概念：胜利条件。内核在
/// VictoryResolution 阶段查询已编译策略，而不是在结算流程中硬编码结果规则。
/// </summary>
public sealed class VictoryDefinition
{
    public VictoryDefinition(string id, VictoryCriterion criterion)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Victory criterion id is required.", nameof(id));
        if (!Enum.IsDefined(criterion))
            throw new ArgumentOutOfRangeException(nameof(criterion), $"Unknown victory criterion '{criterion}'.");

        Id = id;
        Criterion = criterion;
    }

    public string Id { get; }
    public VictoryCriterion Criterion { get; }

    public static VictoryDefinition Standard { get; } = new("elimination", VictoryCriterion.Elimination);

    public static VictoryDefinition FirstFall { get; } = new("first-fall", VictoryCriterion.FirstFall);
}

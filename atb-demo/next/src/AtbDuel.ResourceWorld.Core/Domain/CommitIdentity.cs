namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// World 实例的身份。World 被重新构造（例如 ApplyScenario 替换世界）时产生新值，
/// 不同 World 实例的 CommitId 因此不会被当成同一条提交序列。
/// </summary>
internal readonly record struct WorldIncarnationId(Guid Value)
{
    public static WorldIncarnationId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("N");
}

/// <summary>
/// 一个 World 实例内单调递增的提交编号。它只在提交真正成立时消耗；
/// 被拒绝的提交不分配编号，故障提交记录自己消耗的编号但不会成为成功提交。
/// </summary>
internal readonly record struct CommitId(long Value)
{
    public override string ToString() => Value.ToString();
}

/// <summary>
/// 一次提交的跨域身份：World 实例 + 提交编号 + 逻辑动作。
/// 同一个逻辑动作（例如一次 Lock、一次 Gate、一次 Deliver）可以对应多段资源修改，
/// 但本模型只把一个提交编号绑定到一个已完成的提交。
/// </summary>
internal readonly record struct CommitIdentity(
    WorldIncarnationId IncarnationId,
    CommitId CommitId,
    string LogicalActionId);

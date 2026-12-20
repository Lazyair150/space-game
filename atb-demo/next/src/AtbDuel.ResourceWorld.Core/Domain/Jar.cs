namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 一只罐子。类型可变：工作台操作在原地改属性，罐子本身不换对象。
/// <see cref="Id"/> 是这只罐子的稳定身份，构造后不变，且不随所在区、形状、液性或占用状态改变。
/// <see cref="ExecutionId"/> 只表示被哪次执行占用，不是身份、不做回放；执行结束清空。
/// </summary>
internal sealed class Jar
{
    /// <param name="type">初始类型；工作台操作会原地改写它。</param>
    /// <param name="id">
    /// 显式指定的稳定身份，用于跨会话恢复、重放或可复现测试；传 <see langword="null"/> 时由 Core 生成。
    /// 同一世界内身份必须唯一，重复放入会被 <see cref="World.TryAddJar"/> 拒绝。
    /// </param>
    public Jar(JarType type, JarId? id = null)
    {
        Type = type;
        Id = id ?? JarId.New();
    }

    /// <summary>稳定身份。不随类型改写、跨区转移、占用或释放而改变。</summary>
    public JarId Id { get; }

    public JarType Type { get; internal set; }

    public int? ExecutionId { get; internal set; }

    public bool IsOccupied => ExecutionId is not null;

    public override string ToString() => IsOccupied ? $"{Type}#{Id}#exec{ExecutionId}" : $"{Type}#{Id}";
}

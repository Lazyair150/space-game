namespace AtbDuel.Characters;

/// <summary>回合结束时如何重新排列存活单位。</summary>
public enum MovementMode
{
    /// <summary>可选规则：按前排优先的己方阵位顺序，将存活单位向敌方方向压紧。</summary>
    CompactFrontFirst = 0,

    /// <summary>标准规则：移除死亡单位，存活单位保留原有战场格；角色与格位保持解耦。</summary>
    HoldPositions = 1,
}

/// <summary>
/// 规则策略概念：回合结束移动。内核的 Compaction 阶段将行为委托给
/// 已编译策略；保持位置是合法的不移动状态，不代表规则缺失。
/// </summary>
public sealed class MovementDefinition
{
    public MovementDefinition(string id, MovementMode mode)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Movement id is required.", nameof(id));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), $"Unknown movement mode '{mode}'.");

        Id = id;
        Mode = mode;
    }

    public string Id { get; }
    public MovementMode Mode { get; }

    public static MovementDefinition CompactFrontFirst { get; } = new("compact-front-first", MovementMode.CompactFrontFirst);

    public static MovementDefinition HoldPositions { get; } = new("hold-positions", MovementMode.HoldPositions);

    public static MovementDefinition Standard { get; } = HoldPositions;
}

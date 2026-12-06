namespace JarSystem.V3.Core.Domain;

/// <summary>V3 内建 Jar 形状编号。游戏可把编号映射为自身语义，但 Core 不解释元素含义。</summary>
public enum JarShapeKind
{
    Circle = 1,
    Square = 2,
    Long = 3,
    Triangle = 4,
}

/// <summary>
/// Jar 形状身份。内部身份由 JarShapeKind 枚举值决定；Value 仅是兼容/展示名称。
/// 未知字符串仅为兼容性哨兵，不能进入 OrderLibrary 的四种内建形状模板。
/// </summary>
public readonly record struct ShapeId
{
    private readonly string? _unknownValue;

    public ShapeId(JarShapeKind kind)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的 Jar 形状编号。");
        Kind = kind;
        _unknownValue = null;
    }

    /// <summary>兼容旧调用方的名称构造；内建名称立即归一化为枚举编号。</summary>
    public ShapeId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("形状标识不能为空。", nameof(value));

        (Kind, _unknownValue) = value switch
        {
            "圆" => (JarShapeKind.Circle, null),
            "方" => (JarShapeKind.Square, null),
            "长" => (JarShapeKind.Long, null),
            "三角" => (JarShapeKind.Triangle, null),
            _ => ((JarShapeKind)0, value),
        };
    }

    /// <summary>真正参与类型身份比较的枚举编号；0 表示兼容层中的未知名称。</summary>
    public JarShapeKind Kind { get; }

    /// <summary>面向日志/UI 的兼容名称，不应作为规则分支或身份键。</summary>
    public string Value => Kind switch
    {
        JarShapeKind.Circle => "圆",
        JarShapeKind.Square => "方",
        JarShapeKind.Long => "长",
        JarShapeKind.Triangle => "三角",
        _ => _unknownValue ?? string.Empty,
    };

    public override string ToString() => Value;
}

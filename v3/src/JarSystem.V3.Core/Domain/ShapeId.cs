namespace JarSystem.V3.Core.Domain;

/// <summary>V3 内建 Jar 形状编号。元素等游戏语义由宿主映射，Core 只识别编号。</summary>
public enum JarShapeKind
{
    Circle = 1,
    Square = 2,
    Long = 3,
    Triangle = 4,
}

/// <summary>
/// Jar 形状身份。内建形状的身份只由 JarShapeKind 枚举编号决定；Value 仅用于展示与兼容旧调用。
/// </summary>
public readonly record struct ShapeId
{
    public ShapeId(JarShapeKind kind)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的 Jar 形状编号。");
        Kind = kind;
    }

    /// <summary>兼容旧调用方的名称构造；仅接受内建名称，并立即归一化为枚举编号。</summary>
    public ShapeId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("形状标识不能为空。", nameof(value));

        Kind = value switch
        {
            "圆" => JarShapeKind.Circle,
            "方" => JarShapeKind.Square,
            "长" => JarShapeKind.Long,
            "三角" => JarShapeKind.Triangle,
            _ => throw new ArgumentException($"未知的 Jar 形状名称：{value}。", nameof(value)),
        };
    }

    /// <summary>真正参与类型身份比较的枚举编号。</summary>
    public JarShapeKind Kind { get; }

    /// <summary>面向日志/UI 的名称投影，不应作为规则分支或身份键。</summary>
    public string Value => Kind switch
    {
        JarShapeKind.Circle => "圆",
        JarShapeKind.Square => "方",
        JarShapeKind.Long => "长",
        JarShapeKind.Triangle => "三角",
        _ => string.Empty,
    };

    public override string ToString() => Value;
}

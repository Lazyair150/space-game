namespace JarSystem.V3.Core.Domain;

/// <summary>
/// Jar 类型的稳定数值身份。内建枚举只提供兼容名称和默认编号；
/// 未知于内建枚举的正整数编号同样是合法身份。Value/ToString 仅用于展示。
/// </summary>
public readonly record struct ShapeId
{
    public ShapeId(JarShapeKind kind) : this((int)kind)
    {
    }

    /// <summary>创建任意正整数类型编号；编号不携带圆、方等形状语义。</summary>
    public ShapeId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id, "Jar 类型编号必须是正整数。");
        Id = id;
    }

    /// <summary>兼容旧名称和数值字符串；新代码应优先使用数值编号。</summary>
    public ShapeId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("类型标识不能为空。", nameof(value));

        Id = value switch
        {
            "圆" => (int)JarShapeKind.Circle,
            "方" => (int)JarShapeKind.Square,
            "长" => (int)JarShapeKind.Long,
            "三角" => (int)JarShapeKind.Triangle,
            _ when int.TryParse(value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var id) && id > 0 => id,
            _ => throw new ArgumentException($"未知的 Jar 类型标识：{value}。请使用正整数编号。", nameof(value)),
        };
    }

    /// <summary>参与身份比较、分组、排序和库存匹配的唯一数值键。</summary>
    public int Id { get; }

    /// <summary>旧 API 兼容投影；对于扩展编号会返回未命名枚举值，不应用于类型判定。</summary>
    [Obsolete("Use Id. Jar type identity is an open numeric identifier, not a closed shape enum.")]
    public JarShapeKind Kind => (JarShapeKind)Id;

    /// <summary>旧内建名称的展示投影；扩展编号以数字文本显示。</summary>
    public string Value => Id switch
    {
        (int)JarShapeKind.Circle => "圆",
        (int)JarShapeKind.Square => "方",
        (int)JarShapeKind.Long => "长",
        (int)JarShapeKind.Triangle => "三角",
        0 => string.Empty,
        _ => Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public override string ToString() => Value;
}

/// <summary>当前内建内容的兼容编号；扩展类型不需要修改此枚举。</summary>
public enum JarShapeKind
{
    Circle = 1,
    Square = 2,
    Long = 3,
    Triangle = 4,
}

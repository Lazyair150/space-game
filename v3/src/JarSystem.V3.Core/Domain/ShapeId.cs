namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 世界定义的形状标识。形状只做相等比较；具体集合由工作台实例给出，
/// 类型系统不写死“共有几种”。
/// </summary>
public readonly record struct ShapeId
{
    public ShapeId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("形状标识不能为空。", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}

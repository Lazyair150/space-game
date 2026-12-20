namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// Jar 类型编号。它标识一种 Jar 内容类型，不暗示外观形状；正整数编号开放扩展。
/// 液体状态由 JarType 单独承载，因此 TypeId 本身不区分空罐、阴液罐和阳液罐。
/// </summary>
internal readonly record struct JarTypeId
{
    public JarTypeId(int value)
    {
        if (value <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "Jar 类型编号必须是正整数。");
        Value = value;
    }

    public int Value { get; }

    public static implicit operator JarTypeId(ShapeId legacy) =>
        legacy.Id == 0 ? default : new JarTypeId(legacy.Id);

    public static implicit operator ShapeId(JarTypeId typeId) =>
        typeId.Value == 0 ? default : new ShapeId(typeId.Value);

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

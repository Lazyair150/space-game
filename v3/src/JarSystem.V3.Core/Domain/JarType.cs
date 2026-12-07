namespace JarSystem.V3.Core.Domain;

/// <summary>
/// Jar 的完整类型状态：开放的类型编号 + 液体状态。
/// TypeId 是计算身份；Shape 仅作为旧 API 兼容投影，不承载形状语义。
/// </summary>
public readonly record struct JarType
{
    public JarType(JarTypeId typeId, LiquidMark liquid)
    {
        TypeId = typeId;
        Liquid = liquid;
    }

    /// <summary>兼容旧调用点；新代码应使用 TypeId。</summary>
    public JarType(ShapeId shape, LiquidMark liquid)
        : this((JarTypeId)shape, liquid)
    {
    }

    /// <summary>开放的 Jar 类型身份编号。</summary>
    public JarTypeId TypeId { get; }

    /// <summary>旧 ShapeId 命名的兼容投影，不用于领域语义判断。</summary>
    public ShapeId Shape => (ShapeId)TypeId;

    public LiquidMark Liquid { get; init; }

    public bool IsEmpty => Liquid == LiquidMark.Empty;

    public bool HasLiquid => Liquid != LiquidMark.Empty;

    public void Deconstruct(out ShapeId shape, out LiquidMark liquid)
    {
        shape = Shape;
        liquid = Liquid;
    }

    public override string ToString() => $"{TypeId}/{Liquid}";
}

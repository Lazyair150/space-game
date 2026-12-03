namespace JarSystem.V3.Core.Domain;

/// <summary>罐子的类型：形状 + 液性。液性为 Empty 时表示空罐。</summary>
public readonly record struct JarType(ShapeId Shape, LiquidMark Liquid)
{
    public bool IsEmpty => Liquid == LiquidMark.Empty;

    public bool HasLiquid => Liquid != LiquidMark.Empty;

    public override string ToString() => $"{Shape}/{Liquid}";
}

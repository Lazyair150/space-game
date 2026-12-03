using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Tests;

internal static class TestData
{
    public static ShapeId Shape(string value) => new(value);

    public static Workbench MainWorkbench(
        int jarCapacity = 7,
        int liquidCapacity = 7,
        LiquidMark storedLiquidType = LiquidMark.Yang,
        int storedLiquidCount = 2) =>
        new(
            jarCapacity,
            liquidCapacity,
            new[] { Shape("圆"), Shape("方") },
            new[] { Shape("三角") },
            new[] { storedLiquidType },
            storedLiquidType,
            storedLiquidCount);

    public static Workbench Secondary(
        int jarCapacity = 7,
        int liquidCapacity = 7,
        LiquidMark storedLiquidType = LiquidMark.Yang,
        int storedLiquidCount = 0) =>
        new(
            jarCapacity,
            liquidCapacity,
            new[] { Shape("长") },
            new[] { Shape("三角") },
            new[] { storedLiquidType },
            storedLiquidType,
            storedLiquidCount);

    public static Jar Jar(string shape, LiquidMark liquid = LiquidMark.Empty) =>
        new(new JarType(Shape(shape), liquid));
}

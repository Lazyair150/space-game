using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Tests;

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

    /// <summary>驱动一条宿主登记所在的边界，处理队首一次（ADR-0016 H4）。</summary>
    public static MovementResult? ProcessHostMovement(World world, Zone source, Zone target)
    {
        if (!world.TryResolveMovementBoundary(source, target, out var boundary))
        {
            throw new InvalidOperationException("测试指定的两区不构成有向边界。");
        }

        return world.ProcessMovementChannelHead(boundary);
    }

    /// <summary>
    /// 推进一次执行动作；若执行停在已登记的放闸上（ADR-0016 H3），先让世界处理它自己的登记，
    /// 再取回结果——等价于调度器一轮里「执行登记 → 世界处理队首 → 执行取回」的三步。
    /// 队首不是自己的登记时不插队，执行继续等待并返回 false。
    /// </summary>
    public static bool StepThroughGate(World world, Execution execution)
    {
        var advanced = execution.Step();
        if (advanced || execution.State != ExecutionState.Gate ||
            execution.PendingGateBoundary is not { } boundary)
        {
            return advanced;
        }

        var channel = world.MovementChannelFor(boundary);
        if (channel.Head is { } head && head.RegistrationId == execution.PendingGateRegistrationId)
        {
            world.ProcessMovementChannelHead(boundary);
        }

        return execution.Step();
    }
}

using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace FpsWorld;

/// <summary>
/// Host-owned skill content definition. Ordered demand lines classify the skill
/// through V3's generic OrderLibrary rules; they are not a runtime OrderId.
/// </summary>
internal sealed record SkillDefinition(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<OrderDemandLine> DemandLines,
    OrderType OrderType,
    int Radius,
    int Width,
    int Length,
    int Damage,
    int DurationTicks,
    bool InitiallyUnlocked)
{
    public OrderProfile Profile => OrderLibrary.Classify(DemandLines);

    public string OutputShape => Profile.Shape.Value;

    public OrderDemand ToOrderDemand()
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var line in DemandLines)
        {
            var type = new JarType(line.Shape, line.Liquid);
            counts[type] = counts.GetValueOrDefault(type) + line.Count;
        }

        return new OrderDemand(OrderType, counts);
    }
}

/// <summary>
/// Stable content catalog for currently playable skills. The catalog owns
/// SkillId and effect data; V3 owns each fresh OrderDemand and Execution.
/// </summary>
internal static class SkillCatalog
{
    private static OrderDemandLine Line(string shape, LiquidMark liquid, int count) =>
        new(new ShapeId(shape), liquid, count);

    private static readonly IReadOnlyList<SkillDefinition> Definitions =
        Array.AsReadOnly(new[]
        {
            new SkillDefinition(
                "pulse",
                "脉冲爆发",
                "火属性产出的圆形空 Jar 经主功法转为方形；交付后形成范围脉冲。",
                Array.AsReadOnly(new[] { Line("方", LiquidMark.Empty, 1) }),
                OrderType.A,
                Radius: 170,
                Width: 0,
                Length: 0,
                Damage: 72,
                DurationTicks: 30,
                InitiallyUnlocked: true),
            new SkillDefinition(
                "beam",
                "定向光束",
                "火属性产出的圆形空 Jar 经 Main / Secondary 功法路线转为长形；交付后形成定向覆盖带。",
                Array.AsReadOnly(new[] { Line("长", LiquidMark.Empty, 1) }),
                OrderType.B,
                Radius: 0,
                Width: 58,
                Length: 760,
                Damage: 105,
                DurationTicks: 20,
                InitiallyUnlocked: false),
        });

    public static IReadOnlyList<SkillDefinition> StartingSkills => Definitions;
}

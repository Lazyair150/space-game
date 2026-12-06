using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace FpsWorld;

/// <summary>
/// Host-owned skill content definition. It describes a demand and its effect
/// projection; it is not a V3 OrderId or Execution identity.
/// </summary>
internal sealed record SkillDefinition(
    string Id,
    string Name,
    string Description,
    string OutputShape,
    OrderType OrderType,
    int Radius,
    int Width,
    int Length,
    int Damage,
    int DurationTicks,
    bool InitiallyUnlocked)
{
    public OrderDemand ToOrderDemand() =>
        new(
            OrderType,
            new Dictionary<JarType, int>
            {
                [new JarType(new ShapeId(OutputShape), LiquidMark.Empty)] = 1,
            });
}

/// <summary>
/// Stable content catalog for the currently playable skills. V3 still owns
/// each OrderDemand execution; this catalog owns game identity and effect data.
/// </summary>
internal static class SkillCatalog
{
    private static readonly IReadOnlyList<SkillDefinition> Definitions =
        Array.AsReadOnly(new[]
        {
            new SkillDefinition(
                "pulse",
                "脉冲爆发",
                "火属性产出的圆形空 Jar 经主功法转为方形；交付后形成范围脉冲。",
                "方",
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
                "长",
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

using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace FpsWorld;

internal sealed record ResourceGenerationResult(
    IReadOnlyList<string> Parts,
    string? JarElement,
    string? JarShape);

/// <summary>
/// Applies character-owned periodic resource generation through the V3 Runtime API.
/// It contains no inventory state; the V3 World remains the stock authority.
/// </summary>
internal static class CharacterResourceGenerator
{
    internal const int LiquidSlotPeriodTicks = 20;
    internal const int ElementJarPeriodTicks = 20;
    private const int ResourceTypeStockLimit = 6;

    public static ResourceGenerationResult Generate(
        V3WorldSession session,
        int tick,
        ElementKind innateElement,
        V3Liquid activeLiquid)
    {
        var parts = new List<string>();
        string? jarElement = null;
        string? jarShape = null;
        var resource = session.CaptureSnapshot().Zones.Single(zone => zone.Zone == V3Zone.Resource);
        var stocks = resource.LiquidStocks ?? [];
        var activeStock = stocks.Where(stock => stock.Type == activeLiquid).Sum(stock => stock.Count);

        if (tick % LiquidSlotPeriodTicks == 0 &&
            stocks.Where(stock => stock.Count > 0).All(stock => stock.Type == activeLiquid) &&
            activeStock < ResourceTypeStockLimit &&
            session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), activeLiquid, 1).Accepted)
            parts.Add(activeLiquid == V3Liquid.Yin ? "1 份阴液" : "1 份阳液");

        if (tick % ElementJarPeriodTicks == 0 && resource.Jars.Count < ResourceTypeStockLimit)
        {
            var shape = ElementJarMapping.ShapeFor(innateElement);
            if (session.AddJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                new V3JarType(shape, V3Liquid.Empty),
                out _).Accepted)
            {
                jarElement = ElementJarMapping.DisplayName(innateElement);
                jarShape = shape;
                parts.Add($"1 个{jarElement}元素 Jar（{shape}形）");
            }
        }

        return new ResourceGenerationResult(parts, jarElement, jarShape);
    }
}

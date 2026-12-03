using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

/// <summary>
/// 只读的世界不变式检查。对应 Petri 网的 place invariant：不搬动、不修复，
/// 只报告“某个事实被破坏”。调用方决定是否中止。
/// </summary>
public static class WorldInvariants
{
    public static IReadOnlyList<string> Check(World world)
    {
        var problems = new List<string>();
        var owners = new Dictionary<Jar, Zone>(ReferenceEqualityComparer.Instance);

        foreach (var zone in new[] { world.Resource, world.Main, world.Secondary, world.Order })
        {
            if (zone.Jars.Count > zone.JarCapacity)
            {
                problems.Add($"{zone.Name} 的 jar 数 {zone.Jars.Count} 超过容量 {zone.JarCapacity}");
            }

            if (zone.StoredLiquidCount < 0)
            {
                problems.Add($"{zone.Name} 的散装液数量为负：{zone.StoredLiquidCount}");
            }

            if (zone.LiquidCapacity >= 0 && zone.StoredLiquidCount > zone.LiquidCapacity)
            {
                problems.Add($"{zone.Name} 的散装液 {zone.StoredLiquidCount} 超过容量 {zone.LiquidCapacity}");
            }

            if (zone.ReservedLiquidCount < 0 || zone.ReservedLiquidCount > zone.StoredLiquidCount)
            {
                problems.Add(
                    $"{zone.Name} 的预留液 {zone.ReservedLiquidCount} 不在 0..{zone.StoredLiquidCount} 内");
            }

            foreach (var jar in zone.Jars)
            {
                if (owners.TryGetValue(jar, out var first))
                {
                    problems.Add($"jar {jar.Type} 同时在 {first.Name} 与 {zone.Name}");
                }
                else
                {
                    owners[jar] = zone;
                }
            }
        }

        return problems;
    }
}

using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>Pure structural and content-aware validation for one skill order instance.</summary>
internal static class PreparationSkillOrderValidator
{
    internal static bool TryNormalize(ShapeCatalog shapes, SkillOrderInstance order, out SkillOrderInstance normalized)
    {
        normalized = order;
        if (string.IsNullOrWhiteSpace(order.Id)
            || order.Requirements is null
            || order.Requirements.Count == 0
            || order.Requirements.Count > PreparationSession.MaxOrderRequirements)
        {
            return false;
        }

        var seen = new HashSet<(ShapeId Shape, LiquidKind Liquid)>();
        var normalizedRequirements = new List<OrderRequirement>(order.Requirements.Count);
        long totalJars = 0;
        foreach (var requirement in order.Requirements)
        {
            if (requirement is null
                || requirement.Count <= 0
                || !shapes.Contains(requirement.Shape)
                || !LiquidSemantics.IsValidJarLiquid(requirement.Liquid)
                || !seen.Add((requirement.Shape, requirement.Liquid)))
            {
                return false;
            }

            totalJars += requirement.Count;
            normalizedRequirements.Add(requirement);
        }

        if (totalJars > PreparationSession.MaxOrderTotalJars)
        {
            return false;
        }

        normalized = new SkillOrderInstance(order.Id, Array.AsReadOnly(normalizedRequirements.ToArray()), order.Enabled);
        return true;
    }
}

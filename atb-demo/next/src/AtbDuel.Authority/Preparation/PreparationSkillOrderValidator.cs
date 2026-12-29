using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>Pure structural and content-aware validation for one skill order instance.</summary>
internal static class PreparationSkillOrderValidator
{
    internal static PreparationRejectCode Normalize(
        ShapeCatalog shapes,
        SkillOrderInstance order,
        out SkillOrderInstance normalized)
    {
        normalized = order;
        if (string.IsNullOrWhiteSpace(order.Id)
            || order.Requirements is null
            || order.Requirements.Count == 0
            || order.Requirements.Count > PreparationSession.MaxOrderRequirements)
        {
            return PreparationRejectCode.InvalidLoadout;
        }

        var seen = new HashSet<(ShapeId Shape, LiquidKind Liquid)>();
        var normalizedRequirements = new List<OrderRequirement>(order.Requirements.Count);
        long totalJars = 0;
        foreach (var requirement in order.Requirements)
        {
            if (requirement is null
                || requirement.Count <= 0
                || !shapes.Contains(requirement.Shape)
                || !LiquidSemantics.IsValidJarLiquid(requirement.Liquid))
            {
                return PreparationRejectCode.InvalidLoadout;
            }

            // 同一订单内「形状 + 液性」是资源需求的身份，重复组合没有语义，
            // 必须给出明确拒绝码，而不是笼统的整备结构无效。
            if (!seen.Add((requirement.Shape, requirement.Liquid)))
            {
                return PreparationRejectCode.DuplicateOrderRequirement;
            }

            totalJars += requirement.Count;
            normalizedRequirements.Add(requirement);
        }

        if (totalJars > PreparationSession.MaxOrderTotalJars)
        {
            return PreparationRejectCode.InvalidLoadout;
        }

        normalized = new SkillOrderInstance(order.Id, Array.AsReadOnly(normalizedRequirements.ToArray()), order.Enabled);
        return PreparationRejectCode.None;
    }
}

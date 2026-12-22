using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AtbDuel.Characters;

/// <summary>One producer/workbench structural combination candidate.</summary>
public sealed record ModuleCombinationEntry(
    string ProducerId,
    string WorkbenchId,
    bool Compatible,
    string? Reason);

public sealed record ModuleCombinationSummary(
    int TotalCombinations,
    int FeasibleCombinations,
    IReadOnlyList<ModuleCombinationEntry> Pairs,
    IReadOnlyList<string> InfeasibleSamples);

public sealed record RoleBalanceEntry(
    string RoleId,
    string Name,
    int MaxHp,
    int BaseTick,
    string Shape,
    string Liquid,
    int ResourceZoneInitialCapacity,
    IReadOnlyList<string> WeaponCategories);

public sealed record OrderBalanceEntry(
    string DefinitionId,
    string Type,
    int Difficulty,
    bool Rated,
    int RequirementCount,
    int TotalJars,
    int DistinctShapes,
    IReadOnlyList<string> Liquids);

public sealed record DifficultyGrade(int Difficulty, IReadOnlyList<string> OrderIds);

/// <summary>
/// Deterministic balance/enumeration report over a content pack v2. It only tabulates and
/// enumerates declared content metadata; it defines no reward formula or strategy rule
/// (Q5 numbers/reward mapping remain pending DG5) and never touches the kernel.
/// </summary>
public sealed record ContentBalanceReport(
    string ContentVersion,
    string PackId,
    string Version,
    string ContentHash,
    int ShapeCount,
    int RoleCount,
    int ProducerCount,
    int WorkbenchCount,
    int OrderCount,
    int WeaponCategoryCount,
    int WeaponCount,
    int SkillCount,
    IReadOnlyList<RoleBalanceEntry> Roles,
    IReadOnlyList<OrderBalanceEntry> Orders,
    ModuleCombinationSummary Combinations,
    IReadOnlyList<DifficultyGrade> DifficultyGrades,
    int UnratedOrderCount,
    IReadOnlyList<ContentError> Warnings,
    string RewardMapping)
{
    public string ReportDigest => ContentBalanceAnalyzer.ComputeReportDigest(this);
}

public static class ContentBalanceAnalyzer
{
    public const string PendingRewardMapping = "unmapped (Q5/DG5 pending)";

    public static ContentBalanceReport Analyze(ContentPackV2 document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var pack = document.Pack;
        var roles = pack.Roles
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .Select(r => new RoleBalanceEntry(
                r.Id,
                r.Name,
                r.MaxHp,
                r.BaseTick,
                r.Shape.Value,
                r.Liquid.ToString(),
                r.ResourceZoneInitialCapacity,
                r.WeaponCategories.ToArray()))
            .ToArray();

        var producers = DistinctProducers(pack);
        var workbenches = DistinctWorkbenches(pack);
        var orders = DistinctOrders(pack)
            .OrderBy(o => o.DefinitionId, StringComparer.Ordinal)
            .Select(o => new OrderBalanceEntry(
                o.DefinitionId,
                o.Type.ToString(),
                o.Difficulty,
                o.Difficulty > 0,
                o.Requirements.Count,
                o.Requirements.Sum(r => r.Count),
                o.Requirements.Select(r => r.Shape.Value).Distinct(StringComparer.Ordinal).Count(),
                o.Requirements.Select(r => r.Liquid.ToString()).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray()))
            .ToArray();

        var combinations = EnumerateCombinations(producers, workbenches);
        var grades = orders
            .Where(o => o.Rated)
            .GroupBy(o => o.Difficulty)
            .OrderBy(g => g.Key)
            .Select(g => new DifficultyGrade(
                g.Key,
                g.Select(o => o.DefinitionId).OrderBy(id => id, StringComparer.Ordinal).ToArray()))
            .ToArray();
        var unrated = orders.Count(o => !o.Rated);

        var warnings = new List<ContentError>();
        foreach (var order in orders.Where(o => !o.Rated))
        {
            warnings.Add(new ContentError(
                "balance.order.unrated",
                $"orders[{order.DefinitionId}]",
                "Order has no difficulty metadata (0); it is reported as unrated."));
        }

        if (combinations.TotalCombinations > 0 && combinations.FeasibleCombinations == 0)
        {
            warnings.Add(new ContentError(
                "balance.combinations.none",
                "combinations",
                "No producer/workbench combination is structurally compatible."));
        }

        return new ContentBalanceReport(
            document.ContentVersion,
            document.PackId,
            document.Version,
            ContentPackV2Codec.ComputeHash(document),
            document.Shapes.Shapes.Count,
            roles.Length,
            producers.Count,
            workbenches.Count,
            orders.Length,
            pack.WeaponCategories.Count,
            pack.Weapons.Count,
            pack.Skills.Count,
            roles,
            orders,
            combinations,
            grades,
            unrated,
            warnings,
            PendingRewardMapping);
    }

    public static IReadOnlyList<ProducerModuleDefinition> DistinctProducers(CharacterContentPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (pack.ProducerLibrary is { Count: > 0 })
        {
            return pack.ProducerLibrary
                .Where(producer => producer is not null)
                .GroupBy(producer => producer.DefinitionId, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(producer => producer.DefinitionId, StringComparer.Ordinal)
                .ToArray();
        }

        return (pack.Roles ?? [])
            .Select(role => role?.World?.Producer)
            .Where(producer => producer is not null)
            .Select(producer => producer!)
            .GroupBy(producer => producer.DefinitionId, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(producer => producer.DefinitionId, StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<WorkbenchModuleDefinition> DistinctWorkbenches(CharacterContentPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return (pack.Roles ?? [])
            .Select(role => role?.World?.Workbench)
            .Where(workbench => workbench is not null)
            .Select(workbench => workbench!)
            .GroupBy(workbench => workbench.DefinitionId, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(workbench => workbench.DefinitionId, StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<OrderModuleDefinition> DistinctOrders(CharacterContentPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return (pack.Roles ?? [])
            .Select(role => role?.World?.Order)
            .Where(order => order is not null)
            .Select(order => order!)
            .GroupBy(order => order.DefinitionId, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(order => order.DefinitionId, StringComparer.Ordinal)
            .ToArray();
    }

    public static ModuleCombinationSummary EnumerateCombinations(
        IReadOnlyList<ProducerModuleDefinition> producers,
        IReadOnlyList<WorkbenchModuleDefinition> workbenches)
    {
        ArgumentNullException.ThrowIfNull(producers);
        ArgumentNullException.ThrowIfNull(workbenches);
        var pairs = new List<ModuleCombinationEntry>();
        foreach (var producer in producers.OrderBy(p => p.DefinitionId, StringComparer.Ordinal))
        {
            foreach (var workbench in workbenches.OrderBy(w => w.DefinitionId, StringComparer.Ordinal))
            {
                var (compatible, reason) = CheckCompatibility(producer, workbench);
                pairs.Add(new ModuleCombinationEntry(producer.DefinitionId, workbench.DefinitionId, compatible, reason));
            }
        }

        var feasible = pairs.Count(p => p.Compatible);
        var samples = pairs
            .Where(p => !p.Compatible)
            .Take(6)
            .Select(p => $"{p.ProducerId}->{p.WorkbenchId}:{p.Reason}")
            .ToArray();
        return new ModuleCombinationSummary(pairs.Count, feasible, pairs, samples);
    }

    public static (bool Compatible, string? Reason) CheckCompatibility(
        ProducerModuleDefinition producer,
        WorkbenchModuleDefinition workbench)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(workbench);
        if (producer.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.EmptyJar)
        {
            if (producer.Shape is not ShapeId shape)
            {
                return (false, "producer.shape.missing");
            }

            if (!workbench.MainShapes.Contains(shape) && !workbench.ExtraShapes.Contains(shape))
            {
                return (false, "producer.shape.notAccepted");
            }
        }

        // An empty jar carries no liquid yet, so liquid acceptance does not gate its production.
        if (producer.OutputKind != ProducerOutputKind.EmptyJar && !workbench.AcceptedLiquids.Contains(producer.Liquid))
        {
            return (false, "producer.liquid.notAccepted");
        }

        return (true, null);
    }

    /// <summary>Stable digest of the report's observable fields (no wall clock/culture).</summary>
    public static string ComputeReportDigest(ContentBalanceReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder();
        Append(builder, report.ContentVersion);
        Append(builder, report.PackId);
        Append(builder, report.Version);
        Append(builder, report.ContentHash);
        Append(builder, report.ShapeCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.RoleCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.ProducerCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.WorkbenchCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.OrderCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.WeaponCategoryCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.WeaponCount.ToString(CultureInfo.InvariantCulture));
        Append(builder, report.SkillCount.ToString(CultureInfo.InvariantCulture));
        foreach (var role in report.Roles)
        {
            Append(builder, role.RoleId);
            Append(builder, role.Name);
            Append(builder, role.MaxHp.ToString(CultureInfo.InvariantCulture));
            Append(builder, role.BaseTick.ToString(CultureInfo.InvariantCulture));
            Append(builder, role.Shape);
            Append(builder, role.Liquid);
            Append(builder, role.ResourceZoneInitialCapacity.ToString(CultureInfo.InvariantCulture));
            foreach (var category in role.WeaponCategories)
            {
                Append(builder, category);
            }
        }

        foreach (var order in report.Orders)
        {
            Append(builder, order.DefinitionId);
            Append(builder, order.Type);
            Append(builder, order.Difficulty.ToString(CultureInfo.InvariantCulture));
            Append(builder, order.Rated ? "1" : "0");
            Append(builder, order.RequirementCount.ToString(CultureInfo.InvariantCulture));
            Append(builder, order.TotalJars.ToString(CultureInfo.InvariantCulture));
            Append(builder, order.DistinctShapes.ToString(CultureInfo.InvariantCulture));
            foreach (var liquid in order.Liquids)
            {
                Append(builder, liquid);
            }
        }

        foreach (var pair in report.Combinations.Pairs)
        {
            Append(builder, pair.ProducerId);
            Append(builder, pair.WorkbenchId);
            Append(builder, pair.Compatible ? "1" : "0");
            Append(builder, pair.Reason ?? "-");
        }

        foreach (var grade in report.DifficultyGrades)
        {
            Append(builder, grade.Difficulty.ToString(CultureInfo.InvariantCulture));
            foreach (var id in grade.OrderIds)
            {
                Append(builder, id);
            }
        }

        Append(builder, report.UnratedOrderCount.ToString(CultureInfo.InvariantCulture));
        foreach (var warning in report.Warnings)
        {
            Append(builder, warning.Code);
            Append(builder, warning.Path);
        }

        Append(builder, report.RewardMapping);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void Append(StringBuilder builder, string value)
    {
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('\n');
    }
}

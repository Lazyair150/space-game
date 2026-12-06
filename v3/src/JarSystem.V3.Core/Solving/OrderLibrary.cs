using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

/// <summary>订单等级：由需求总件数派生，只用于索引和展示。</summary>
public enum OrderTier
{
    Low,
    Mid,
    High,
}

/// <summary>订单总体类型：中性 / 阳性 / 阴性。由充液情况派生。</summary>
public enum OrderPolarity
{
    Neutral,
    Positive,
    Negative,
}

/// <summary>订单模板中的一条需求。同一模板内 (Shape, Liquid) 不得重复。</summary>
public sealed record OrderDemandLine(ShapeId Shape, LiquidMark Liquid, int Count);

/// <summary>从需求多重集重算出的五个派生标识。</summary>
public sealed record OrderProfile(
    int Total,
    OrderTier Tier,
    ShapeId Shape,
    LiquidMark Liquid,
    OrderPolarity Polarity);

/// <summary>
/// 订单需求模板。Demand 是唯一事实源；Total / Tier / Shape / Liquid / Polarity
/// 必须能由 Demand 重算，入库时由 <see cref="OrderLibrary.Validate"/> 校验。
/// </summary>
public sealed record OrderTemplate(
    string Id,
    IReadOnlyList<OrderDemandLine> Demand,
    int Total,
    OrderTier Tier,
    ShapeId Shape,
    LiquidMark Liquid,
    OrderPolarity Polarity,
    IReadOnlyList<string> Tags,
    string Intent)
{
    /// <summary>展示名，例如“高级 · 方 · 阳”。</summary>
    public string Name => $"{OrderLibrary.TierName(Tier)} · {Shape.Value} · {OrderLibrary.LiquidName(Liquid)}";

    /// <summary>把模板需求转成运行期订单；只保留需求，不带等级/形状标签。</summary>
    public OrderDemand ToDemand(OrderType type)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var line in Demand)
        {
            var key = new JarType(line.Shape, line.Liquid);
            counts[key] = counts.GetValueOrDefault(key) + line.Count;
        }

        return new OrderDemand(type, counts);
    }
}

/// <summary>
/// 订单模板库：分类算法、入库校验和内置示例。订单模板只是配置，
/// 不参与路线分配，也不修改世界状态。
/// </summary>
public static class OrderLibrary
{
    private static readonly JarShapeKind[] ShapeOrder =
    [
        JarShapeKind.Circle,
        JarShapeKind.Square,
        JarShapeKind.Long,
        JarShapeKind.Triangle,
    ];

    private static readonly HashSet<JarShapeKind> AllowedShapes = new(ShapeOrder);

    private static readonly IReadOnlyList<OrderTemplate> TemplatePresets = BuildTemplates();

    /// <summary>四枚举形状名。返回只读快照，调用方不能影响分类器。</summary>
    public static IReadOnlyList<string> ShapeNames { get; } =
        Array.AsReadOnly(ShapeOrder.Select(kind => new ShapeId(kind).Value).ToArray());

    /// <summary>九张内置示例模板：低/中/高 × 中性/阳性/阴性各一张。</summary>
    public static IReadOnlyList<OrderTemplate> Templates => TemplatePresets;

    /// <summary>形状是否属于当前约定的四枚举。</summary>
    public static bool IsKnownShape(ShapeId shape) => AllowedShapes.Contains(shape.Kind);

    /// <summary>总件数 1–3 低级、4–6 中级、7–9 高级；越界抛异常。</summary>
    public static OrderTier TierFor(int total) => total switch
    {
        >= 1 and <= 3 => OrderTier.Low,
        >= 4 and <= 6 => OrderTier.Mid,
        >= 7 and <= 9 => OrderTier.High,
        _ => throw new ArgumentOutOfRangeException(nameof(total), total, "订单总件数必须在 1–9 之间。"),
    };

    public static string TierName(OrderTier tier) => tier switch
    {
        OrderTier.Low => "低级",
        OrderTier.Mid => "中级",
        OrderTier.High => "高级",
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    public static string LiquidName(LiquidMark liquid) => liquid switch
    {
        LiquidMark.Empty => "空",
        LiquidMark.Yin => "阴",
        LiquidMark.Yang => "阳",
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    public static string PolarityName(OrderPolarity polarity) => polarity switch
    {
        OrderPolarity.Neutral => "中性",
        OrderPolarity.Positive => "阳性",
        OrderPolarity.Negative => "阴性",
        _ => throw new ArgumentOutOfRangeException(nameof(polarity)),
    };

    /// <summary>
    /// 由需求创建模板：五个派生字段全部重算，不接受调用方手写。
    /// </summary>
    public static OrderTemplate Create(
        string id,
        IEnumerable<OrderDemandLine> demand,
        IEnumerable<string>? tags = null,
        string intent = "")
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("订单模板 id 不能为空。", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(demand);
        // 只枚举一次：调用方可能传入一次性序列，分类与保存必须基于同一份需求。
        var lines = demand.ToArray();
        var profile = Classify(lines);
        var tagList = tags?.ToArray() ?? [];

        return new OrderTemplate(
            id,
            Array.AsReadOnly(lines),
            profile.Total,
            profile.Tier,
            profile.Shape,
            profile.Liquid,
            profile.Polarity,
            Array.AsReadOnly(tagList),
            intent ?? "");
    }

    /// <summary>重算订单的五个派生标识；结构非法时抛 <see cref="ArgumentException"/>。</summary>
    public static OrderProfile Classify(IEnumerable<OrderDemandLine> demand)
    {
        if (!TryClassify(demand, out var profile, out var error))
        {
            throw new ArgumentException(error, nameof(demand));
        }

        return profile;
    }

    /// <summary>返回第一处入库校验错误；空列表表示模板可入库。</summary>
    public static IReadOnlyList<string> Validate(OrderTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        if (string.IsNullOrWhiteSpace(template.Id))
        {
            return ["订单模板 id 不能为空。"];
        }

        if (!TryClassify(template.Demand, out var profile, out var error))
        {
            return [error];
        }

        var errors = new List<string>();
        if (!IsKnownShape(template.Shape))
        {
            errors.Add($"声明形状 {template.Shape.Value ?? "<空>"} 不在四枚举内。");
        }

        if (template.Total != profile.Total)
        {
            errors.Add($"声明 total={template.Total}，重算为 {profile.Total}。");
        }

        if (template.Tier != profile.Tier)
        {
            errors.Add($"声明 tier={TierName(template.Tier)}，重算为 {TierName(profile.Tier)}。");
        }

        if (template.Liquid != profile.Liquid)
        {
            errors.Add($"声明 liquid={LiquidName(template.Liquid)}，重算为 {LiquidName(profile.Liquid)}。");
        }

        if (template.Polarity != profile.Polarity)
        {
            errors.Add($"声明 polarity={PolarityName(template.Polarity)}，重算为 {PolarityName(profile.Polarity)}。");
        }

        if (template.Shape != profile.Shape)
        {
            errors.Add($"声明 shape={template.Shape.Value ?? "<空>"}，重算为 {profile.Shape.Value}。");
        }

        return Array.AsReadOnly(errors.ToArray());
    }

    /// <summary>入库：校验并原样返回模板；任一声明与重算不一致即拒绝。</summary>
    public static OrderTemplate Ingest(OrderTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var errors = Validate(template);
        if (errors.Count > 0)
        {
            throw new ArgumentException($"订单模板 {template.Id} 无法入库：{string.Join("；", errors)}", nameof(template));
        }

        return template;
    }

    private static bool TryClassify(
        IEnumerable<OrderDemandLine> demand,
        [NotNullWhen(true)] out OrderProfile? profile,
        out string error)
    {
        profile = null;
        error = "";

        if (demand is null)
        {
            error = "订单需求不能为空。";
            return false;
        }

        var lines = demand.ToArray();
        if (lines.Length == 0)
        {
            error = "订单至少需要一条需求。";
            return false;
        }

        var seen = new HashSet<JarType>();
        var total = 0;
        var hasYin = false;
        var hasYang = false;

        foreach (var line in lines)
        {
            if (!IsKnownShape(line.Shape))
            {
                error = $"形状 {line.Shape.Value ?? "<空>"} 不在四枚举内。";
                return false;
            }

            if (line.Count <= 0)
            {
                error = $"需求 {line.Shape}/{line.Liquid} 的数量必须为正。";
                return false;
            }

            if (!seen.Add(new JarType(line.Shape, line.Liquid)))
            {
                error = $"需求 {line.Shape}/{line.Liquid} 重复，应先合并。";
                return false;
            }

            total += line.Count;
            if (line.Liquid == LiquidMark.Yin) hasYin = true;
            else if (line.Liquid == LiquidMark.Yang) hasYang = true;
        }

        if (hasYin && hasYang)
        {
            error = "阴阳混装是非法模板，必须拆成阳性与阴性两张订单。";
            return false;
        }

        if (total is < 1 or > 9)
        {
            error = $"订单总件数必须在 1–9 之间，当前为 {total}。";
            return false;
        }

        var polarity = hasYang
            ? OrderPolarity.Positive
            : hasYin
                ? OrderPolarity.Negative
                : OrderPolarity.Neutral;
        var liquid = polarity switch
        {
            OrderPolarity.Positive => LiquidMark.Yang,
            OrderPolarity.Negative => LiquidMark.Yin,
            _ => LiquidMark.Empty,
        };

        // 并列时按需求序列中该形状首次出现的先后裁决；先记录全序列的首现位置。
        var firstSeen = new Dictionary<ShapeId, int>();
        for (var index = 0; index < lines.Length; index++)
        {
            firstSeen.TryAdd(lines[index].Shape, index);
        }

        var shapeCounts = new Dictionary<ShapeId, int>();
        foreach (var line in lines)
        {
            if (polarity != OrderPolarity.Neutral && line.Liquid == LiquidMark.Empty)
            {
                continue;
            }

            shapeCounts[line.Shape] = shapeCounts.GetValueOrDefault(line.Shape) + line.Count;
        }

        var bestShape = default(ShapeId);
        var bestCount = -1;
        var bestFirst = int.MaxValue;
        foreach (var (shape, count) in shapeCounts)
        {
            var first = firstSeen[shape];
            if (count > bestCount || (count == bestCount && first < bestFirst))
            {
                bestShape = shape;
                bestCount = count;
                bestFirst = first;
            }
        }

        profile = new OrderProfile(total, TierFor(total), bestShape, liquid, polarity);
        return true;
    }

    private static OrderDemandLine Line(JarShapeKind shape, LiquidMark liquid, int count) =>
        new(new ShapeId(shape), liquid, count);

    private static IReadOnlyList<OrderTemplate> BuildTemplates()
    {
        var templates = new[]
        {
            Create(
                "L1-01",
                [Line(JarShapeKind.Circle, LiquidMark.Empty, 1)],
                ["最小闭环", "单件", "中性"],
                "一种类型、一只、空罐的最小闭环。"),
            Create(
                "L1-02",
                [
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 1),
                    Line(JarShapeKind.Square, LiquidMark.Empty, 1),
                    Line(JarShapeKind.Square, LiquidMark.Yang, 1),
                ],
                ["两种形状", "充液定形"],
                "两种形状；空罐与充液罐共存，由充液罐决定主形状。"),
            Create(
                "L1-03",
                [
                    Line(JarShapeKind.Long, LiquidMark.Yin, 1),
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 1),
                    Line(JarShapeKind.Square, LiquidMark.Empty, 1),
                ],
                ["低级阴性", "三形状"],
                "低级阴性订单：一只阴性长形 Jar 与两只不同形状空 Jar。"),
            Create(
                "M1-01",
                [
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 1),
                    Line(JarShapeKind.Square, LiquidMark.Yin, 2),
                    Line(JarShapeKind.Long, LiquidMark.Empty, 1),
                ],
                ["三形状", "批量二", "阴性"],
                "三种形状；批量 2；充液罐在主形。"),
            Create(
                "M1-02",
                [
                    Line(JarShapeKind.Square, LiquidMark.Yang, 2),
                    Line(JarShapeKind.Circle, LiquidMark.Yang, 1),
                    Line(JarShapeKind.Long, LiquidMark.Empty, 2),
                    Line(JarShapeKind.Square, LiquidMark.Empty, 1),
                ],
                ["同形异态", "阳性"],
                "同一形状的阳罐与空罐并存，考验改形与换罐取舍。"),
            Create(
                "H1-01",
                [
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 3),
                    Line(JarShapeKind.Square, LiquidMark.Empty, 2),
                    Line(JarShapeKind.Square, LiquidMark.Yang, 2),
                    Line(JarShapeKind.Circle, LiquidMark.Yang, 1),
                ],
                ["两形异态", "充液为主形", "阳性"],
                "全量形状数平手，靠充液罐裁决为方形。"),
            Create(
                "H1-02",
                [
                    Line(JarShapeKind.Triangle, LiquidMark.Yin, 3),
                    Line(JarShapeKind.Long, LiquidMark.Yin, 2),
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 2),
                    Line(JarShapeKind.Square, LiquidMark.Empty, 2),
                ],
                ["四形状", "批量三", "阴性"],
                "三角数量最少但充液最多，主形状由充液罐决定。"),
            Create(
                "M1-03",
                [
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 2),
                    Line(JarShapeKind.Long, LiquidMark.Empty, 2),
                ],
                ["中级中性", "两形混合"],
                "中级中性订单：圆与长两种空 Jar 各两只，平手由需求顺序确定主形。"),
            Create(
                "H1-03",
                [
                    Line(JarShapeKind.Circle, LiquidMark.Empty, 3),
                    Line(JarShapeKind.Square, LiquidMark.Empty, 2),
                    Line(JarShapeKind.Long, LiquidMark.Empty, 2),
                    Line(JarShapeKind.Triangle, LiquidMark.Empty, 1),
                ],
                ["高级中性", "四形混合"],
                "高级中性订单：四种形状空 Jar 混合，测试多形状吞吐。"),
        };

        return Array.AsReadOnly(templates);
    }
}

using JarSystem.V3.Contracts;

namespace FpsWorld;

/// <summary>技能需求的一条：形状 × 液性 × 件数。</summary>
internal sealed record SkillDemandLine(string Shape, V3Liquid Liquid, int Count);

/// <summary>技能等级：由需求总件数派生，只用于展示与索引。</summary>
internal enum SkillTier
{
    Low,
    Mid,
    High,
}

/// <summary>技能总体极性：由充液情况派生。</summary>
internal enum SkillPolarity
{
    Neutral,
    Positive,
    Negative,
}

/// <summary>从需求多重集重算出的派生标识。</summary>
internal sealed record SkillProfile(
    int Total,
    SkillTier Tier,
    string Shape,
    V3Liquid Liquid,
    SkillPolarity Polarity);

/// <summary>
/// 命中几何族：宿主只实现这几类覆盖方式，预览与命中必须共用同一参数（docs/06 §4、§8）。
/// 新增技能必须落入其中一类；不允许"先有按钮再补规则"。
/// </summary>
internal enum SkillEffectKind
{
    /// <summary>以目标点为圆心的圆形领域。</summary>
    Circle,

    /// <summary>从起点指向目标的有限长度覆盖带。</summary>
    Beam,

    /// <summary>扇形齐射：多条与目标方向成固定夹角的覆盖带。</summary>
    Fan,

    /// <summary>链式：以目标点为首段搜索半径，逐跳转移到最近未命中单位。</summary>
    Chain,

    /// <summary>持续控制场：圆形领域 + 减速。</summary>
    Frost,
}

/// <summary>
/// Host-owned skill content definition. 需求行按宿主自己的分类规则重算派生标识；
/// 它不是运行期 OrderId，也不代表 V3 认识"技能"这个概念。
/// </summary>
internal sealed record SkillDefinition(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<SkillDemandLine> DemandLines,
    V3OrderType OrderType,
    int Radius,
    int Width,
    int Length,
    int Damage,
    int DurationTicks,
    bool InitiallyUnlocked,
    SkillEffectKind EffectKind = SkillEffectKind.Circle,
    int FanCount = 0,
    int SlowPercent = 0)
{
    public SkillProfile Profile => SkillCatalog.Classify(DemandLines);

    public string OutputShape => Profile.Shape;

    public V3OrderRequest ToOrderRequest()
    {
        var counts = new Dictionary<V3JarType, int>();
        foreach (var line in DemandLines)
        {
            var type = new V3JarType(line.Shape, line.Liquid);
            counts[type] = counts.GetValueOrDefault(type) + line.Count;
        }

        return new V3OrderRequest(OrderType, counts);
    }
}

/// <summary>
/// Stable content catalog for currently playable skills. The catalog owns
/// SkillId and effect data; V3 owns each fresh OrderRequest and Execution.
/// </summary>
internal static class SkillCatalog
{
    private static readonly string[] KnownShapes = ["圆", "方", "长", "三角"];

    private static SkillDemandLine Line(string shape, V3Liquid liquid, int count) =>
        new(shape, liquid, count);

    private static readonly IReadOnlyList<SkillDefinition> Definitions =
        Array.AsReadOnly(new[]
        {
            new SkillDefinition(
                "pulse",
                "脉冲爆发",
                "火属性产出的圆形空 Jar 经主功法转为方形；交付后形成范围脉冲。",
                Array.AsReadOnly(new[] { Line("方", V3Liquid.Empty, 1) }),
                V3OrderType.A,
                Radius: 170,
                Width: 0,
                Length: 0,
                Damage: 72,
                DurationTicks: 30,
                InitiallyUnlocked: true,
                EffectKind: SkillEffectKind.Circle),
            new SkillDefinition(
                "beam",
                "定向光束",
                "火属性产出的圆形空 Jar 经 Main / Secondary 功法路线转为长形；交付后形成定向覆盖带。",
                Array.AsReadOnly(new[] { Line("长", V3Liquid.Empty, 1) }),
                V3OrderType.B,
                Radius: 0,
                Width: 58,
                Length: 760,
                Damage: 105,
                DurationTicks: 20,
                InitiallyUnlocked: false,
                EffectKind: SkillEffectKind.Beam),
            // 以下三项是把 docs/13 §2.3 的蓝图转为可玩订单的内容：需求行、几何、伤害与持续 Tick
            // 全部显式声明，预览与命中共用同一组参数（docs/06 §8）。它们不因"名字像高级技能"而
            // 自动获得效果；每一项都必须有独立验收。
            new SkillDefinition(
                "skill.chain-lightning",
                "雷链",
                "阳性中级订单：以目标为首段，在 260 范围内逐跳串联最多 3 个敌人；需求 6 个 Jar，其中 3 个需充阳液。",
                Array.AsReadOnly(new[]
                {
                    Line("方", V3Liquid.Yang, 2),
                    Line("圆", V3Liquid.Yang, 1),
                    Line("长", V3Liquid.Empty, 2),
                    Line("方", V3Liquid.Empty, 1),
                }),
                V3OrderType.B,
                Radius: 260,
                Width: 0,
                Length: 0,
                Damage: 90,
                DurationTicks: 8,
                InitiallyUnlocked: true,
                EffectKind: SkillEffectKind.Chain),
            new SkillDefinition(
                "skill.frost-field",
                "寒霜阵",
                "阴性中级订单：半径 190 的持续控制场，40 Tick 内减速并持续伤害；需求 4 个 Jar，其中 2 个需充阴液。",
                Array.AsReadOnly(new[]
                {
                    Line("圆", V3Liquid.Empty, 1),
                    Line("方", V3Liquid.Yin, 2),
                    Line("长", V3Liquid.Empty, 1),
                }),
                V3OrderType.B,
                Radius: 190,
                Width: 0,
                Length: 0,
                Damage: 48,
                DurationTicks: 40,
                InitiallyUnlocked: true,
                EffectKind: SkillEffectKind.Frost,
                SlowPercent: 45),
            new SkillDefinition(
                "skill.star-barrage",
                "星域齐射",
                "高级中性订单：8 个 Jar、四种形状，交付后从起点向目标方向散射 5 条覆盖带；单条宽 46、长 720，持续 16 Tick。",
                Array.AsReadOnly(new[]
                {
                    Line("圆", V3Liquid.Empty, 3),
                    Line("方", V3Liquid.Empty, 2),
                    Line("长", V3Liquid.Empty, 2),
                    Line("三角", V3Liquid.Empty, 1),
                }),
                V3OrderType.B,
                Radius: 0,
                Width: 46,
                Length: 720,
                Damage: 72,
                DurationTicks: 16,
                InitiallyUnlocked: true,
                EffectKind: SkillEffectKind.Fan,
                FanCount: 5),
        });

    public static IReadOnlyList<SkillDefinition> StartingSkills => Definitions;

    /// <summary>
    /// 宿主自己的需求分类：总件数定级、充液定极性、主形状按数量与首现顺序裁决。
    /// 与 V3 的模板库无关；技能是宿主内容，V3 只接收运行期 OrderRequest。
    /// </summary>
    public static SkillProfile Classify(IReadOnlyList<SkillDemandLine> lines)
    {
        if (lines is null || lines.Count == 0)
            throw new ArgumentException("技能至少需要一条需求。", nameof(lines));

        var seen = new HashSet<V3JarType>();
        var total = 0;
        var hasYin = false;
        var hasYang = false;
        foreach (var line in lines)
        {
            if (!KnownShapes.Contains(line.Shape, StringComparer.Ordinal))
                throw new ArgumentException($"形状 {line.Shape} 不在四枚举内。", nameof(lines));
            if (line.Count <= 0)
                throw new ArgumentException($"需求 {line.Shape}/{line.Liquid} 的数量必须为正。", nameof(lines));
            if (!seen.Add(new V3JarType(line.Shape, line.Liquid)))
                throw new ArgumentException($"需求 {line.Shape}/{line.Liquid} 重复，应先合并。", nameof(lines));

            total += line.Count;
            if (line.Liquid == V3Liquid.Yin) hasYin = true;
            else if (line.Liquid == V3Liquid.Yang) hasYang = true;
        }

        if (hasYin && hasYang)
            throw new ArgumentException("阴阳混装必须拆成两张订单。", nameof(lines));
        if (total is < 1 or > 9)
            throw new ArgumentException($"技能需求总件数必须在 1–9 之间，当前为 {total}。", nameof(lines));

        var polarity = hasYang ? SkillPolarity.Positive
            : hasYin ? SkillPolarity.Negative
            : SkillPolarity.Neutral;
        var liquid = polarity switch
        {
            SkillPolarity.Positive => V3Liquid.Yang,
            SkillPolarity.Negative => V3Liquid.Yin,
            _ => V3Liquid.Empty,
        };
        var tier = total switch
        {
            >= 1 and <= 3 => SkillTier.Low,
            >= 4 and <= 6 => SkillTier.Mid,
            _ => SkillTier.High,
        };

        var firstSeen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < lines.Count; index++)
            firstSeen.TryAdd(lines[index].Shape, index);

        var shapeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (polarity != SkillPolarity.Neutral && line.Liquid == V3Liquid.Empty)
                continue;
            shapeCounts[line.Shape] = shapeCounts.GetValueOrDefault(line.Shape) + line.Count;
        }

        var bestShape = "";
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

        return new SkillProfile(total, tier, bestShape, liquid, polarity);
    }
}

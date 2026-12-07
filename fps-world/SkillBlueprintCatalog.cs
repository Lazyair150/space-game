using JarSystem.V3.Contracts;

namespace FpsWorld;

/// <summary>
/// Planned effect families for the nine blueprint-backed skill identities.
/// These are design identities only; none is wired to combat until its
/// targeting, hit test, lifecycle and balance contract is implemented.
/// </summary>
internal enum SkillEffectArchetype
{
    Projectile,
    AreaBurst,
    BindingProjectile,
    OrbitingVolley,
    ChainLightning,
    FrostField,
    StarBarrage,
    Sunburst,
    PiercingBeam,
}

internal sealed record SkillBlueprint(
    string SkillId,
    string TemplateId,
    string Name,
    string Description,
    SkillEffectArchetype EffectArchetype,
    IReadOnlyList<SkillDemandLine> DemandLines)
{
    /// <summary>
    /// 蓝图只有在 SkillCatalog 里存在同身份、同需求行、且效果几何已实现时才可标记为已实现；
    /// 这条判定是单向的，不能由蓝图自己声明"我已经能玩了"（docs/13 §2.3）。
    /// </summary>
    public bool EffectImplemented => SkillBlueprintCatalog.IsImplemented(SkillId);
}

/// <summary>
/// Explicit game-layer mapping from nine content templates to proposed skill
/// identities. 模板与需求行都是宿主内容；TemplateId 不是运行期 OrderId，
/// 也不能当 Execution 身份使用。
/// </summary>
internal static class SkillBlueprintCatalog
{
    private static SkillDemandLine D(string shape, V3Liquid liquid, int count) => new(shape, liquid, count);

    private static IReadOnlyList<SkillDemandLine> Lines(params SkillDemandLine[] lines) =>
        Array.AsReadOnly(lines);

    private static readonly IReadOnlyList<SkillBlueprint> Items =
        Array.AsReadOnly(new[]
        {
            new SkillBlueprint(
                "skill.circle-shot", "L1-01", "圆弹",
                "低级中性：单体直线弹道，作为基础技能石。",
                SkillEffectArchetype.Projectile,
                Lines(D("圆", V3Liquid.Empty, 1))),
            new SkillBlueprint(
                "skill.yang-flash", "L1-02", "阳雷闪",
                "低级阳性：短程范围爆发，消耗混合形状与阳性 Jar 需求。",
                SkillEffectArchetype.AreaBurst,
                Lines(D("圆", V3Liquid.Empty, 1), D("方", V3Liquid.Empty, 1), D("方", V3Liquid.Yang, 1))),
            new SkillBlueprint(
                "skill.yin-bind", "L1-03", "阴缚针",
                "低级阴性：命中单体后施加短时移动限制。",
                SkillEffectArchetype.BindingProjectile,
                Lines(D("长", V3Liquid.Yin, 1), D("圆", V3Liquid.Empty, 1), D("方", V3Liquid.Empty, 1))),
            new SkillBlueprint(
                "skill.orbiting-volley", "M1-03", "回旋弹幕",
                "中级中性：多形状空 Jar 需求，释放环绕后向外的弹幕。",
                SkillEffectArchetype.OrbitingVolley,
                Lines(D("圆", V3Liquid.Empty, 2), D("长", V3Liquid.Empty, 2))),
            new SkillBlueprint(
                "skill.chain-lightning", "M1-02", "雷链",
                "中级阳性：在多个目标之间传导的连锁攻击。",
                SkillEffectArchetype.ChainLightning,
                Lines(D("方", V3Liquid.Yang, 2), D("圆", V3Liquid.Yang, 1), D("长", V3Liquid.Empty, 2), D("方", V3Liquid.Empty, 1))),
            new SkillBlueprint(
                "skill.frost-field", "M1-01", "寒霜阵",
                "中级阴性：在目标区域形成持续控制场。",
                SkillEffectArchetype.FrostField,
                Lines(D("圆", V3Liquid.Empty, 1), D("方", V3Liquid.Yin, 2), D("长", V3Liquid.Empty, 1))),
            new SkillBlueprint(
                "skill.star-barrage", "H1-03", "星域齐射",
                "高级中性：四形状空 Jar 需求，面向多方向的高密度齐射。",
                SkillEffectArchetype.StarBarrage,
                Lines(D("圆", V3Liquid.Empty, 3), D("方", V3Liquid.Empty, 2), D("长", V3Liquid.Empty, 2), D("三角", V3Liquid.Empty, 1))),
            new SkillBlueprint(
                "skill.sunburst", "H1-01", "阳炎裂爆",
                "高级阳性：高消耗范围爆发，强调集中输出窗口。",
                SkillEffectArchetype.Sunburst,
                Lines(D("圆", V3Liquid.Empty, 3), D("方", V3Liquid.Empty, 2), D("方", V3Liquid.Yang, 2), D("圆", V3Liquid.Yang, 1))),
            new SkillBlueprint(
                "skill.ice-prison-beam", "H1-02", "寒狱光束",
                "高级阴性：长距离宽覆盖光束，兼具持续控制。",
                SkillEffectArchetype.PiercingBeam,
                Lines(D("三角", V3Liquid.Yin, 3), D("长", V3Liquid.Yin, 2), D("圆", V3Liquid.Empty, 2), D("方", V3Liquid.Empty, 2))),
        });

    public static IReadOnlyList<SkillBlueprint> Blueprints => Items;

    private static readonly HashSet<string> Implemented = new(StringComparer.Ordinal)
    {
        "skill.chain-lightning",
        "skill.frost-field",
        "skill.star-barrage",
    };

    public static bool IsImplemented(string skillId) => Implemented.Contains(skillId);
}
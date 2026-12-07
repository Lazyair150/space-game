using JarSystem.V3.Core.Solving;

namespace FpsWorld;

/// <summary>
/// Planned effect families for the nine OrderLibrary-backed skill blueprints.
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
    SkillEffectArchetype EffectArchetype)
{
    public OrderTemplate DemandTemplate =>
        OrderLibrary.Templates.Single(template =>
            string.Equals(template.Id, TemplateId, StringComparison.Ordinal));

    public bool EffectImplemented => false;
}

/// <summary>
/// Explicit game-layer mapping from the nine generic V3 order templates to
/// proposed skill identities. Blueprint identity is not TemplateId and neither
/// value is a runtime OrderId / Execution identity.
/// </summary>
internal static class SkillBlueprintCatalog
{
    private static readonly IReadOnlyList<SkillBlueprint> Items =
        Array.AsReadOnly(new[]
        {
            new SkillBlueprint(
                "skill.circle-shot", "L1-01", "圆弹",
                "低级中性：单体直线弹道，作为基础技能石。",
                SkillEffectArchetype.Projectile),
            new SkillBlueprint(
                "skill.yang-flash", "L1-02", "阳雷闪",
                "低级阳性：短程范围爆发，消耗混合形状与阳性 Jar 需求。",
                SkillEffectArchetype.AreaBurst),
            new SkillBlueprint(
                "skill.yin-bind", "L1-03", "阴缚针",
                "低级阴性：命中单体后施加短时移动限制。",
                SkillEffectArchetype.BindingProjectile),
            new SkillBlueprint(
                "skill.orbiting-volley", "M1-03", "回旋弹幕",
                "中级中性：多形状空 Jar 需求，释放环绕后向外的弹幕。",
                SkillEffectArchetype.OrbitingVolley),
            new SkillBlueprint(
                "skill.chain-lightning", "M1-02", "雷链",
                "中级阳性：在多个目标之间传导的连锁攻击。",
                SkillEffectArchetype.ChainLightning),
            new SkillBlueprint(
                "skill.frost-field", "M1-01", "寒霜阵",
                "中级阴性：在目标区域形成持续控制场。",
                SkillEffectArchetype.FrostField),
            new SkillBlueprint(
                "skill.star-barrage", "H1-03", "星域齐射",
                "高级中性：四形状空 Jar 需求，面向多方向的高密度齐射。",
                SkillEffectArchetype.StarBarrage),
            new SkillBlueprint(
                "skill.sunburst", "H1-01", "阳炎裂爆",
                "高级阳性：高消耗范围爆发，强调集中输出窗口。",
                SkillEffectArchetype.Sunburst),
            new SkillBlueprint(
                "skill.ice-prison-beam", "H1-02", "寒狱光束",
                "高级阴性：长距离宽覆盖光束，兼具持续控制。",
                SkillEffectArchetype.PiercingBeam),
        });

    public static IReadOnlyList<SkillBlueprint> Blueprints => Items;
}

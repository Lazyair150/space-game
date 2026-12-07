using JarSystem.V3.Contracts;

namespace FpsWorld;

/// <summary>
/// Workbench 配置模板。模板只描述规格；实例身份与装配由 Runtime 发放。
/// 每个实例都走同一份公开定义，Fill / Drain / Reshape 能力完全一致。
/// </summary>
internal sealed record WorkbenchPresetDefinition(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<V3Liquid> AcceptedLiquids,
    V3Liquid StoredLiquidType,
    int StoredLiquidCount,
    int JarCapacity,
    int LiquidCapacity)
{
    public V3WorkbenchDefinition ToDefinition() =>
        new(
            JarCapacity,
            LiquidCapacity,
            MainShapes,
            ExtraShapes,
            AcceptedLiquids,
            StoredLiquidType,
            StoredLiquidCount);
}

/// <summary>
/// 游戏层功法库：只保存可选 Workbench 的规格配置。
/// Main / Secondary 的执行职责由装配槽位决定，不由配置 ID 决定。
/// </summary>
internal static class WorkbenchCatalog
{
    private static readonly IReadOnlyList<WorkbenchPresetDefinition> PresetDefinitions =
        Array.AsReadOnly(new[]
        {
            new WorkbenchPresetDefinition(
                "starter-main", "基础功法", "圆/方主形，三角附加，阳性内元，容量 8。",
                Array.AsReadOnly(new[] { "圆", "方" }),
                Array.AsReadOnly(new[] { "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yang }),
                V3Liquid.Yang, 0, 8, 8),
            new WorkbenchPresetDefinition(
                "starter-secondary", "延展功法", "长形主形，三角附加，阳性内元，容量 8。",
                Array.AsReadOnly(new[] { "长" }),
                Array.AsReadOnly(new[] { "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yang }),
                V3Liquid.Yang, 0, 8, 8),
            new WorkbenchPresetDefinition(
                "yin-main", "阴性配置", "圆/方主形，三角附加，阴性内元，容量 8。",
                Array.AsReadOnly(new[] { "圆", "方" }),
                Array.AsReadOnly(new[] { "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yin }),
                V3Liquid.Yin, 0, 8, 8),
            new WorkbenchPresetDefinition(
                "yin-wide-main", "阴性宽域配置", "圆/方主形，长/三角附加，阴性内元，容量 10.",
                Array.AsReadOnly(new[] { "圆", "方" }),
                Array.AsReadOnly(new[] { "长", "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yin }),
                V3Liquid.Yin, 0, 10, 10),
            new WorkbenchPresetDefinition(
                "wide-main", "宽域配置", "圆/方主形，长/三角附加，阳性内元，容量 10。",
                Array.AsReadOnly(new[] { "圆", "方" }),
                Array.AsReadOnly(new[] { "长", "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yang }),
                V3Liquid.Yang, 0, 10, 10),
            new WorkbenchPresetDefinition(
                "yin-secondary", "阴性延展配置", "长形主形，三角附加，阴性内元，容量 8。",
                Array.AsReadOnly(new[] { "长" }),
                Array.AsReadOnly(new[] { "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yin }),
                V3Liquid.Yin, 0, 8, 8),
            new WorkbenchPresetDefinition(
                "compact-main", "紧凑功法配置", "圆形主形，方形/三角附加，阳性内元，容量 4。",
                Array.AsReadOnly(new[] { "圆" }),
                Array.AsReadOnly(new[] { "方", "三角" }),
                Array.AsReadOnly(new[] { V3Liquid.Yang }),
                V3Liquid.Yang, 0, 4, 4),
        });

    public static IReadOnlyList<WorkbenchPresetDefinition> Presets => PresetDefinitions;

    public static WorkbenchPresetDefinition Require(string id) =>
        PresetDefinitions.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal))
        ?? throw new ArgumentException($"未知功法配置：{id}", nameof(id));
}
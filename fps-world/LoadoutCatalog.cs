using JarSystem.V3.Contracts;

namespace FpsWorld;

internal sealed record CharacterDefinition(
    string Id,
    string Name,
    string Description,
    ElementKind Element,
    V3Liquid LiquidSlotType)
{
    public static IReadOnlyList<CharacterDefinition> All { get; } = Array.AsReadOnly(new[]
    {
        new CharacterDefinition("ranger-01", "Ranger-01 · 炉心游骑兵", "火元素 Jar 生产；液体槽激活阳液。", ElementKind.Fire, V3Liquid.Yang),
        new CharacterDefinition("storm-02", "Storm-02 · 雷纹行者", "电元素 Jar 生产；液体槽激活阴液。", ElementKind.Lightning, V3Liquid.Yin),
        new CharacterDefinition("frost-03", "Frost-03 · 寒境守望者", "冰元素 Jar 生产；液体槽激活阴液。", ElementKind.Ice, V3Liquid.Yin),
    });

    public static CharacterDefinition Resolve(string id) =>
        All.SingleOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal))
        ?? throw new ArgumentException($"未知角色：{id}", nameof(id));
}

public sealed record LoadoutRequest(
    string CharacterId,
    string MainWorkbenchPresetId,
    string SecondaryWorkbenchPresetId,
    IReadOnlyList<string> SkillSlotAssignments);

public sealed record LoadoutSnapshot(
    int SchemaVersion,
    string CharacterId,
    string MainWorkbenchInstanceId,
    string MainWorkbenchPresetId,
    string SecondaryWorkbenchInstanceId,
    string SecondaryWorkbenchPresetId,
    string ActiveLiquidType,
    string ElementType,
    string JarShape,
    int JarProductionPeriodTicks,
    int LiquidProductionPeriodTicks,
    int SkillSlotCount,
    IReadOnlyList<string> OwnedSkillIds,
    IReadOnlyList<string> SkillSlotAssignments,
    string Fingerprint);

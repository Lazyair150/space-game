using System.Security.Cryptography;
using System.Text;

namespace AtbDuel.Characters;

/// <summary>
/// 技能卷轴个体的创建与库存协调工厂。SkillInstanceId 标识
/// 卷轴个体本身；所有权由玩家席位 SkillLibrary 中的显式成员关系表达，
/// 绝不通过个体身份中的前缀推断。订单配置始终随技能个体一起保存。
/// </summary>
public static class SkillInventoryFactory
{
    /// <summary>
    /// 为新授予的席位库存创建确定性的初始技能卷轴身份。
    /// 席位命名空间只用于生成稳定的初始 ID；它不会作为所有权元数据保存，
    /// 也绝不用于推断卷轴当前归属。
    /// </summary>
    public static SkillLibrary BuildFresh(string grantNamespace, IEnumerable<SkillDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (string.IsNullOrWhiteSpace(grantNamespace))
            throw new ArgumentException("A starter grant namespace is required.", nameof(grantNamespace));

        var instances = definitions
            .OrderBy(definition => definition.Id, StringComparer.Ordinal)
            .Select(definition => BuildStarterInstance(grantNamespace, definition))
            .ToArray();
        return new SkillLibrary(instances);
    }

    /// <summary>兼容旧调用方：允许继续使用角色身份作为初始授予命名空间。</summary>
    public static SkillLibrary BuildFresh(CharacterInstanceId grantNamespace, IEnumerable<SkillDefinition> definitions)
        => BuildFresh(grantNamespace.Value, definitions);

    /// <summary>
    /// 保留该席位库存中的所有有效卷轴，包括引用相同定义的多个个体。
    /// 所有权由所属 SkillLibrary 确立；因此旧 ID 即使包含
    /// 先前的角色 ID，迁移后仍然有效。
    /// </summary>
    public static SkillLibrary Reconcile(
        IEnumerable<SkillDefinition> definitions,
        IEnumerable<SkillInstance>? existing)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var byDefinitionId = definitions.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
        var kept = new Dictionary<SkillInstanceId, SkillInstance>();
        foreach (var instance in existing ?? [])
        {
            if (instance is null
                || string.IsNullOrWhiteSpace(instance.Id.Value)
                || !byDefinitionId.TryGetValue(instance.DefinitionId, out var definition)
                || instance.Kind != definition.Kind)
            {
                continue;
            }

            if (!kept.TryAdd(instance.Id, instance.Validate()))
                throw new ArgumentException($"Duplicate skill instance identity '{instance.Id}' in one seat inventory.", nameof(existing));
        }

        return new SkillLibrary(kept.Values);
    }

    /// <summary>创建一个新技能卷轴个体，供加入当前活动席位库存。</summary>
    public static SkillInstance CreateAdditionalInstance(SkillDefinition definition, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(library);
        if (string.IsNullOrWhiteSpace(definition.Id))
            throw new ArgumentException("Skill definition identity is required.", nameof(definition));

        // 额外创建的卷轴使用随机全局 ID；卷轴更换持有者时，ID 保持不变。
        var instanceId = new SkillInstanceId($"skill:{Guid.NewGuid():N}");
        return new SkillInstance(instanceId, definition.Id, definition.Kind, []).Validate();
    }

    private static SkillInstance BuildStarterInstance(string grantNamespace, SkillDefinition definition)
    {
        var identityMaterial = Encoding.UTF8.GetBytes($"{grantNamespace}\0{definition.Id}");
        var digest = Convert.ToHexString(SHA256.HashData(identityMaterial)).ToLowerInvariant();
        return new SkillInstance(
            new SkillInstanceId($"skill:starter:{digest}"),
            definition.Id,
            definition.Kind,
            []).Validate();
    }
}


/// <summary>兼容门面：供仍依赖旧版角色所有库存名称的调用方使用。</summary>
public static class CharacterSkillLibrary
{
    public static SkillLibrary BuildFresh(string grantNamespace, IEnumerable<SkillDefinition> definitions)
        => SkillInventoryFactory.BuildFresh(grantNamespace, definitions);

    public static SkillLibrary BuildFresh(CharacterInstanceId grantNamespace, IEnumerable<SkillDefinition> definitions)
        => SkillInventoryFactory.BuildFresh(grantNamespace, definitions);

    public static SkillLibrary Reconcile(IEnumerable<SkillDefinition> definitions, IEnumerable<SkillInstance> existing)
        => SkillInventoryFactory.Reconcile(definitions, existing);

    public static SkillInstance CreateAdditionalInstance(SkillDefinition definition, SkillLibrary existing)
        => SkillInventoryFactory.CreateAdditionalInstance(definition, existing);
}

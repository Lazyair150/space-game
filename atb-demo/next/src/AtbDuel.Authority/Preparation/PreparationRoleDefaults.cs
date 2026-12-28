using AtbDuel.Characters;

namespace AtbDuel.Authority;

/// <summary>
/// 角色模板默认资源模块（生产器/工作台）的解析规则。
/// </summary>
/// <remarks>
/// <para>
/// 权威规则（本类型是该规则的唯一出处，其余代码只引用它，不重复表述）：
/// </para>
/// <list type="number">
/// <item>
/// 选择状态决定模块来源：<c>null</c> 表示「未指定」，解析为角色模板声明的默认模块；
/// 空集合 <c>[]</c> 表示「显式空集」，是玩家选择的合法缺席，永远不会被默认值补齐。
/// </item>
/// <item>
/// 角色默认值是「未指定时的继承便利」，不是校验规则，也不是与模板的持续联动：
/// 它只在选择未指定时被采用一次，解析结果随后作为该角色个体已保存的装配内容本身
/// （具体的模块个体）被持有。个体显式保存一次（哪怕是空集）之后，就按显式内容行事。
/// </item>
/// <item>
/// 角色没有资源世界（<see cref="RoleCoreDefinition.World"/> 为 null）时，默认集合为空。
/// 缺席资源域是合法的第一类状态，不构成错误，也不要求角色持有任何模块配置。
/// </item>
/// </list>
/// </remarks>
internal static class PreparationRoleDefaults
{
    /// <summary>
    /// 解析角色模板声明的默认生产器与默认工作台。
    /// </summary>
    /// <param name="content">内容包，用于把默认模块 ID 解析为模块定义。</param>
    /// <param name="role">角色模板。</param>
    /// <param name="defaults">解析出的默认模块集合；角色没有默认模块时是空集合。</param>
    /// <returns>
    /// 默认模块全部可解析时为 <c>true</c>；角色声明了无法解析的默认模块时为
    /// <c>false</c>，此时调用方必须拒绝该次保存。
    /// </returns>
    internal static bool TryResolve(
        ContentPackV2 content,
        RoleCoreDefinition role,
        out PreparationRoleDefaultLoadout defaults)
    {
        var world = role.World;
        var declared = role.Defaults;
        var producers = new List<PreparationProducerSelection>();
        if (declared is null)
        {
            // 没有声明默认集合时，角色世界自带的单个生产器模板就是全部默认值。
            if (world?.Producer is { } worldProducer)
                producers.Add(new PreparationProducerSelection("p1", worldProducer, true));
        }
        else
        {
            for (var index = 0; index < declared.ProducerIds.Count; index++)
            {
                var producerId = declared.ProducerIds[index];
                var found = content.ProducerLibrary.FirstOrDefault(producer => producer.DefinitionId == producerId)
                    ?? (world?.Producer?.DefinitionId == producerId ? world.Producer : null);
                if (found is null)
                {
                    defaults = PreparationRoleDefaultLoadout.Empty;
                    return false;
                }

                producers.Add(new PreparationProducerSelection($"p{index + 1}", found, true));
            }
        }

        var workbench = (declared is not null && !string.IsNullOrWhiteSpace(declared.WorkbenchId)
                ? content.WorkbenchLibrary.FirstOrDefault(candidate => candidate.DefinitionId == declared.WorkbenchId)
                : null)
            ?? world?.Workbench;

        var workbenches = workbench is null
            ? Array.Empty<PreparationWorkbenchSelection>()
            : [new PreparationWorkbenchSelection("w1", workbench, true)];

        defaults = new PreparationRoleDefaultLoadout(producers.ToArray(), workbenches);
        return true;
    }
}

/// <summary>
/// 角色模板默认资源模块的解析结果：默认生产器与默认工作台。
/// </summary>
internal sealed record PreparationRoleDefaultLoadout(
    IReadOnlyList<PreparationProducerSelection> Producers,
    IReadOnlyList<PreparationWorkbenchSelection> Workbenches)
{
    /// <summary>没有默认模块时的空结果。</summary>
    public static PreparationRoleDefaultLoadout Empty { get; } = new([], []);
}

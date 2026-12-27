using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Validates the editable resource-world composition of a character loadout.
/// This policy is independent of session revision, seat ownership and deployment.
/// </summary>
internal static class PreparationLoadoutValidator
{
    internal static bool TryResolveLoadout(
        ContentPackV2 content,
        RoleCoreDefinition role,
        PreparationSlotSelection selection,
        out IReadOnlyList<PreparationProducerSelection> producers,
        out IReadOnlyList<PreparationWorkbenchSelection> workbenches)
    {
        producers = [];
        workbenches = [];

        // 角色默认值仅用于创建新配置时提供便利，不构成所有权或兼容性
        // 规则。没有资源世界模板的角色仍可持有已配置的模块
        // 个体；这些模块能否运行由资源运行时决定。
        var world = role.World;
        var defaults = role.Defaults;
        var defaultProducers = new List<ProducerModuleDefinition>();
        if (defaults is null)
        {
            if (world?.Producer is { } roleProducer)
                defaultProducers.Add(roleProducer);
        }
        else
        {
            foreach (var producerId in defaults.ProducerIds)
            {
                var found = content.ProducerLibrary.FirstOrDefault(p => p.DefinitionId == producerId)
                    ?? (world?.Producer?.DefinitionId == producerId ? world.Producer : null);
                if (found is null)
                    return false;
                defaultProducers.Add(found);
            }
        }

        var defaultWorkbench = (defaults is not null && !string.IsNullOrWhiteSpace(defaults.WorkbenchId)
                ? content.WorkbenchLibrary.FirstOrDefault(w => w.DefinitionId == defaults.WorkbenchId)
                : null)
            ?? world?.Workbench;

        var chosenProducers = selection.Producers
            ?? defaultProducers.Select((producer, index) => new PreparationProducerSelection($"p{index + 1}", producer, true)).ToArray();
        var chosenWorkbenches = selection.Workbenches
            ?? (defaultWorkbench is null
                ? Array.Empty<PreparationWorkbenchSelection>()
                : [new PreparationWorkbenchSelection("w1", defaultWorkbench, true)]);

        var producerKeys = new HashSet<string>(StringComparer.Ordinal);
        var resolvedProducers = new List<PreparationProducerSelection>(chosenProducers.Count);
        foreach (var item in chosenProducers)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !producerKeys.Add(item.Key))
            {
                return false;
            }

            var definition = item.Definition;
            if (!IsValidProducerConfiguration(content, definition))
                return false;

            resolvedProducers.Add(item);
        }

        var workbenchKeys = new HashSet<string>(StringComparer.Ordinal);
        var slots = new HashSet<WorkbenchSlot>();
        var resolvedWorkbenches = new List<PreparationWorkbenchSelection>(chosenWorkbenches.Count);
        foreach (var item in chosenWorkbenches)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !workbenchKeys.Add(item.Key))
            {
                return false;
            }

            var definition = item.Definition;
            if (!IsValidWorkbenchConfiguration(content, definition)
                || !slots.Add(definition.Slot))
            {
                return false;
            }

            // 保留工作台自身的形状/液性策略，不要根据
            // 角色模板重写该策略；不匹配属于运行时可行性结果，不是保存错误。
            resolvedWorkbenches.Add(item);
        }

        producers = resolvedProducers;
        workbenches = resolvedWorkbenches;
        return true;
    }

    private static bool IsValidProducerConfiguration(ContentPackV2 content, ProducerModuleDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.DefinitionId)
            || definition.IntervalTicks <= 0
            || definition.AmountPerCycle < 0
            || definition.BufferCapacity < 0
            || !Enum.IsDefined(definition.OutputKind))
        {
            return false;
        }

        if (definition.OutputKind == ProducerOutputKind.EmptyJar)
            return definition.Liquid == LiquidKind.Empty
                && definition.Shape is { } emptyJarShape
                && content.Shapes.Contains(emptyJarShape);

        if (!LiquidSemantics.IsRoleLiquid(definition.Liquid))
            return false;

        if (definition.OutputKind == ProducerOutputKind.Jar)
            return definition.Shape is { } jarShape && content.Shapes.Contains(jarShape);

        return definition.OutputKind == ProducerOutputKind.Liquid && definition.Shape is null;
    }

    private static bool IsValidWorkbenchConfiguration(ContentPackV2 content, WorkbenchModuleDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.DefinitionId)
            || definition.JarCapacity < 0
            || definition.LiquidCapacity < 0
            || definition.StoredLiquidCount < 0
            || definition.StoredLiquidCount > definition.LiquidCapacity
            || !Enum.IsDefined(definition.Slot)
            || !Enum.IsDefined(definition.StoredLiquidType)
            || definition.MainShapes is null
            || definition.ExtraShapes is null
            || definition.AcceptedLiquids is null)
        {
            return false;
        }

        // 空能力集合，以及工作台不接受的已存储液性，都是合法的
        // 玩家配置。它们可能导致工作台在运行时不可用，但不属于
        // 结构损坏，不得阻止装配配置保存。
        var seenShapes = new HashSet<ShapeId>();
        foreach (var shape in definition.MainShapes.Concat(definition.ExtraShapes))
        {
            if (!content.Shapes.Contains(shape) || !seenShapes.Add(shape))
                return false;
        }

        var seenLiquids = new HashSet<LiquidKind>();
        foreach (var liquid in definition.AcceptedLiquids)
        {
            if (!LiquidSemantics.IsRoleLiquid(liquid) || !seenLiquids.Add(liquid))
                return false;
        }

        return true;
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

public static partial class ContentPackV2Codec
{
    private static List<ProducerModuleDefinition>? ReadProducerLibrary(JsonElement root, List<ContentError> errors)
    {
        if (!root.TryGetProperty("producers", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var result = new List<ProducerModuleDefinition>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.producers[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Producer definition must be an object."));
                index++;
                continue;
            }
            var producer = ReadProducerItem(item, path, errors);
            if (producer is not null)
            {
                if (!ids.Add(producer.DefinitionId))
                {
                    errors.Add(new ContentError("producer.duplicateId", path + ".definitionId", $"Duplicate producer '{producer.DefinitionId}'."));
                }
                result.Add(producer);
            }
            index++;
        }
        return result;
    }

    private static List<WorkbenchModuleDefinition>? ReadWorkbenchLibrary(JsonElement root, List<ContentError> errors)
    {
        if (!root.TryGetProperty("workbenches", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var result = new List<WorkbenchModuleDefinition>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.workbenches[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Workbench definition must be an object."));
                index++;
                continue;
            }
            var workbench = ReadWorkbenchItem(item, path, errors);
            if (workbench is not null)
            {
                if (!ids.Add(workbench.DefinitionId))
                {
                    errors.Add(new ContentError("workbench.duplicateId", path + ".definitionId", $"Duplicate workbench '{workbench.DefinitionId}'."));
                }
                result.Add(workbench);
            }
            index++;
        }
        return result;
    }

    private static List<OrderModuleDefinition>? ReadOrderLibrary(JsonElement root, List<ContentError> errors)
    {
        if (!root.TryGetProperty("orders", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var result = new List<OrderModuleDefinition>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.orders[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Order definition must be an object."));
                index++;
                continue;
            }
            var order = ReadOrderItem(item, path, errors);
            if (order is not null)
            {
                if (!ids.Add(order.DefinitionId))
                {
                    errors.Add(new ContentError("order.duplicateId", path + ".definitionId", $"Duplicate order '{order.DefinitionId}'."));
                }
                result.Add(order);
            }
            index++;
        }
        return result;
    }

    private static ProducerModuleDefinition? ReadProducerModule(JsonElement world, string worldPath, List<ContentError> errors)
    {
        var producerElement = ReadObject(world, "producer", worldPath, errors);
        if (producerElement is not JsonElement item)
        {
            return null;
        }
        return ReadProducerItem(item, worldPath + ".producer", errors);
    }

    private static ProducerModuleDefinition? ReadProducerItem(JsonElement item, string path, List<ContentError> errors)
    {
        var id = ReadString(item, "definitionId", path, errors);
        var interval = ReadInt(item, "intervalTicks", path, errors);
        var outputText = ReadString(item, "outputKind", path, errors);
        var amount = ReadInt(item, "amountPerCycle", path, errors);
        var buffer = ReadInt(item, "bufferCapacity", path, errors);
        var shapeText = ReadNullableString(item, "shape", path, errors);
        var liquidText = ReadString(item, "liquid", path, errors);
        var outputKind = ParseEnum<ProducerOutputKind>(outputText, "producer.outputKind.invalid", path + ".outputKind", errors);
        var liquid = ParseEnum<LiquidKind>(liquidText, "producer.liquid.invalid", path + ".liquid", errors);
        if (id is null || interval is null || amount is null || buffer is null
            || (outputText is not null && outputKind is null) || (liquidText is not null && liquid is null)
            || errors.Any(e => e.Path.StartsWith(path + ".shape", StringComparison.Ordinal)))
        {
            return null;
        }

        return new ProducerModuleDefinition(
            id,
            interval.Value,
            outputKind ?? ProducerOutputKind.Liquid,
            amount.Value,
            buffer.Value,
            shapeText is null ? null : new ShapeId(shapeText),
            liquid ?? LiquidKind.Empty);
    }

    private static WorkbenchModuleDefinition? ReadWorkbenchModule(JsonElement world, string worldPath, List<ContentError> errors)
    {
        var workbenchElement = ReadObject(world, "workbench", worldPath, errors);
        if (workbenchElement is not JsonElement item)
        {
            return null;
        }
        return ReadWorkbenchItem(item, worldPath + ".workbench", errors);
    }

    private static WorkbenchModuleDefinition? ReadWorkbenchItem(JsonElement item, string path, List<ContentError> errors)
    {
        var id = ReadString(item, "definitionId", path, errors);
        var slotText = ReadString(item, "slot", path, errors);
        var jarCapacity = ReadInt(item, "jarCapacity", path, errors);
        var liquidCapacity = ReadInt(item, "liquidCapacity", path, errors);
        var mainShapes = ReadStringArray(item, "mainShapes", path, errors);
        var extraShapes = ReadStringArray(item, "extraShapes", path, errors);
        var acceptedTexts = ReadStringArray(item, "acceptedLiquids", path, errors);
        var storedText = ReadString(item, "storedLiquidType", path, errors);
        var storedCount = ReadInt(item, "storedLiquidCount", path, errors);
        var slot = ParseEnum<WorkbenchSlot>(slotText, "workbench.slot.invalid", path + ".slot", errors);
        var accepted = ParseEnumArray<LiquidKind>(acceptedTexts, "workbench.acceptedLiquid.invalid", path + ".acceptedLiquids", errors);
        var stored = ParseEnum<LiquidKind>(storedText, "workbench.storedLiquidType.invalid", path + ".storedLiquidType", errors);
        if (id is null || jarCapacity is null || liquidCapacity is null || mainShapes is null || extraShapes is null
            || acceptedTexts is null || storedCount is null
            || (slotText is not null && slot is null)
            || (acceptedTexts is not null && accepted is null)
            || (storedText is not null && stored is null))
        {
            return null;
        }

        return new WorkbenchModuleDefinition(
            id,
            slot ?? WorkbenchSlot.Main,
            jarCapacity.Value,
            liquidCapacity.Value,
            mainShapes.Select(s => new ShapeId(s)).ToArray(),
            extraShapes.Select(s => new ShapeId(s)).ToArray(),
            accepted ?? [],
            stored ?? LiquidKind.Empty,
            storedCount.Value);
    }

    private static OrderModuleDefinition? ReadOrderItem(JsonElement item, string path, List<ContentError> errors)
    {
        var id = ReadString(item, "definitionId", path, errors);
        var typeText = ReadString(item, "type", path, errors);
        var type = ParseEnum<OrderType>(typeText, "order.type.invalid", path + ".type", errors);

        var requirementsElement = ReadArray(item, "requirements", path, errors);
        var requirements = new List<OrderRequirement>();
        var requirementsOk = requirementsElement is JsonElement;
        if (requirementsElement is JsonElement arrayElement)
        {
            var reqIndex = 0;
            foreach (var req in arrayElement.EnumerateArray())
            {
                var reqPath = $"{path}.requirements[{reqIndex}]";
                if (req.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(new ContentError("content.field.type", reqPath, "Order requirement must be an object."));
                    requirementsOk = false;
                    reqIndex++;
                    continue;
                }

                var shape = ReadString(req, "shape", reqPath, errors);
                var liquidText = ReadString(req, "liquid", reqPath, errors);
                var count = ReadInt(req, "count", reqPath, errors);
                var liquid = ParseEnum<LiquidKind>(liquidText, "order.requirement.liquid.invalid", reqPath + ".liquid", errors);
                if (shape is null || count is null || (liquidText is not null && liquid is null))
                {
                    requirementsOk = false;
                    reqIndex++;
                    continue;
                }

                requirements.Add(new OrderRequirement(new ShapeId(shape), liquid ?? LiquidKind.Empty, count.Value));
                reqIndex++;
            }
        }

        if (id is null || requirementsElement is null || !requirementsOk
            || (typeText is not null && type is null))
        {
            return null;
        }

        return new OrderModuleDefinition(id, type ?? OrderType.A, requirements);
    }
}

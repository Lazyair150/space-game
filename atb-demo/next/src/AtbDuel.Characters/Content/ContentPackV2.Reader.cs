using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

public static partial class ContentPackV2Codec
{
    // ---- 解析 ---------------------------------------------------------------------------

    private static ShapeCatalog? ReadShapeCatalog(JsonElement root, List<ContentError> errors)
    {
        var catalogElement = ReadObject(root, "shapeCatalog", "$", errors);
        if (catalogElement is not JsonElement catalog)
        {
            return null;
        }

        var catalogPath = "$.shapeCatalog";
        var version = ReadInt(catalog, "version", catalogPath, errors);
        if (version is int v && v < 1)
        {
            errors.Add(new ContentError("shapeCatalog.version.invalid", catalogPath + ".version", "Shape catalog version must be at least 1."));
            version = null;
        }

        var shapesElement = ReadArray(catalog, "shapes", catalogPath, errors);
        if (shapesElement is not JsonElement array)
        {
            return null;
        }

        if (array.GetArrayLength() == 0)
        {
            errors.Add(new ContentError("shapeCatalog.shapes.empty", catalogPath + ".shapes", "Shape catalog needs at least one shape."));
            return null;
        }

        var shapes = new List<ShapeDefinition>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"{catalogPath}.shapes[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Shape definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var symbol = ReadString(item, "symbol", path, errors);
            var color = ReadString(item, "color", path, errors);
            if (id is null || name is null || symbol is null || color is null)
            {
                index++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                errors.Add(new ContentError("shape.id.empty", path + ".id", "Shape id is required."));
            }
            else if (!seenIds.Add(id))
            {
                errors.Add(new ContentError("shapeCatalog.duplicateId", path + ".id", $"Duplicate shape id '{id}'."));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ContentError("shape.name.empty", path + ".name", "Shape name is required."));
            }
            else if (!seenNames.Add(name))
            {
                errors.Add(new ContentError("shapeCatalog.duplicateName", path + ".name", $"Duplicate shape name '{name}'."));
            }

            shapes.Add(new ShapeDefinition(new ShapeId(id), name, symbol, color));
            index++;
        }

        if (version is not int catalogVersion || errors.Any(e => e.Path.StartsWith(catalogPath, StringComparison.Ordinal)))
        {
            return null;
        }

        try
        {
            return ShapeCatalog.Create(catalogVersion, shapes);
        }
        catch (ArgumentException ex)
        {
            errors.Add(new ContentError("shapeCatalog.invalid", catalogPath, ex.Message));
            return null;
        }
    }

    private static ContentRuleset? ReadRuleset(JsonElement root, List<ContentError> errors)
    {
        var rulesetElement = ReadObject(root, "ruleset", "$", errors);
        if (rulesetElement is not JsonElement ruleset)
        {
            return null;
        }

        var path = "$.ruleset";
        var cellsPerSide = RequirePositive(ruleset, "cellsPerSide", path, "ruleset.cellsPerSide.invalid", errors);
        // v2.5：如果存在 unitsPerSide，则它只是只读旧版别名。下面的规范值
        // 始终由 cellsPerSide 推导，因此旧值永远不能限制阵容人数。
        var weaponsPerUnit = RequirePositive(ruleset, "weaponsPerUnit", path, "ruleset.weaponsPerUnit.invalid", errors);
        var orderSchedulerBudget = RequirePositive(ruleset, "orderSchedulerBudget", path, "ruleset.orderSchedulerBudget.invalid", errors);
        if (cellsPerSide is null || weaponsPerUnit is null || orderSchedulerBudget is null)
        {
            return null;
        }

        return new ContentRuleset(cellsPerSide.Value, cellsPerSide.Value, weaponsPerUnit.Value, orderSchedulerBudget.Value);
    }
}

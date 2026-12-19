using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

/// <summary>
/// Content-level ruleset metadata (structural enumeration only). It is versioned data and
/// never used to hard-code strategy, win-rate or balance formulas into the kernel (R5).
/// </summary>
public sealed record ContentRuleset(
    int CellsPerSide,
    int UnitsPerSide,
    int HandSize,
    int WeaponsPerUnit,
    int OrderSchedulerBudget);

/// <summary>
/// Versioned content pack v2: the R2 character content model plus structural ruleset metadata.
/// Content is data; it carries no executable mechanics and no balance/reward formula (Q5/DG5).
/// </summary>
public sealed record ContentPackV2(
    string ContentVersion,
    CharacterContentPack Pack,
    ContentRuleset Ruleset)
{
    public const string SupportedContentVersion = "2.2.0";

    public string PackId => Pack.PackId;

    public string Version => Pack.Version;

    public ShapeCatalog Shapes => Pack.Shapes;

    public IReadOnlyList<RoleCoreDefinition> Roles => Pack.Roles;

    public IReadOnlyList<ProducerModuleDefinition> Producers => Pack.Producers;

    public IReadOnlyList<WorkbenchModuleDefinition> Workbenches => Pack.Workbenches;

    public IReadOnlyList<OrderModuleDefinition> Orders => Pack.Orders;

    public IReadOnlyList<WeaponCategoryDefinition> WeaponCategories => Pack.WeaponCategories;

    public IReadOnlyList<WeaponDefinition> Weapons => Pack.Weapons;

    public IReadOnlyList<SkillDefinition> Skills => Pack.Skills;

    public IReadOnlyList<RoleKitDefinition> RoleKits => Pack.RoleKits;
}

public sealed record ContentPackV2ParseResult(
    ContentPackV2? Document,
    IReadOnlyList<ContentError> Errors)
{
    public bool Ok => Document is not null && Errors.Count == 0;
}

/// <summary>
/// Deterministic JSON codec for content pack v2. Parsing reports stable, path-addressed
/// error codes (readable missing-module/field errors); serialization and hashing never
/// depend on wall clock, culture, hash-code order or input property order.
/// </summary>
public static class ContentPackV2Codec
{
    public static ContentPackV2ParseResult Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ContentPackV2ParseResult(
                null,
                [new ContentError("content.json.empty", "$", "Content JSON is empty.")]);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        }
        catch (JsonException ex)
        {
            return new ContentPackV2ParseResult(
                null,
                [new ContentError("content.json.malformed", "$", "Invalid JSON: " + ex.Message)]);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new ContentPackV2ParseResult(
                    null,
                    [new ContentError("content.root.notObject", "$", "Content root must be a JSON object.")]);
            }

            var errors = new List<ContentError>();
            var contentVersion = ReadString(root, "contentVersion", "$", errors);
            if (contentVersion is not null
                && !string.Equals(contentVersion, ContentPackV2.SupportedContentVersion, StringComparison.Ordinal))
            {
                errors.Add(new ContentError(
                    "content.version.unsupported",
                    "$.contentVersion",
                    $"Unsupported contentVersion '{contentVersion}'; expected '{ContentPackV2.SupportedContentVersion}'."));
            }

            var packId = ReadString(root, "packId", "$", errors);
            var packVersion = ReadString(root, "version", "$", errors);
            var weaponCategories = ReadWeaponCategories(root, errors);
            var weapons = ReadWeapons(root, errors);
            var skills = ReadSkills(root, errors);
            var shapes = ReadShapeCatalog(root, errors);
            var ruleset = ReadRuleset(root, errors);
            var roles = ReadRoles(root, errors);
            var producers = ReadProducers(root, errors);
            var workbenches = ReadWorkbenches(root, errors);
            var orders = ReadOrders(root, errors);
            var roleKits = ReadRoleKits(root, errors);

            if (errors.Count > 0 || shapes is null || ruleset is null)
            {
                return new ContentPackV2ParseResult(null, errors);
            }

            var pack = new CharacterContentPack(
                packId ?? string.Empty,
                packVersion ?? string.Empty,
                shapes,
                roles,
                producers,
                workbenches,
                orders,
                weaponCategories,
                weapons,
                skills,
                roleKits);
            var parsed = new ContentPackV2(contentVersion ?? string.Empty, pack, ruleset);
            var semantic = ContentValidation.Validate(parsed);
            return new ContentPackV2ParseResult(parsed, semantic);
        }
    }

    public static string Serialize(ContentPackV2 document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
               {
                   Indented = true,
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
               }))
        {
            writer.WriteStartObject();
            writer.WriteString("contentVersion", document.ContentVersion);
            writer.WriteString("packId", document.PackId);
            writer.WriteString("version", document.Version);

            writer.WritePropertyName("weaponCategories");
            writer.WriteStartArray();
            foreach (var category in document.WeaponCategories.OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", category.Id);
                writer.WriteString("name", category.Name);
                if (category.Note is not null)
                {
                    writer.WriteString("note", category.Note);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("weapons");
            writer.WriteStartArray();
            foreach (var weapon in document.Weapons.OrderBy(w => w.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", weapon.Id);
                writer.WriteString("name", weapon.Name);
                writer.WriteString("category", weapon.Category);
                writer.WriteNumber("hitCount", weapon.HitCount);
                writer.WriteNumber("damagePerHit", weapon.DamagePerHit);
                writer.WriteNumber("range", weapon.Range);
                writer.WriteString("targetMode", weapon.TargetMode.ToString());
                writer.WriteNumber("tickModifier", weapon.TickModifier);
                writer.WriteString("weight", weapon.Weight);
                if (weapon.Note is not null)
                {
                    writer.WriteString("note", weapon.Note);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("skills");
            writer.WriteStartArray();
            foreach (var skill in document.Skills.OrderBy(s => s.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", skill.Id);
                writer.WriteString("name", skill.Name);
                writer.WriteString("category", skill.Category);
                writer.WriteString("effect", skill.Effect.ToString());
                writer.WriteString("targetSide", skill.TargetSide.ToString());
                writer.WriteString("targetMode", skill.TargetMode.ToString());
                writer.WriteNumber("range", skill.Range);
                writer.WriteNumber("value", skill.Value);
                writer.WriteNumber("maxTargets", skill.MaxTargets);
                writer.WriteBoolean("allowSelf", skill.AllowSelf);
                if (skill.Note is not null)
                {
                    writer.WriteString("note", skill.Note);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("shapeCatalog");
            writer.WriteStartObject();
            writer.WriteNumber("version", document.Shapes.Version);
            writer.WritePropertyName("shapes");
            writer.WriteStartArray();
            foreach (var shape in document.Shapes.Shapes)
            {
                writer.WriteStartObject();
                writer.WriteString("id", shape.Id.Value);
                writer.WriteString("name", shape.Name);
                writer.WriteString("symbol", shape.Symbol);
                writer.WriteString("color", shape.Color);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WritePropertyName("roleKits");
            writer.WriteStartArray();
            foreach (var kit in document.RoleKits.OrderBy(k => k.RoleId, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("roleId", kit.RoleId);
                writer.WriteString("producerId", kit.ProducerId);
                writer.WriteString("workbenchId", kit.WorkbenchId);
                writer.WriteString("orderId", kit.OrderId);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("ruleset");
            writer.WriteStartObject();
            writer.WriteNumber("cellsPerSide", document.Ruleset.CellsPerSide);
            writer.WriteNumber("unitsPerSide", document.Ruleset.UnitsPerSide);
            writer.WriteNumber("handSize", document.Ruleset.HandSize);
            writer.WriteNumber("weaponsPerUnit", document.Ruleset.WeaponsPerUnit);
            writer.WriteNumber("orderSchedulerBudget", document.Ruleset.OrderSchedulerBudget);
            writer.WriteEndObject();

            writer.WritePropertyName("roles");
            writer.WriteStartArray();
            foreach (var role in document.Roles.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", role.Id);
                writer.WriteString("name", role.Name);
                writer.WriteString("persona", role.Persona);
                writer.WriteNumber("maxHp", role.MaxHp);
                writer.WriteNumber("baseTick", role.BaseTick);
                writer.WritePropertyName("weaponCategories");
                writer.WriteStartArray();
                foreach (var category in role.WeaponCategories)
                {
                    writer.WriteStringValue(category);
                }

                writer.WriteEndArray();
                writer.WriteString("shape", role.Shape.Value);
                writer.WriteString("liquid", role.Liquid.ToString());
                writer.WriteNumber("resourceZoneInitialCapacity", role.ResourceZoneInitialCapacity);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("producers");
            writer.WriteStartArray();
            foreach (var producer in document.Producers.OrderBy(p => p.DefinitionId, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("definitionId", producer.DefinitionId);
                writer.WriteNumber("intervalTicks", producer.IntervalTicks);
                writer.WriteString("outputKind", producer.OutputKind.ToString());
                writer.WriteNumber("amountPerCycle", producer.AmountPerCycle);
                writer.WriteNumber("bufferCapacity", producer.BufferCapacity);
                if (producer.Shape is ShapeId shape)
                {
                    writer.WriteString("shape", shape.Value);
                }
                else
                {
                    writer.WriteNull("shape");
                }

                writer.WriteString("liquid", producer.Liquid.ToString());
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("workbenches");
            writer.WriteStartArray();
            foreach (var workbench in document.Workbenches.OrderBy(w => w.DefinitionId, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("definitionId", workbench.DefinitionId);
                writer.WriteString("slot", workbench.Slot.ToString());
                writer.WriteNumber("jarCapacity", workbench.JarCapacity);
                writer.WriteNumber("liquidCapacity", workbench.LiquidCapacity);
                WriteStringArray(writer, "mainShapes", workbench.MainShapes.Select(s => s.Value));
                WriteStringArray(writer, "extraShapes", workbench.ExtraShapes.Select(s => s.Value));
                WriteStringArray(writer, "acceptedLiquids", workbench.AcceptedLiquids.Select(l => l.ToString()));
                writer.WriteString("storedLiquidType", workbench.StoredLiquidType.ToString());
                writer.WriteNumber("storedLiquidCount", workbench.StoredLiquidCount);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("orders");
            writer.WriteStartArray();
            foreach (var order in document.Orders.OrderBy(o => o.DefinitionId, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("definitionId", order.DefinitionId);
                writer.WriteString("type", order.Type.ToString());
                writer.WritePropertyName("requirements");
                writer.WriteStartArray();
                foreach (var requirement in order.Requirements
                             .OrderBy(r => r.Shape.Value, StringComparer.Ordinal)
                             .ThenBy(r => r.Liquid))
                {
                    writer.WriteStartObject();
                    writer.WriteString("shape", requirement.Shape.Value);
                    writer.WriteString("liquid", requirement.Liquid.ToString());
                    writer.WriteNumber("count", requirement.Count);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteNumber("difficulty", order.Difficulty);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Canonical SHA-256 (lowercase hex) over the normalized serialization.</summary>
    public static string ComputeHash(ContentPackV2 document)
    {
        var canonical = Serialize(document);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    // ---- parsing -------------------------------------------------------------------------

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
        var unitsPerSide = RequirePositive(ruleset, "unitsPerSide", path, "ruleset.unitsPerSide.invalid", errors);
        var handSize = RequirePositive(ruleset, "handSize", path, "ruleset.handSize.invalid", errors);
        var weaponsPerUnit = RequirePositive(ruleset, "weaponsPerUnit", path, "ruleset.weaponsPerUnit.invalid", errors);
        var orderSchedulerBudget = RequirePositive(ruleset, "orderSchedulerBudget", path, "ruleset.orderSchedulerBudget.invalid", errors);
        if (cellsPerSide is null || unitsPerSide is null || handSize is null || weaponsPerUnit is null || orderSchedulerBudget is null)
        {
            return null;
        }

        if (unitsPerSide.Value > cellsPerSide.Value)
        {
            errors.Add(new ContentError("ruleset.unitsPerSide.exceedsCells", path + ".unitsPerSide", "UnitsPerSide must not exceed CellsPerSide."));
            return null;
        }

        return new ContentRuleset(cellsPerSide.Value, unitsPerSide.Value, handSize.Value, weaponsPerUnit.Value, orderSchedulerBudget.Value);
    }

    private static List<WeaponCategoryDefinition> ReadWeaponCategories(JsonElement root, List<ContentError> errors)
    {
        var result = new List<WeaponCategoryDefinition>();
        var array = ReadArray(root, "weaponCategories", "$", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.weaponCategories[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Weapon category definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            if (id is not null && name is not null)
            {
                result.Add(new WeaponCategoryDefinition(id, name, note));
            }

            index++;
        }

        return result;
    }

    private static List<WeaponDefinition> ReadWeapons(JsonElement root, List<ContentError> errors)
    {
        var result = new List<WeaponDefinition>();
        var array = ReadArray(root, "weapons", "$", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.weapons[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Weapon definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var category = ReadString(item, "category", path, errors);
            var hitCount = ReadInt(item, "hitCount", path, errors);
            var damagePerHit = ReadInt(item, "damagePerHit", path, errors);
            var range = ReadInt(item, "range", path, errors);
            var targetModeText = ReadString(item, "targetMode", path, errors);
            var tickModifier = ReadInt(item, "tickModifier", path, errors);
            var weight = ReadString(item, "weight", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            var targetMode = ParseEnum<WeaponTargetMode>(
                targetModeText, "weapon.targetMode.invalid", path + ".targetMode", errors);
            if (id is null || name is null || category is null || hitCount is null || damagePerHit is null
                || range is null || tickModifier is null || weight is null
                || (targetModeText is not null && targetMode is null))
            {
                index++;
                continue;
            }

            result.Add(new WeaponDefinition(
                id,
                name,
                category,
                hitCount.Value,
                damagePerHit.Value,
                range.Value,
                targetMode ?? WeaponTargetMode.Single,
                tickModifier.Value,
                weight,
                note));
            index++;
        }

        return result;
    }

    private static List<SkillDefinition> ReadSkills(JsonElement root, List<ContentError> errors)
    {
        var result = new List<SkillDefinition>();
        var array = ReadArray(root, "skills", "$", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.skills[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Skill definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var category = ReadString(item, "category", path, errors);
            var effectText = ReadString(item, "effect", path, errors);
            var sideText = ReadString(item, "targetSide", path, errors);
            var targetModeText = ReadString(item, "targetMode", path, errors);
            var range = ReadInt(item, "range", path, errors);
            var value = ReadInt(item, "value", path, errors);
            var maxTargets = ReadInt(item, "maxTargets", path, errors);
            var allowSelf = ReadBool(item, "allowSelf", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            var effect = ParseEnum<SkillEffect>(effectText, "skill.effect.invalid", path + ".effect", errors);
            var side = ParseEnum<SkillTargetSide>(sideText, "skill.targetSide.invalid", path + ".targetSide", errors);
            var targetMode = ParseEnum<WeaponTargetMode>(
                targetModeText, "skill.targetMode.invalid", path + ".targetMode", errors);
            if (id is null || name is null || category is null || range is null || value is null
                || maxTargets is null || allowSelf is null
                || (effectText is not null && effect is null)
                || (sideText is not null && side is null)
                || (targetModeText is not null && targetMode is null))
            {
                index++;
                continue;
            }

            result.Add(new SkillDefinition(
                id,
                name,
                category,
                effect ?? SkillEffect.Damage,
                side ?? SkillTargetSide.Enemy,
                targetMode ?? WeaponTargetMode.Single,
                range.Value,
                value.Value,
                maxTargets.Value,
                allowSelf.Value,
                note));
            index++;
        }

        return result;
    }

    private static List<RoleCoreDefinition> ReadRoles(JsonElement root, List<ContentError> errors)
    {
        var result = new List<RoleCoreDefinition>();
        var array = ReadNonEmptyArray(root, "roles", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.roles[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Role definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var persona = ReadString(item, "persona", path, errors);
            var maxHp = ReadInt(item, "maxHp", path, errors);
            var baseTick = ReadInt(item, "baseTick", path, errors);
            var categories = ReadStringArray(item, "weaponCategories", path, errors);
            var shape = ReadString(item, "shape", path, errors);
            var liquidText = ReadString(item, "liquid", path, errors);
            var capacity = ReadInt(item, "resourceZoneInitialCapacity", path, errors);
            var liquid = ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".liquid", errors);
            if (id is null || name is null || persona is null || maxHp is null || baseTick is null || categories is null
                || shape is null || capacity is null || (liquidText is not null && liquid is null))
            {
                index++;
                continue;
            }

            result.Add(new RoleCoreDefinition(
                id,
                name,
                maxHp.Value,
                baseTick.Value,
                categories,
                new ShapeId(shape),
                liquid ?? LiquidKind.Empty,
                capacity.Value,
                persona));
            index++;
        }

        return result;
    }

    private static List<ProducerModuleDefinition> ReadProducers(JsonElement root, List<ContentError> errors)
    {
        var result = new List<ProducerModuleDefinition>();
        var array = ReadNonEmptyArray(root, "producers", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.producers[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Producer definition must be an object."));
                index++;
                continue;
            }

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
                index++;
                continue;
            }

            result.Add(new ProducerModuleDefinition(
                id,
                interval.Value,
                outputKind ?? ProducerOutputKind.Liquid,
                amount.Value,
                buffer.Value,
                shapeText is null ? null : new ShapeId(shapeText),
                liquid ?? LiquidKind.Empty));
            index++;
        }

        return result;
    }

    private static List<WorkbenchModuleDefinition> ReadWorkbenches(JsonElement root, List<ContentError> errors)
    {
        var result = new List<WorkbenchModuleDefinition>();
        var array = ReadNonEmptyArray(root, "workbenches", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.workbenches[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Workbench definition must be an object."));
                index++;
                continue;
            }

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
                index++;
                continue;
            }

            result.Add(new WorkbenchModuleDefinition(
                id,
                slot ?? WorkbenchSlot.Main,
                jarCapacity.Value,
                liquidCapacity.Value,
                mainShapes.Select(s => new ShapeId(s)).ToArray(),
                extraShapes.Select(s => new ShapeId(s)).ToArray(),
                accepted ?? [],
                stored ?? LiquidKind.Empty,
                storedCount.Value));
            index++;
        }

        return result;
    }

    private static List<OrderModuleDefinition> ReadOrders(JsonElement root, List<ContentError> errors)
    {
        var result = new List<OrderModuleDefinition>();
        var array = ReadNonEmptyArray(root, "orders", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.orders[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Order definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "definitionId", path, errors);
            var typeText = ReadString(item, "type", path, errors);
            var type = ParseEnum<OrderType>(typeText, "order.type.invalid", path + ".type", errors);
            var difficultyElementMissing = !item.TryGetProperty("difficulty", out var difficultyElement);
            int? difficulty = 0;
            if (!difficultyElementMissing)
            {
                if (difficultyElement.ValueKind != JsonValueKind.Number || !difficultyElement.TryGetInt32(out var difficultyValue))
                {
                    errors.Add(new ContentError("content.field.type", path + ".difficulty", "Property 'difficulty' must be an integer."));
                    difficulty = null;
                }
                else
                {
                    difficulty = difficultyValue;
                }
            }

            var requirementsElement = ReadArray(item, "requirements", path, errors);
            var requirements = new List<OrderRequirement>();
            var requirementsOk = requirementsElement is JsonElement reqArray;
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

            if (id is null || requirementsElement is null || !requirementsOk || difficulty is null
                || (typeText is not null && type is null))
            {
                index++;
                continue;
            }

            result.Add(new OrderModuleDefinition(id, type ?? OrderType.A, requirements, difficulty.Value));
            index++;
        }

        return result;
    }

    private static List<RoleKitDefinition> ReadRoleKits(JsonElement root, List<ContentError> errors)
    {
        var result = new List<RoleKitDefinition>();
        var array = ReadNonEmptyArray(root, "roleKits", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.roleKits[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Role kit definition must be an object."));
                index++;
                continue;
            }

            var roleId = ReadString(item, "roleId", path, errors);
            var producerId = ReadString(item, "producerId", path, errors);
            var workbenchId = ReadString(item, "workbenchId", path, errors);
            var orderId = ReadString(item, "orderId", path, errors);
            if (roleId is not null && producerId is not null && workbenchId is not null && orderId is not null)
            {
                result.Add(new RoleKitDefinition(roleId, producerId, workbenchId, orderId));
            }

            index++;
        }

        return result;
    }

    // ---- JSON helpers --------------------------------------------------------------------

    private static JsonElement? ReadObject(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be an object."));
            return null;
        }

        return value;
    }

    private static JsonElement? ReadArray(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be an array."));
            return null;
        }

        return value;
    }

    private static JsonElement? ReadNonEmptyArray(JsonElement obj, string name, string parentPath, string emptyCode, List<ContentError> errors)
    {
        var array = ReadArray(obj, name, parentPath, errors);
        if (array is not JsonElement value)
        {
            return null;
        }

        if (value.GetArrayLength() == 0)
        {
            errors.Add(new ContentError(emptyCode, $"{parentPath}.{name}", $"Section '{name}' must contain at least one definition."));
            return null;
        }

        return value;
    }

    private static string? ReadString(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be a string."));
            return null;
        }

        return value.GetString() ?? string.Empty;
    }

    private static string? ReadNullableString(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be a string or null."));
            return null;
        }

        return value.GetString() ?? string.Empty;
    }

    private static int? ReadInt(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be an integer."));
            return null;
        }

        return parsed;
    }

    private static bool? ReadBool(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be a boolean."));
            return null;
        }

        return value.GetBoolean();
    }

    private static int? RequirePositive(JsonElement obj, string name, string parentPath, string code, List<ContentError> errors)
    {
        var value = ReadInt(obj, name, parentPath, errors);
        if (value is int parsed && parsed <= 0)
        {
            errors.Add(new ContentError(code, $"{parentPath}.{name}", $"Property '{name}' must be positive."));
            return null;
        }

        return value;
    }

    private static string[]? ReadStringArray(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        var array = ReadArray(obj, name, parentPath, errors);
        if (array is not JsonElement value)
        {
            return null;
        }

        var items = new List<string>();
        var index = 0;
        var ok = true;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}[{index}]", $"Items of '{name}' must be strings."));
                ok = false;
            }
            else
            {
                items.Add(item.GetString() ?? string.Empty);
            }

            index++;
        }

        return ok ? items.ToArray() : null;
    }

    private static TEnum? ParseEnum<TEnum>(string? text, string code, string path, List<ContentError> errors)
        where TEnum : struct, Enum
    {
        if (text is null)
        {
            return null;
        }

        if (!Enum.TryParse<TEnum>(text, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
        {
            errors.Add(new ContentError(code, path, $"Unsupported value '{text}'."));
            return null;
        }

        return parsed;
    }

    private static TEnum[]? ParseEnumArray<TEnum>(string[]? texts, string code, string path, List<ContentError> errors)
        where TEnum : struct, Enum
    {
        if (texts is null)
        {
            return null;
        }

        var result = new TEnum[texts.Length];
        var ok = true;
        for (var i = 0; i < texts.Length; i++)
        {
            var parsed = ParseEnum<TEnum>(texts[i], code, $"{path}[{i}]", errors);
            if (parsed is TEnum value)
            {
                result[i] = value;
            }
            else
            {
                ok = false;
            }
        }

        return ok ? result : null;
    }

    private static void WriteStringArray(Utf8JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }
}

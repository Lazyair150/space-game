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
    // Legacy v2 alias, always derived from CellsPerSide. Never a roster-size authority.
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
    public const string SupportedContentVersion = "2.7.0";

    public string PackId => Pack.PackId;

    public string Version => Pack.Version;

    public ShapeCatalog Shapes => Pack.Shapes;

    public IReadOnlyList<RoleCoreDefinition> Roles => Pack.Roles;

    public IReadOnlyList<WeaponCategoryDefinition> WeaponCategories => Pack.WeaponCategories;

    public IReadOnlyList<WeaponDefinition> Weapons => Pack.Weapons;

    public IReadOnlyList<SkillDefinition> Skills => Pack.Skills;

    public IReadOnlyList<ProducerModuleDefinition> ProducerLibrary => Pack.ProducerLibrary ?? [];

    public IReadOnlyList<WorkbenchModuleDefinition> WorkbenchLibrary => Pack.WorkbenchLibrary ?? [];

    public IReadOnlyList<OrderModuleDefinition> OrderLibrary => Pack.OrderLibrary ?? [];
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
            var producers = ReadProducerLibrary(root, errors);
            var workbenches = ReadWorkbenchLibrary(root, errors);
            var orders = ReadOrderLibrary(root, errors);
            var hasLibraries = producers is not null && workbenches is not null && orders is not null;
            var roles = hasLibraries
                ? ReadLibraryRoles(root, producers!, workbenches!, orders!, errors)
                : ReadRoles(root, errors);

            if (errors.Count > 0 || shapes is null || ruleset is null)
            {
                return new ContentPackV2ParseResult(null, errors);
            }

            var pack = new CharacterContentPack(
                packId ?? string.Empty,
                packVersion ?? string.Empty,
                shapes,
                roles,
                weaponCategories,
                weapons,
                skills,
                producers,
                workbenches,
                orders);
            var parsed = FreezeSnapshot(new ContentPackV2(contentVersion ?? string.Empty, pack, ruleset));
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
                if (weapon.DefaultSkillIds is not null)
                    WriteStringArray(writer, "defaultSkillIds", weapon.DefaultSkillIds);
                if (weapon.DefaultSkillOrderPlans is not null)
                    WriteSkillOrderPlanGrants(writer, "defaultSkillOrderPlans", weapon.DefaultSkillOrderPlans);
                writer.WriteNumber("skillSlotCapacity", weapon.SkillSlotCapacity);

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
                writer.WriteString("kind", skill.Kind.ToString());
                writer.WriteNumber("defaultLevel", skill.DefaultLevel);
                writer.WriteNumber("inventoryCopies", skill.InventoryCopies);
                if (skill.Note is not null)
                {
                    writer.WriteString("note", skill.Note);
                }
                if (skill.PowerTiers is not null)
                {
                    writer.WritePropertyName("powerTiers");
                    writer.WriteStartArray();
                    foreach (var tier in skill.PowerTiers.OrderBy(t => t.Difficulty))
                    {
                        writer.WriteStartObject();
                        writer.WriteNumber("difficulty", tier.Difficulty);
                        writer.WriteNumber("value", tier.Value);
                        writer.WriteNumber("maxTargets", tier.MaxTargets);
                        writer.WriteNumber("minimumTotalJars", tier.MinimumTotalJars);
                        if (tier.EffectProfile is { } profile)
                        {
                            writer.WritePropertyName("effectProfile");
                            writer.WriteStartObject();
                            if (profile.EffectMultiplier is decimal multiplier) writer.WriteNumber("effectMultiplier", multiplier);
                            if (profile.Value is int effectValue) writer.WriteNumber("value", effectValue);
                            if (profile.Range is int range) writer.WriteNumber("range", range);
                            if (profile.MaxTargets is int maxTargets) writer.WriteNumber("maxTargets", maxTargets);
                            if (profile.Effect is SkillEffect effect) writer.WriteString("effect", effect.ToString());
                            if (profile.TargetSide is SkillTargetSide side) writer.WriteString("targetSide", side.ToString());
                            if (profile.TargetMode is WeaponTargetMode targetMode) writer.WriteString("targetMode", targetMode.ToString());
                            if (profile.AllowSelf is bool allowSelf) writer.WriteBoolean("allowSelf", allowSelf);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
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

            writer.WritePropertyName("ruleset");
            writer.WriteStartObject();
            writer.WriteNumber("cellsPerSide", document.Ruleset.CellsPerSide);
            if (document.Pack.ProducerLibrary is null)
            {
            writer.WriteNumber("unitsPerSide", document.Ruleset.CellsPerSide);
            }
            writer.WriteNumber("handSize", document.Ruleset.HandSize);
            writer.WriteNumber("weaponsPerUnit", document.Ruleset.WeaponsPerUnit);
            writer.WriteNumber("orderSchedulerBudget", document.Ruleset.OrderSchedulerBudget);
            writer.WriteEndObject();

            if (document.Pack.ProducerLibrary is not null && document.Pack.WorkbenchLibrary is not null
                && document.Pack.OrderLibrary is not null)
            {
                writer.WritePropertyName("producers");
                writer.WriteStartArray();
                foreach (var producer in document.ProducerLibrary.OrderBy(p => p.DefinitionId, StringComparer.Ordinal))
                {
                    WriteProducerModule(writer, producer);
                }
                writer.WriteEndArray();
                writer.WritePropertyName("workbenches");
                writer.WriteStartArray();
                foreach (var workbench in document.WorkbenchLibrary.OrderBy(w => w.DefinitionId, StringComparer.Ordinal))
                {
                    WriteWorkbenchModule(writer, workbench);
                }
                writer.WriteEndArray();
                writer.WritePropertyName("orders");
                writer.WriteStartArray();
                foreach (var order in document.OrderLibrary.OrderBy(o => o.DefinitionId, StringComparer.Ordinal))
                {
                    WriteOrderModule(writer, order);
                }
                writer.WriteEndArray();
            }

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
                if (role.DefaultSkillIds is not null)
                    WriteStringArray(writer, "defaultSkillIds", role.DefaultSkillIds);
                if (role.DefaultSkillOrderPlans is not null)
                    WriteSkillOrderPlanGrants(writer, "defaultSkillOrderPlans", role.DefaultSkillOrderPlans);
                writer.WriteNumber("skillSlotCapacity", role.SkillSlotCapacity);
                writer.WritePropertyName("world");
                if (document.Pack.ProducerLibrary is not null)
                {
                    WriteRoleIntrinsic(writer, role.World);
                }
                else
                {
                    WriteRoleWorld(writer, role.World);
                }

                if (role.Defaults is not null && document.Pack.ProducerLibrary is not null)
                {
                    writer.WritePropertyName("defaults");
                    writer.WriteStartObject();
                    writer.WritePropertyName("producerIds");
                    writer.WriteStartArray();
                    foreach (var producerId in role.Defaults.ProducerIds)
                    {
                        writer.WriteStringValue(producerId);
                    }
                    writer.WriteEndArray();
                    // Compatibility alias for older readers; the ordered list above is canonical.
                    writer.WriteString("producerId", role.Defaults.ProducerId);
                    writer.WriteString("workbenchId", role.Defaults.WorkbenchId);
                    writer.WriteString("orderId", role.Defaults.OrderId);
                    writer.WriteString("currentWeaponId", role.Defaults.CurrentWeaponId);
                    writer.WriteString("reserveWeaponId", role.Defaults.ReserveWeaponId);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteRoleWorld(Utf8JsonWriter writer, RoleWorldConstructDefinition world)
    {
        writer.WriteStartObject();
        WriteRoleIntrinsicFields(writer, world);
        writer.WritePropertyName("producer");
        WriteProducerModule(writer, world.Producer);
        writer.WritePropertyName("workbench");
        WriteWorkbenchModule(writer, world.Workbench);
        writer.WritePropertyName("order");
        WriteOrderModule(writer, world.Order);
        writer.WriteEndObject();
    }

    private static void WriteRoleIntrinsic(Utf8JsonWriter writer, RoleWorldConstructDefinition world)
    {
        writer.WriteStartObject();
        WriteRoleIntrinsicFields(writer, world);
        writer.WriteEndObject();
    }

    private static void WriteRoleIntrinsicFields(Utf8JsonWriter writer, RoleWorldConstructDefinition world)
    {
        writer.WriteString("shape", world.Shape.Value);
        writer.WriteString("liquid", world.Liquid.ToString());
        writer.WriteNumber("resourceZoneInitialCapacity", world.ResourceZoneInitialCapacity);
    }

    private static void WriteProducerModule(Utf8JsonWriter writer, ProducerModuleDefinition producer)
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

    private static void WriteWorkbenchModule(Utf8JsonWriter writer, WorkbenchModuleDefinition workbench)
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

    private static void WriteOrderModule(Utf8JsonWriter writer, OrderModuleDefinition order)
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
        // SkillId is a legacy migration field. New content binds orders to owned
        // SkillInstances through explicit skill-order-plan grants.
        if (order.SkillId is not null)
            writer.WriteString("skillId", order.SkillId);
        writer.WriteEndObject();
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
        // v2.5: unitsPerSide, if present, is a read-only legacy alias. The canonical value below
        // is always derived from cellsPerSide, so an older value can never cap the roster.
        var handSize = RequirePositive(ruleset, "handSize", path, "ruleset.handSize.invalid", errors);
        var weaponsPerUnit = RequirePositive(ruleset, "weaponsPerUnit", path, "ruleset.weaponsPerUnit.invalid", errors);
        var orderSchedulerBudget = RequirePositive(ruleset, "orderSchedulerBudget", path, "ruleset.orderSchedulerBudget.invalid", errors);
        if (cellsPerSide is null || handSize is null || weaponsPerUnit is null || orderSchedulerBudget is null)
        {
            return null;
        }

        return new ContentRuleset(cellsPerSide.Value, cellsPerSide.Value, handSize.Value, weaponsPerUnit.Value, orderSchedulerBudget.Value);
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
            var defaultSkillIds = item.TryGetProperty("defaultSkillIds", out _)
                ? ReadStringArray(item, "defaultSkillIds", path, errors)
                : [];
            var defaultSkillOrderPlans = ReadSkillOrderPlanGrants(item, "defaultSkillOrderPlans", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var targetMode = ParseEnum<WeaponTargetMode>(
                targetModeText, "weapon.targetMode.invalid", path + ".targetMode", errors);
            if (id is null || name is null || category is null || hitCount is null || damagePerHit is null
                || range is null || tickModifier is null || weight is null || skillSlotCapacity is null
                || skillSlotCapacity < 0 || (targetModeText is not null && targetMode is null))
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
                note,
                defaultSkillIds,
                defaultSkillOrderPlans,
                skillSlotCapacity.Value));
            index++;
        }

        return result;
    }

    private static void WriteSkillOrderPlanGrants(
        Utf8JsonWriter writer,
        string propertyName,
        IReadOnlyList<SkillOrderPlanGrantDefinition> grants)
    {
        writer.WritePropertyName(propertyName);
        writer.WriteStartArray();
        foreach (var grant in grants.OrderBy(item => item.SkillDefinitionId, StringComparer.Ordinal)
                     .ThenBy(item => item.Id, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("skillDefinitionId", grant.SkillDefinitionId);
            writer.WriteString("id", grant.Id);
            writer.WriteString("orderDefinitionId", grant.OrderDefinitionId);
            writer.WriteNumber("difficulty", grant.Difficulty);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static IReadOnlyList<SkillOrderPlanGrantDefinition>? ReadSkillOrderPlanGrants(
        JsonElement owner,
        string propertyName,
        string path,
        List<ContentError> errors)
    {
        if (!owner.TryGetProperty(propertyName, out var array)) return null;
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + "." + propertyName, $"Property '{propertyName}' must be an array."));
            return null;
        }

        var result = new List<SkillOrderPlanGrantDefinition>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var grantPath = $"{path}.{propertyName}[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", grantPath, "Skill order-plan grant must be an object."));
                index++;
                continue;
            }

            var skillDefinitionId = ReadString(item, "skillDefinitionId", grantPath, errors);
            var id = ReadString(item, "id", grantPath, errors);
            var orderDefinitionId = ReadString(item, "orderDefinitionId", grantPath, errors);
            var difficulty = ReadInt(item, "difficulty", grantPath, errors);
            if (skillDefinitionId is not null && id is not null && orderDefinitionId is not null && difficulty is int d)
                result.Add(new SkillOrderPlanGrantDefinition(skillDefinitionId, id, orderDefinitionId, d));
            index++;
        }
        return result;
    }

    private static IReadOnlyList<SkillPowerTierDefinition>? ReadSkillPowerTiers(
        JsonElement skill, string path, List<ContentError> errors)
    {
        if (!skill.TryGetProperty("powerTiers", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + ".powerTiers", "Property 'powerTiers' must be an array."));
            return null;
        }

        var result = new List<SkillPowerTierDefinition>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var tierPath = $"{path}.powerTiers[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", tierPath, "Skill power tier must be an object."));
                index++;
                continue;
            }
            var difficulty = ReadInt(item, "difficulty", tierPath, errors);
            var value = ReadInt(item, "value", tierPath, errors);
            var maxTargets = ReadInt(item, "maxTargets", tierPath, errors);
            var minimumTotalJars = item.TryGetProperty("minimumTotalJars", out _)
                ? ReadInt(item, "minimumTotalJars", tierPath, errors)
                : 1;
            var effectProfile = ReadSkillEffectProfile(item, tierPath, errors);
            if (difficulty is int d && value is int v && maxTargets is int m && minimumTotalJars is int jars)
                result.Add(new SkillPowerTierDefinition(d, v, m, jars, effectProfile));
            index++;
        }
        return result;
    }

    private static SkillEffectProfileDefinition? ReadSkillEffectProfile(
        JsonElement tier, string tierPath, List<ContentError> errors)
    {
        if (!tier.TryGetProperty("effectProfile", out var profile))
            return null;
        if (profile.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ContentError("content.field.type", tierPath + ".effectProfile", "Property 'effectProfile' must be an object."));
            return null;
        }
        decimal? multiplier = null;
        if (profile.TryGetProperty("effectMultiplier", out var multiplierElement))
        {
            if (multiplierElement.ValueKind == JsonValueKind.Number && multiplierElement.TryGetDecimal(out var parsed))
                multiplier = parsed;
            else
                errors.Add(new ContentError("content.field.type", tierPath + ".effectProfile.effectMultiplier", "Effect multiplier must be a decimal number."));
        }
        var value = ReadOptionalInt(profile, "value", tierPath + ".effectProfile", errors);
        var range = ReadOptionalInt(profile, "range", tierPath + ".effectProfile", errors);
        var maxTargets = ReadOptionalInt(profile, "maxTargets", tierPath + ".effectProfile", errors);
        var allowSelf = ReadOptionalBool(profile, "allowSelf", tierPath + ".effectProfile", errors);
        var effectText = ReadNullableString(profile, "effect", tierPath + ".effectProfile", errors);
        var sideText = ReadNullableString(profile, "targetSide", tierPath + ".effectProfile", errors);
        var targetModeText = ReadNullableString(profile, "targetMode", tierPath + ".effectProfile", errors);
        var effect = ParseEnum<SkillEffect>(effectText, "skill.effect.invalid", tierPath + ".effectProfile.effect", errors);
        var side = ParseEnum<SkillTargetSide>(sideText, "skill.targetSide.invalid", tierPath + ".effectProfile.targetSide", errors);
        var targetMode = ParseEnum<WeaponTargetMode>(targetModeText, "skill.targetMode.invalid", tierPath + ".effectProfile.targetMode", errors);
        return new SkillEffectProfileDefinition(multiplier, value, range, maxTargets, effect, side, targetMode, allowSelf);
    }

    private static int? ReadOptionalInt(JsonElement obj, string name, string path, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed)) return parsed;
        errors.Add(new ContentError("content.field.type", path + "." + name, $"Property '{name}' must be an integer or null."));
        return null;
    }

    private static bool? ReadOptionalBool(JsonElement obj, string name, string path, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        errors.Add(new ContentError("content.field.type", path + "." + name, $"Property '{name}' must be a boolean or null."));
        return null;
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
            var powerTiers = ReadSkillPowerTiers(item, path, errors);
            var kindText = ReadNullableString(item, "kind", path, errors);
            var kind = ParseEnum<SkillKind>(kindText, "skill.kind.invalid", path + ".kind", errors);
            var defaultLevel = item.TryGetProperty("defaultLevel", out _)
                ? ReadInt(item, "defaultLevel", path, errors)
                : 1;
            var inventoryCopies = item.TryGetProperty("inventoryCopies", out _)
                ? ReadInt(item, "inventoryCopies", path, errors)
                : 1;
            var effect = ParseEnum<SkillEffect>(effectText, "skill.effect.invalid", path + ".effect", errors);
            var side = ParseEnum<SkillTargetSide>(sideText, "skill.targetSide.invalid", path + ".targetSide", errors);
            var targetMode = ParseEnum<WeaponTargetMode>(
                targetModeText, "skill.targetMode.invalid", path + ".targetMode", errors);
            if (id is null || name is null || category is null || range is null || value is null
                || maxTargets is null || allowSelf is null || defaultLevel is null || defaultLevel < 1
                || inventoryCopies is null || inventoryCopies < 1
                || (kindText is not null && kind is null)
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
                note,
                powerTiers,
                kind ?? SkillKind.Weapon,
                defaultLevel.Value,
                inventoryCopies.Value));
            index++;
        }

        return result;
    }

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

    private static List<RoleCoreDefinition> ReadLibraryRoles(
        JsonElement root,
        IReadOnlyList<ProducerModuleDefinition> producers,
        IReadOnlyList<WorkbenchModuleDefinition> workbenches,
        IReadOnlyList<OrderModuleDefinition> orders,
        List<ContentError> errors)
    {
        var result = new List<RoleCoreDefinition>();
        var array = ReadNonEmptyArray(root, "roles", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }
        var producerIndex = producers.GroupBy(p => p.DefinitionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var workbenchIndex = workbenches.GroupBy(w => w.DefinitionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var orderIndex = orders.GroupBy(o => o.DefinitionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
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
            var defaultSkillIds = item.TryGetProperty("defaultSkillIds", out _)
                ? ReadStringArray(item, "defaultSkillIds", path, errors)
                : [];
            var defaultSkillOrderPlans = ReadSkillOrderPlanGrants(item, "defaultSkillOrderPlans", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var worldElement = ReadObject(item, "world", path, errors);
            var shape = worldElement is JsonElement worldShape ? ReadString(worldShape, "shape", path + ".world", errors) : null;
            var liquidText = worldElement is JsonElement worldLiquid ? ReadString(worldLiquid, "liquid", path + ".world", errors) : null;
            var liquid = ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".world.liquid", errors);
            var capacity = worldElement is JsonElement worldCapacity ? ReadInt(worldCapacity, "resourceZoneInitialCapacity", path + ".world", errors) : null;
            var defsElement = ReadObject(item, "defaults", path, errors);
            if (defsElement is not JsonElement defs || id is null || name is null || persona is null || maxHp is null
                || baseTick is null || categories is null || shape is null || liquid is null || capacity is null
                || skillSlotCapacity is null || skillSlotCapacity < 0)
            {
                index++;
                continue;
            }
            var defsPath = path + ".defaults";
            var producerIds = ReadDefaultProducerIds(defs, defsPath, errors);
            var workbenchId = ReadString(defs, "workbenchId", defsPath, errors);
            var orderId = ReadString(defs, "orderId", defsPath, errors);
            var currentWeapon = ReadString(defs, "currentWeaponId", defsPath, errors);
            var reserveWeapon = ReadString(defs, "reserveWeaponId", defsPath, errors);
            if (producerIds is null || workbenchId is null || orderId is null || currentWeapon is null || reserveWeapon is null)
            {
                index++;
                continue;
            }
            if (producerIds.Count == 0)
            {
                errors.Add(new ContentError("role.default.producer.missing", defsPath + ".producerIds", "At least one default producer is required."));
                index++;
                continue;
            }
            if (!producerIndex.TryGetValue(producerIds[0], out var producer))
            {
                errors.Add(new ContentError("role.default.producer.unknown", defsPath + ".producerIds[0]", $"Unknown producer '{producerIds[0]}'."));
                index++;
                continue;
            }
            if (!workbenchIndex.TryGetValue(workbenchId, out var workbench))
            {
                errors.Add(new ContentError("role.default.workbench.unknown", defsPath + ".workbenchId", $"Unknown workbench '{workbenchId}'."));
                index++;
                continue;
            }
            if (!orderIndex.TryGetValue(orderId, out var order))
            {
                errors.Add(new ContentError("role.default.order.unknown", defsPath + ".orderId", $"Unknown order '{orderId}'."));
                index++;
                continue;
            }
            // The role's field is the factory normal form of a shared, possibly wider, workbench template.
            var normalizedWorkbench = workbench with
            {
                AcceptedLiquids = [liquid.Value],
                StoredLiquidType = liquid.Value,
                StoredLiquidCount = 0,
            };
            var construct = new RoleWorldConstructDefinition(new ShapeId(shape), liquid.Value, capacity.Value, producer, normalizedWorkbench, order);
            var defaults = new RoleConstructDefaults(producerIds, workbenchId, orderId, currentWeapon, reserveWeapon);
            result.Add(new RoleCoreDefinition(id, name, maxHp.Value, baseTick.Value, categories, construct, persona, defaults, defaultSkillIds, defaultSkillOrderPlans, skillSlotCapacity.Value));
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
            var defaultSkillIds = item.TryGetProperty("defaultSkillIds", out _)
                ? ReadStringArray(item, "defaultSkillIds", path, errors)
                : [];
            var defaultSkillOrderPlans = ReadSkillOrderPlanGrants(item, "defaultSkillOrderPlans", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var world = ReadRoleWorld(item, path, errors);
            if (id is null || name is null || persona is null || maxHp is null || baseTick is null || categories is null
                || skillSlotCapacity is null || skillSlotCapacity < 0 || world is null)
            {
                index++;
                continue;
            }

            result.Add(new RoleCoreDefinition(id, name, maxHp.Value, baseTick.Value, categories, world, persona, DefaultSkillIds: defaultSkillIds, DefaultSkillOrderPlans: defaultSkillOrderPlans, SkillSlotCapacity: skillSlotCapacity.Value));
            index++;
        }

        return result;
    }

    private static RoleWorldConstructDefinition? ReadRoleWorld(JsonElement roleItem, string rolePath, List<ContentError> errors)
    {
        var worldElement = ReadObject(roleItem, "world", rolePath, errors);
        if (worldElement is not JsonElement world)
        {
            return null;
        }

        var path = rolePath + ".world";
        var shape = ReadString(world, "shape", path, errors);
        var liquidText = ReadString(world, "liquid", path, errors);
        var liquid = ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".liquid", errors);
        var capacity = ReadInt(world, "resourceZoneInitialCapacity", path, errors);
        var producer = ReadProducerModule(world, path, errors);
        var workbench = ReadWorkbenchModule(world, path, errors);
        var order = ReadOrderModule(world, path, errors);
        if (shape is null || capacity is null || (liquidText is not null && liquid is null)
            || producer is null || workbench is null || order is null)
        {
            return null;
        }

        return new RoleWorldConstructDefinition(
            new ShapeId(shape),
            liquid ?? LiquidKind.Empty,
            capacity.Value,
            producer,
            workbench,
            order);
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

    private static OrderModuleDefinition? ReadOrderModule(JsonElement world, string worldPath, List<ContentError> errors)
    {
        var orderElement = ReadObject(world, "order", worldPath, errors);
        if (orderElement is not JsonElement item)
        {
            return null;
        }
        return ReadOrderItem(item, worldPath + ".order", errors);
    }

    private static OrderModuleDefinition? ReadOrderItem(JsonElement item, string path, List<ContentError> errors)
    {
        var id = ReadString(item, "definitionId", path, errors);
        var typeText = ReadString(item, "type", path, errors);
        var type = ParseEnum<OrderType>(typeText, "order.type.invalid", path + ".type", errors);
        // Older packs may still carry skillId. It is optional in the current
        // schema because order-to-skill ownership is declared by SkillOrderPlanGrants.
        string? skillId = null;
        if (item.TryGetProperty("skillId", out var skillIdElement))
        {
            if (skillIdElement.ValueKind != JsonValueKind.String)
            {
                errors.Add(new ContentError("order.skill.legacyType", path + ".skillId", "Legacy skillId must be a non-empty string when present."));
            }
            else
            {
                skillId = skillIdElement.GetString();
                if (string.IsNullOrWhiteSpace(skillId))
                {
                    errors.Add(new ContentError("order.skill.legacyEmpty", path + ".skillId", "Legacy skillId must not be empty when present."));
                    skillId = null;
                }
            }
        }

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

        if (id is null || requirementsElement is null || !requirementsOk || difficulty is null
            || (typeText is not null && type is null))
        {
            return null;
        }

        return new OrderModuleDefinition(id, type ?? OrderType.A, requirements, difficulty.Value, skillId);
    }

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

    private static IReadOnlyList<string>? ReadDefaultProducerIds(JsonElement defs, string path, List<ContentError> errors)
    {
        if (defs.TryGetProperty("producerIds", out _))
        {
            var ids = ReadStringArray(defs, "producerIds", path, errors);
            var legacy = ReadNullableString(defs, "producerId", path, errors);
            if (ids is null)
            {
                return null;
            }
            if (legacy is not null && (ids.Length == 0 || !string.Equals(ids[0], legacy, StringComparison.Ordinal)))
            {
                errors.Add(new ContentError(
                    "role.default.producer.mismatch",
                    path + ".producerId",
                    "Legacy producerId must be omitted or match the first producerIds entry."));
                return null;
            }
            return ids;
        }

        // Content < 2.6 carried one default producer. Reading it as a one-element ordered list keeps old packs loadable.
        var producerId = ReadString(defs, "producerId", path, errors);
        return producerId is null ? null : [producerId];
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


    /// <summary>
    /// Detaches every collection reachable from a parsed content document from mutable parser
    /// arrays. The returned document is a stable content snapshot; callers receive read-only
    /// wrappers rather than arrays that can be recovered and modified by casting.
    /// </summary>
    private static ContentPackV2 FreezeSnapshot(ContentPackV2 document)
    {
        static IReadOnlyList<T> Freeze<T>(IReadOnlyList<T> values)
            => Array.AsReadOnly(values.ToArray());

        static IReadOnlyList<T>? FreezeOptional<T>(IReadOnlyList<T>? values)
            => values is null ? null : Freeze(values);

        static OrderModuleDefinition FreezeOrder(OrderModuleDefinition order)
            => order with { Requirements = Freeze(order.Requirements) };

        static WorkbenchModuleDefinition FreezeWorkbench(WorkbenchModuleDefinition workbench)
            => workbench with
            {
                MainShapes = Freeze(workbench.MainShapes),
                ExtraShapes = Freeze(workbench.ExtraShapes),
                AcceptedLiquids = Freeze(workbench.AcceptedLiquids),
            };

        var weapons = document.Weapons
            .Select(weapon => weapon with
            {
                DefaultSkillIds = FreezeOptional(weapon.DefaultSkillIds),
                DefaultSkillOrderPlans = FreezeOptional(weapon.DefaultSkillOrderPlans),
            })
            .ToArray();

        var skills = document.Skills
            .Select(skill => skill with { PowerTiers = FreezeOptional(skill.PowerTiers) })
            .ToArray();

        var roles = document.Roles
            .Select(role => role with
            {
                WeaponCategories = Freeze(role.WeaponCategories),
                World = role.World with
                {
                    Workbench = FreezeWorkbench(role.World.Workbench),
                    Order = FreezeOrder(role.World.Order),
                },
                Defaults = role.Defaults is null
                    ? null
                    : role.Defaults with { ProducerIds = Freeze(role.Defaults.ProducerIds) },
                DefaultSkillIds = FreezeOptional(role.DefaultSkillIds),
                DefaultSkillOrderPlans = FreezeOptional(role.DefaultSkillOrderPlans),
            })
            .ToArray();

        var pack = document.Pack with
        {
            Roles = Freeze(roles),
            WeaponCategories = Freeze(document.WeaponCategories),
            Weapons = Freeze(weapons),
            Skills = Freeze(skills),
            ProducerLibrary = FreezeOptional(document.ProducerLibrary),
            WorkbenchLibrary = FreezeOptional(document.WorkbenchLibrary?.Select(FreezeWorkbench).ToArray()),
            OrderLibrary = FreezeOptional(document.OrderLibrary?.Select(FreezeOrder).ToArray()),
        };

        return document with { Pack = pack };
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

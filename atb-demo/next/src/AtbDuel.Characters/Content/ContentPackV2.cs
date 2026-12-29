using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

/// <summary>
/// 内容层规则集元数据（仅包含结构化枚举）。它是带版本的数据，
/// 绝不会用于向内核硬编码策略、胜率或平衡公式（R5）。
/// </summary>
public sealed record ContentRuleset(
    int CellsPerSide,
    // v2 旧版别名，始终由 CellsPerSide 推导，绝不是阵容人数的权威来源。
    int UnitsPerSide,
    int WeaponsPerUnit,
    int OrderSchedulerBudget);

/// <summary>
/// 版本化内容包 v2：包含 R2 角色内容模型和结构化规则集元数据。
/// 内容只承载数据，不包含可执行机制，也不包含平衡或奖励公式（Q5/DG5）。
/// </summary>
public sealed record ContentPackV2(
    string ContentVersion,
    CharacterContentPack Pack,
    ContentRuleset Ruleset)
{
    public const string SupportedContentVersion = "2.12.0";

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

    public IReadOnlyList<ArmorDefinition> ArmorLibrary => Pack.ArmorLibrary ?? [];

    public IReadOnlyList<AttackAttributeGradeDefinition> AttackAttributeGrades => Pack.AttackAttributeGrades ?? [];

}

public sealed record ContentPackV2ParseResult(
    ContentPackV2? Document,
    IReadOnlyList<ContentError> Errors)
{
    public bool Ok => Document is not null && Errors.Count == 0;
}

/// <summary>
/// 内容包 v2 的确定性 JSON 编解码器。解析错误使用稳定且带路径定位的
/// 错误代码（便于识别缺失模块/字段）；序列化和哈希不依赖
/// 墙上时钟、区域性、哈希码顺序或输入属性顺序。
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
            var attackGrades = ReadAttackAttributeGrades(root, errors);
            var weaponCategories = ReadWeaponCategories(root, errors);
            var weapons = ReadWeapons(root, weaponCategories, attackGrades, errors);
            var skills = ReadSkills(root, attackGrades, errors);
            var shapes = ReadShapeCatalog(root, errors);
            var ruleset = ReadRuleset(root, errors);
            var producers = ReadProducerLibrary(root, errors);
            var workbenches = ReadWorkbenchLibrary(root, errors);
            var orders = ReadOrderLibrary(root, errors);
            var armors = ReadArmorLibrary(root, errors);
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
                orders,
                armors,
                attackGrades);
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
                if (category.DefaultHitCount is int defaultHitCount)
                    writer.WriteNumber("defaultHitCount", defaultHitCount);
                if (category.DefaultSegmentMultipliersBasisPoints is { } defaultMultipliers)
                {
                    writer.WritePropertyName("defaultSegmentMultipliersBasisPoints");
                    writer.WriteStartArray();
                    foreach (var multiplier in defaultMultipliers) writer.WriteNumberValue(multiplier);
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (document.AttackAttributeGrades.Count > 0)
            {
                writer.WritePropertyName("attackAttributeGrades");
                writer.WriteStartArray();
                foreach (var mapping in document.AttackAttributeGrades.OrderBy(item => item.Grade))
                {
                    writer.WriteStartObject();
                    writer.WriteString("grade", mapping.Grade.ToString());
                    writer.WriteNumber("attributeCoefficientBasisPoints", mapping.AttributeCoefficientBasisPoints);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            writer.WritePropertyName("weapons");
            writer.WriteStartArray();
            foreach (var weapon in document.Weapons.OrderBy(w => w.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", weapon.Id);
                writer.WriteString("name", weapon.Name);
                writer.WriteString("category", weapon.Category);
                if (!weapon.HitCountInheritedFromCategory)
                    writer.WriteNumber("hitCount", weapon.HitCount);
                writer.WriteNumber("range", weapon.Range);
                writer.WriteString("targetMode", weapon.TargetMode.ToString());
                if (weapon.PatternWidth != 1)
                    writer.WriteNumber("patternWidth", weapon.PatternWidth);
                if (weapon.Affected is { } weaponAffected)
                    writer.WriteString("affected", weaponAffected.ToString());
                if (!weapon.RequiresOccupant)
                    writer.WriteBoolean("requiresOccupant", false);
                if (weapon.CenterAnchored)
                    writer.WriteBoolean("centerAnchored", true);
                if (weapon.Blocker is { } weaponBlocker)
                    writer.WriteString("blocker", weaponBlocker.ToString());
                else if (!weapon.CenterAnchored || !weapon.CanSelectTargetsBehindUnits)
                    writer.WriteBoolean("canSelectTargetsBehindUnits", false);
                writer.WriteNumber("tickModifier", weapon.TickModifier);
                writer.WriteString("attackKind", weapon.AttackKind.ToString());
                if (weapon.AttributeGrade is AttackAttributeGrade weaponGrade)
                    writer.WriteString("attributeGrade", weaponGrade.ToString());
                else
                {
                    writer.WriteNumber("physicalCoefficientBasisPoints", weapon.PhysicalCoefficientBasisPoints);
                    writer.WriteNumber("magicCoefficientBasisPoints", weapon.MagicCoefficientBasisPoints);
                }
                writer.WritePropertyName("damagePanel");
                writer.WriteStartArray();
                foreach (var component in weapon.Panel)
                {
                    writer.WriteStartObject();
                    writer.WriteString("channel", component.Channel.ToString());
                    writer.WriteNumber("amount", component.Amount);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                if (!weapon.SegmentMultipliersInheritedFromCategory
                    && weapon.SegmentMultipliersBasisPoints is not null)
                {
                    writer.WritePropertyName("segmentMultipliersBasisPoints");
                    writer.WriteStartArray();
                    foreach (var multiplier in weapon.SegmentMultipliersBasisPoints)
                    {
                        writer.WriteNumberValue(multiplier);
                    }
                    writer.WriteEndArray();
                }
                if (weapon.Note is not null)
                {
                    writer.WriteString("note", weapon.Note);
                }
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
                writer.WriteString("kind", skill.Kind.ToString());
                if (skill.Note is not null)
                {
                    writer.WriteString("note", skill.Note);
                }
                if (skill.PowerTiers is not null)
                {
                    writer.WritePropertyName("powerTiers");
                    writer.WriteStartArray();
                    foreach (var tier in skill.PowerTiers.OrderBy(t => t.Level))
                    {
                        writer.WriteStartObject();
                        writer.WriteNumber("level", tier.Level);
                        writer.WriteNumber("minimumTotalJars", tier.MinimumTotalJars);
                        writer.WriteNumber("value", tier.Value);
                        writer.WriteNumber("maxTargets", tier.MaxTargets);
                        writer.WriteNumber("range", tier.Range);
                        writer.WriteString("effect", tier.Effect.ToString());
                        if (tier.Affected is null)
                            writer.WriteString("targetSide", tier.TargetSide.ToString());
                        writer.WriteString("targetMode", tier.TargetMode.ToString());
                        if (tier.PatternWidth != 1)
                            writer.WriteNumber("patternWidth", tier.PatternWidth);
                        if (tier.Affected is { } tierAffected)
                            writer.WriteString("affected", tierAffected.ToString());
                        if (!tier.RequiresOccupant)
                            writer.WriteBoolean("requiresOccupant", false);
                        if (tier.CenterAnchored)
                            writer.WriteBoolean("centerAnchored", true);
                        writer.WriteBoolean("allowSelf", tier.AllowSelf);
                        if (tier.Blocker is { } tierBlocker)
                            writer.WriteString("blocker", tierBlocker.ToString());
                        else if (!tier.CenterAnchored || !tier.CanSelectTargetsBehindUnits)
                            writer.WriteBoolean("canSelectTargetsBehindUnits", false);
                        if (tier.AttackKind is SkillAttackKind attackKind)
                            writer.WriteString("attackKind", attackKind.ToString());
                        if (tier.AttributeGrade is AttackAttributeGrade skillGrade)
                            writer.WriteString("attributeGrade", skillGrade.ToString());
                        else if (tier.AttributeCoefficientBasisPoints != 0)
                            writer.WriteNumber("attributeCoefficientBasisPoints", tier.AttributeCoefficientBasisPoints);
                        if (tier.HitCount != 1)
                            writer.WriteNumber("hitCount", tier.HitCount);
                        if (tier.SegmentMultipliersBasisPoints is { } segmentMultipliers)
                        {
                            writer.WritePropertyName("segmentMultipliersBasisPoints");
                            writer.WriteStartArray();
                            foreach (var multiplier in segmentMultipliers) writer.WriteNumberValue(multiplier);
                            writer.WriteEndArray();
                        }
                        writer.WritePropertyName("effects");
                        writer.WriteStartArray();
                        foreach (var component in tier.EffectiveEffects)
                        {
                            writer.WriteStartObject();
                            if (component.Channel is DamageChannel channel)
                            {
                                writer.WriteString("channel", channel.ToString());
                            }
                            else
                            {
                                writer.WriteNull("channel");
                            }
                            writer.WriteNumber("amount", component.Amount);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                if (skill.ExclusiveRoleIds is not null)
                {
                    WriteStringArray(writer, "exclusiveRoleIds", skill.ExclusiveRoleIds);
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

            if (document.Pack.ArmorLibrary is not null)
            {
                writer.WritePropertyName("armorLibrary");
                writer.WriteStartArray();
                foreach (var armor in document.ArmorLibrary.OrderBy(a => a.Id, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", armor.Id);
                    writer.WriteString("name", armor.Name);
                    writer.WriteNumber("physicalArmor", armor.PhysicalArmor);
                    writer.WriteNumber("magicArmor", armor.MagicArmor);
                    if (armor.ChannelResistances is not null)
                    {
                        writer.WritePropertyName("channelResistances");
                        writer.WriteStartArray();
                        foreach (var entry in armor.ChannelResistances.OrderBy(r => r.Channel))
                        {
                            writer.WriteStartObject();
                            writer.WriteString("channel", entry.Channel.ToString());
                            writer.WriteNumber("bonusBasisPoints", entry.BonusBasisPoints);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    if (armor.Note is not null)
                    {
                        writer.WriteString("note", armor.Note);
                    }
                    writer.WriteEndObject();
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
                writer.WriteNumber("physicalAttack", role.PhysicalAttack);
                writer.WriteNumber("magicAttack", role.MagicAttack);
                if (role.PhysicalArmor != 0) writer.WriteNumber("physicalArmor", role.PhysicalArmor);
                if (role.MagicArmor != 0) writer.WriteNumber("magicArmor", role.MagicArmor);
                if (role.ChannelResistanceBasisPoints is { } roleResistance)
                {
                    writer.WritePropertyName("channelResistanceBasisPoints");
                    writer.WriteStartArray();
                    foreach (var value in roleResistance) writer.WriteNumberValue(value);
                    writer.WriteEndArray();
                }
                writer.WritePropertyName("weaponCategories");
                writer.WriteStartArray();
                foreach (var category in role.WeaponCategories)
                {
                    writer.WriteStringValue(category);
                }

                writer.WriteEndArray();
                writer.WriteNumber("skillSlotCapacity", role.SkillSlotCapacity);
                if (role.World is { } roleWorld)
                {
                    writer.WritePropertyName("world");
                    if (document.Pack.ProducerLibrary is not null)
                    {
                        WriteRoleIntrinsic(writer, roleWorld);
                    }
                    else
                    {
                        WriteRoleWorld(writer, roleWorld);
                    }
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
                    writer.WriteString("workbenchId", role.Defaults.WorkbenchId);
                    writer.WriteString("currentWeaponId", role.Defaults.CurrentWeaponId);
                    writer.WriteString("reserveWeaponId", role.Defaults.ReserveWeaponId);
                    if (role.Defaults.ArmorIds is not null)
                    {
                        WriteStringArray(writer, "armorIds", role.Defaults.ArmorIds);
                    }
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
        writer.WriteEndObject();
    }

    /// <summary>对规范化序列化内容计算的标准 SHA-256（小写十六进制）。</summary>
    public static string ComputeHash(ContentPackV2 document)
    {
        var canonical = Serialize(document);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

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

    private static List<AttackAttributeGradeDefinition> ReadAttackAttributeGrades(JsonElement root, List<ContentError> errors)
    {
        var result = new List<AttackAttributeGradeDefinition>();
        if (!root.TryGetProperty("attackAttributeGrades", out var array))
            return result;
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", "$.attackAttributeGrades", "Property 'attackAttributeGrades' must be an array."));
            return result;
        }

        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.attackAttributeGrades[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Attack attribute grade mapping must be an object."));
                index++;
                continue;
            }
            var gradeText = ReadString(item, "grade", path, errors);
            var coefficient = ReadInt(item, "attributeCoefficientBasisPoints", path, errors);
            var grade = ParseEnum<AttackAttributeGrade>(gradeText, "attackGrade.grade.invalid", path + ".grade", errors);
            if (grade is AttackAttributeGrade parsedGrade && coefficient is int value)
                result.Add(new AttackAttributeGradeDefinition(parsedGrade, value));
            index++;
        }

        return result;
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
            var defaultHitCount = item.TryGetProperty("defaultHitCount", out _)
                ? ReadInt(item, "defaultHitCount", path, errors)
                : null;
            IReadOnlyList<int>? defaultMultipliers = null;
            if (item.TryGetProperty("defaultSegmentMultipliersBasisPoints", out _))
                defaultMultipliers = ReadIntArray(item, "defaultSegmentMultipliersBasisPoints", path, errors);
            if (id is not null && name is not null)
            {
                result.Add(new WeaponCategoryDefinition(id, name, note, defaultHitCount, defaultMultipliers));
            }

            index++;
        }

        return result;
    }

    private static IReadOnlyList<int>? ReadIntArray(JsonElement item, string name, string path, List<ContentError> errors)
    {
        if (!item.TryGetProperty(name, out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + "." + name, $"Property '{name}' must be an array."));
            return null;
        }
        var result = new List<int>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
            {
                errors.Add(new ContentError("content.field.type", path + "." + name, $"Property '{name}' must contain integers."));
                return null;
            }
            result.Add(value);
        }
        return result;
    }

    private static List<WeaponDamageComponent>? ReadWeaponDamagePanel(
        JsonElement item, string path, List<ContentError> errors)
    {
        if (!item.TryGetProperty("damagePanel", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + ".damagePanel", "Property 'damagePanel' must be an array."));
            return null;
        }

        var result = new List<WeaponDamageComponent>();
        var index = 0;
        foreach (var entry in array.EnumerateArray())
        {
            var entryPath = $"{path}.damagePanel[{index}]";
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", entryPath, "Weapon damage component must be an object."));
                index++;
                continue;
            }
            var channelText = ReadString(entry, "channel", entryPath, errors);
            var amount = ReadInt(entry, "amount", entryPath, errors);
            var channel = ParseEnum<DamageChannel>(
                channelText, "weapon.damagePanel.channel.invalid", entryPath + ".channel", errors);
            if (channel is DamageChannel c && amount is int a)
            {
                result.Add(new WeaponDamageComponent(c, a));
            }
            index++;
        }
        return result;
    }

    private static List<WeaponDefinition> ReadWeapons(
        JsonElement root,
        IReadOnlyList<WeaponCategoryDefinition> categories,
        IReadOnlyList<AttackAttributeGradeDefinition> attackGrades,
        List<ContentError> errors)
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
            var categoryDefaults = category is null
                ? null
                : categories.FirstOrDefault(entry => string.Equals(entry.Id, category, StringComparison.Ordinal));
            var hitCountInherited = !item.TryGetProperty("hitCount", out _);
            var hitCount = hitCountInherited && categoryDefaults?.DefaultHitCount is int categoryHitCount
                ? categoryHitCount
                : ReadInt(item, "hitCount", path, errors);
            var range = ReadInt(item, "range", path, errors);
            var targetModeText = ReadString(item, "targetMode", path, errors);
            var canSelectTargetsBehindUnits = item.TryGetProperty("canSelectTargetsBehindUnits", out _)
                ? ReadBool(item, "canSelectTargetsBehindUnits", path, errors)
                : true;
            var patternWidth = item.TryGetProperty("patternWidth", out _)
                ? ReadInt(item, "patternWidth", path, errors)
                : 1;
            var affectedText = ReadNullableString(item, "affected", path, errors);
            var affected = affectedText is null
                ? (PatternAffectedSide?)null
                : ParseEnum<PatternAffectedSide>(affectedText, "weapon.affected.invalid", path + ".affected", errors);
            var requiresOccupant = item.TryGetProperty("requiresOccupant", out _)
                ? ReadBool(item, "requiresOccupant", path, errors)
                : true;
            var centerAnchored = item.TryGetProperty("centerAnchored", out _)
                ? ReadBool(item, "centerAnchored", path, errors)
                : false;
            var blockerText = ReadNullableString(item, "blocker", path, errors);
            var blocker = blockerText is null
                ? (PatternBlockerRule?)null
                : ParseEnum<PatternBlockerRule>(blockerText, "weapon.blocker.invalid", path + ".blocker", errors);
            var tickModifier = ReadInt(item, "tickModifier", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var attackKindText = ReadNullableString(item, "attackKind", path, errors);
            var attackKind = attackKindText is null
                ? WeaponAttackKind.Physical
                : ParseEnum<WeaponAttackKind>(attackKindText, "weapon.attackKind.invalid", path + ".attackKind", errors);
            var attributeGradeText = ReadNullableString(item, "attributeGrade", path, errors);
            var attributeGrade = attributeGradeText is null
                ? (AttackAttributeGrade?)null
                : ParseEnum<AttackAttributeGrade>(attributeGradeText, "weapon.attributeGrade.invalid", path + ".attributeGrade", errors);
            var physicalCoefficient = item.TryGetProperty("physicalCoefficientBasisPoints", out _)
                ? ReadInt(item, "physicalCoefficientBasisPoints", path, errors)
                : 500;
            var magicCoefficient = item.TryGetProperty("magicCoefficientBasisPoints", out _)
                ? ReadInt(item, "magicCoefficientBasisPoints", path, errors)
                : 0;
            if (attributeGrade is AttackAttributeGrade selectedGrade)
            {
                var mapping = attackGrades.FirstOrDefault(entry => entry.Grade == selectedGrade);
                if (mapping is null)
                    errors.Add(new ContentError("weapon.attributeGrade.mapping.missing", path + ".attributeGrade", $"No coefficient mapping is declared for grade '{selectedGrade}'."));
                else if (attackKind == WeaponAttackKind.Magic)
                    magicCoefficient = mapping.AttributeCoefficientBasisPoints;
                else
                    physicalCoefficient = mapping.AttributeCoefficientBasisPoints;
            }
            var panel = ReadWeaponDamagePanel(item, path, errors);
            IReadOnlyList<int>? segmentMultipliers = null;
            var segmentMultipliersInherited = !item.TryGetProperty("segmentMultipliersBasisPoints", out _)
                && categoryDefaults?.DefaultSegmentMultipliersBasisPoints is { } categoryMultipliers
                && hitCount is int effectiveHitCount
                && categoryMultipliers.Count == effectiveHitCount;
            if (item.TryGetProperty("segmentMultipliersBasisPoints", out _))
            {
                segmentMultipliers = ReadIntArray(item, "segmentMultipliersBasisPoints", path, errors);
            }
            else if (segmentMultipliersInherited)
            {
                segmentMultipliers = categoryDefaults!.DefaultSegmentMultipliersBasisPoints;
            }
            if (panel is null && !item.TryGetProperty("damagePanel", out _))
            {
                var legacyDamage = ReadInt(item, "damagePerHit", path, errors);
                if (legacyDamage is int legacy)
                {
                    panel = [new WeaponDamageComponent(DamageChannel.Strike, legacy)];
                }
            }
            var targetMode = ParseEnum<WeaponTargetMode>(
                targetModeText, "weapon.targetMode.invalid", path + ".targetMode", errors);
            if (id is null || name is null || category is null || hitCount is null || panel is null
                || range is null || tickModifier is null || skillSlotCapacity is null
                || skillSlotCapacity < 0 || physicalCoefficient is null || magicCoefficient is null
                || (targetModeText is not null && targetMode is null)
                || canSelectTargetsBehindUnits is null
                || patternWidth is null || patternWidth < 1
                || (affectedText is not null && affected is null)
                || requiresOccupant is null
                || centerAnchored is null
                || (blockerText is not null && blocker is null)
                || (attackKindText is not null && attackKind is null)
                || (attributeGradeText is not null && attributeGrade is null)
                || (attributeGrade is not null && (attackGrades.FirstOrDefault(entry => entry.Grade == attributeGrade.Value) is null))
                || (item.TryGetProperty("segmentMultipliersBasisPoints", out _) && segmentMultipliers is null))
            {
                index++;
                continue;
            }

            result.Add(new WeaponDefinition(
                id,
                name,
                category,
                hitCount.Value,
                range.Value,
                targetMode ?? WeaponTargetMode.Single,
                tickModifier.Value,
                panel,
                attackKind ?? WeaponAttackKind.Physical,
                physicalCoefficient.Value,
                magicCoefficient.Value,
                note,
                skillSlotCapacity.Value,
                segmentMultipliers,
                hitCountInherited,
                segmentMultipliersInherited,
                canSelectTargetsBehindUnits.Value,
                attributeGrade,
                patternWidth.Value,
                affected,
                requiresOccupant.Value,
                centerAnchored.Value,
                blocker));
            index++;
        }

        return result;
    }

    private static List<SkillEffectComponent>? ReadSkillEffects(
        JsonElement item, string path, List<ContentError> errors)
    {
        if (!item.TryGetProperty("effects", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", path + ".effects", "Property 'effects' must be an array."));
            return null;
        }

        var result = new List<SkillEffectComponent>();
        var index = 0;
        foreach (var entry in array.EnumerateArray())
        {
            var entryPath = $"{path}.effects[{index}]";
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", entryPath, "Skill effect must be an object."));
                index++;
                continue;
            }
            var channelText = ReadNullableString(entry, "channel", entryPath, errors);
            var channel = channelText is null
                ? (DamageChannel?)null
                : ParseEnum<DamageChannel>(channelText, "skill.effect.channel.invalid", entryPath + ".channel", errors);
            var amount = ReadInt(entry, "amount", entryPath, errors);
            if (amount is int value && (channelText is null || channel is not null))
            {
                result.Add(new SkillEffectComponent(channel, value));
            }
            index++;
        }
        return result;
    }

    private static IReadOnlyList<SkillPowerTierDefinition>? ReadSkillPowerTiers(
        JsonElement skill, string path, IReadOnlyList<AttackAttributeGradeDefinition> attackGrades, List<ContentError> errors)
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
            var level = ReadInt(item, "level", tierPath, errors);
            var value = ReadInt(item, "value", tierPath, errors);
            var maxTargets = ReadInt(item, "maxTargets", tierPath, errors);
            var range = ReadInt(item, "range", tierPath, errors);
            var jars = ReadInt(item, "minimumTotalJars", tierPath, errors);
            var effectText = ReadString(item, "effect", tierPath, errors);
            // 新内容只写 affected；旧内容仍可写 targetSide，二者都不存在时报错。
            var sideText = ReadNullableString(item, "targetSide", tierPath, errors);
            var targetModeText = ReadString(item, "targetMode", tierPath, errors);
            var allowSelf = ReadBool(item, "allowSelf", tierPath, errors);
            var canSelectTargetsBehindUnits = item.TryGetProperty("canSelectTargetsBehindUnits", out _)
                ? ReadBool(item, "canSelectTargetsBehindUnits", tierPath, errors)
                : true;
            var patternWidth = item.TryGetProperty("patternWidth", out _)
                ? ReadInt(item, "patternWidth", tierPath, errors)
                : 1;
            var affectedText = ReadNullableString(item, "affected", tierPath, errors);
            var affected = affectedText is null
                ? (PatternAffectedSide?)null
                : ParseEnum<PatternAffectedSide>(affectedText, "skill.affected.invalid", tierPath + ".affected", errors);
            var requiresOccupant = item.TryGetProperty("requiresOccupant", out _)
                ? ReadBool(item, "requiresOccupant", tierPath, errors)
                : true;
            var centerAnchored = item.TryGetProperty("centerAnchored", out _)
                ? ReadBool(item, "centerAnchored", tierPath, errors)
                : false;
            var blockerText = ReadNullableString(item, "blocker", tierPath, errors);
            var blocker = blockerText is null
                ? (PatternBlockerRule?)null
                : ParseEnum<PatternBlockerRule>(blockerText, "skill.blocker.invalid", tierPath + ".blocker", errors);
            var attackKindText = ReadNullableString(item, "attackKind", tierPath, errors);
            var attackKind = attackKindText is null
                ? (SkillAttackKind?)null
                : ParseEnum<SkillAttackKind>(attackKindText, "skill.attackKind.invalid", tierPath + ".attackKind", errors);
            var attributeGradeText = ReadNullableString(item, "attributeGrade", tierPath, errors);
            var attributeGrade = attributeGradeText is null
                ? (AttackAttributeGrade?)null
                : ParseEnum<AttackAttributeGrade>(attributeGradeText, "skill.attributeGrade.invalid", tierPath + ".attributeGrade", errors);
            var attributeCoefficient = item.TryGetProperty("attributeCoefficientBasisPoints", out _)
                ? ReadInt(item, "attributeCoefficientBasisPoints", tierPath, errors)
                : 0;
            if (attributeGrade is AttackAttributeGrade selectedGrade)
            {
                var mapping = attackGrades.FirstOrDefault(entry => entry.Grade == selectedGrade);
                if (mapping is null)
                    errors.Add(new ContentError("skill.attributeGrade.mapping.missing", tierPath + ".attributeGrade", $"No coefficient mapping is declared for grade '{selectedGrade}'."));
                else
                    attributeCoefficient = mapping.AttributeCoefficientBasisPoints;
            }
            var hitCount = item.TryGetProperty("hitCount", out _)
                ? ReadInt(item, "hitCount", tierPath, errors)
                : 1;
            var segmentMultipliers = item.TryGetProperty("segmentMultipliersBasisPoints", out _)
                ? ReadIntArray(item, "segmentMultipliersBasisPoints", tierPath, errors)
                : null;
            var effects = ReadSkillEffects(item, tierPath, errors);
            var effect = ParseEnum<SkillEffect>(effectText, "skill.effect.invalid", tierPath + ".effect", errors);
            SkillTargetSide? side;
            if (sideText is not null)
                side = ParseEnum<SkillTargetSide>(sideText, "skill.targetSide.invalid", tierPath + ".targetSide", errors);
            else if (affected is PatternAffectedSide declaredAffected)
                side = declaredAffected == PatternAffectedSide.Ally ? SkillTargetSide.Ally : SkillTargetSide.Enemy;
            else
            {
                errors.Add(new ContentError("skill.targetSide.required", tierPath + ".targetSide",
                    "Either 'affected' or legacy 'targetSide' must be declared."));
                side = null;
            }
            var targetMode = ParseEnum<WeaponTargetMode>(targetModeText, "skill.targetMode.invalid", tierPath + ".targetMode", errors);
            if (level is int l && value is int v && maxTargets is int m && range is int r && jars is int j
                && allowSelf is bool allow && canSelectTargetsBehindUnits is bool canSelectBehind
                && patternWidth is int patternWidthValue && patternWidthValue >= 1
                && requiresOccupant is bool requiresOccupantValue
                && centerAnchored is bool centerAnchoredValue
                && (affectedText is null || affected is not null)
                && (blockerText is null || blocker is not null)
                && effect is SkillEffect e && side is SkillTargetSide ts
                && targetMode is WeaponTargetMode mode && attributeCoefficient is int coefficient
                && hitCount is int hits
                && (attackKindText is null || attackKind is not null)
                && (attributeGradeText is null || attributeGrade is not null)
                && (attributeGrade is null || attackGrades.Any(entry => entry.Grade == attributeGrade.Value))
                && (!item.TryGetProperty("segmentMultipliersBasisPoints", out _) || segmentMultipliers is not null))
            {
                result.Add(new SkillPowerTierDefinition(
                    l, j, v, m, r, e, ts, mode, allow, effects,
                    attackKind, coefficient, hits, segmentMultipliers, canSelectBehind, attributeGrade,
                    patternWidthValue, affected, requiresOccupantValue, centerAnchoredValue, blocker));
            }
            index++;
        }
        return result;
    }

    private static List<SkillDefinition> ReadSkills(
        JsonElement root, IReadOnlyList<AttackAttributeGradeDefinition> attackGrades, List<ContentError> errors)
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
            var kindText = ReadNullableString(item, "kind", path, errors);
            var kind = ParseEnum<SkillKind>(kindText, "skill.kind.invalid", path + ".kind", errors);
            var note = ReadNullableString(item, "note", path, errors);
            var powerTiers = ReadSkillPowerTiers(item, path, attackGrades, errors);
            var hasExclusive = item.TryGetProperty("exclusiveRoleIds", out _);
            var exclusiveRoleIds = hasExclusive ? ReadStringArray(item, "exclusiveRoleIds", path, errors) : null;
            if (id is null || name is null || category is null || powerTiers is null
                || (kindText is not null && kind is null)
                || (hasExclusive && exclusiveRoleIds is null))
            {
                index++;
                continue;
            }

            result.Add(new SkillDefinition(id, name, category, kind ?? SkillKind.Weapon, note, powerTiers, exclusiveRoleIds));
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
            var physicalAttack = item.TryGetProperty("physicalAttack", out _)
                ? ReadInt(item, "physicalAttack", path, errors)
                : 0;
            var magicAttack = item.TryGetProperty("magicAttack", out _)
                ? ReadInt(item, "magicAttack", path, errors)
                : 0;
            var physicalArmor = item.TryGetProperty("physicalArmor", out _)
                ? ReadInt(item, "physicalArmor", path, errors)
                : 0;
            var magicArmor = item.TryGetProperty("magicArmor", out _)
                ? ReadInt(item, "magicArmor", path, errors)
                : 0;
            var channelResistance = item.TryGetProperty("channelResistanceBasisPoints", out _)
                ? ReadIntArray(item, "channelResistanceBasisPoints", path, errors)
                : null;
            var categories = ReadStringArray(item, "weaponCategories", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            JsonElement? worldElement = null;
            if (item.TryGetProperty("world", out var worldProperty) && worldProperty.ValueKind != JsonValueKind.Null)
            {
                if (worldProperty.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(new ContentError("content.field.type", path + ".world", "Property 'world' must be an object."));
                }
                else
                {
                    worldElement = worldProperty;
                }
            }
            var hasWorld = worldElement is not null;
            var shape = worldElement is JsonElement worldShape ? ReadString(worldShape, "shape", path + ".world", errors) : null;
            var liquidText = worldElement is JsonElement worldLiquid ? ReadString(worldLiquid, "liquid", path + ".world", errors) : null;
            var liquid = worldElement is JsonElement worldLiquidParse
                ? ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".world.liquid", errors)
                : null;
            var capacity = worldElement is JsonElement worldCapacity ? ReadInt(worldCapacity, "resourceZoneInitialCapacity", path + ".world", errors) : null;
            var defsElement = ReadObject(item, "defaults", path, errors);
            if (defsElement is not JsonElement defs || id is null || name is null || persona is null || maxHp is null
                || baseTick is null || categories is null
                || (hasWorld && (shape is null || liquid is null || capacity is null))
                || skillSlotCapacity is null || skillSlotCapacity < 0)
            {
                index++;
                continue;
            }
            var defsPath = path + ".defaults";
            var producerIds = hasWorld || defs.TryGetProperty("producerIds", out _)
                ? ReadDefaultProducerIds(defs, defsPath, errors)
                : [];
            var workbenchId = hasWorld || defs.TryGetProperty("workbenchId", out _)
                ? ReadString(defs, "workbenchId", defsPath, errors)
                : string.Empty;
            var currentWeapon = ReadString(defs, "currentWeaponId", defsPath, errors);
            var reserveWeapon = ReadString(defs, "reserveWeaponId", defsPath, errors);
            var armorIds = defs.TryGetProperty("armorIds", out _)
                ? ReadStringArray(defs, "armorIds", defsPath, errors)
                : null;
            if (producerIds is null || workbenchId is null || currentWeapon is null || reserveWeapon is null
                || physicalAttack is null || magicAttack is null
                || physicalArmor is null || magicArmor is null
                || (item.TryGetProperty("channelResistanceBasisPoints", out _) && channelResistance is null))
            {
                index++;
                continue;
            }
            RoleWorldConstructDefinition? construct = null;
            if (hasWorld)
            {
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
                // 角色字段是共享工作台模板的工厂规范形态；模板能力范围可能更宽。
                var liquidValue = liquid!.Value;
                var normalizedWorkbench = workbench with
                {
                    AcceptedLiquids = [liquidValue],
                    StoredLiquidType = liquidValue,
                    StoredLiquidCount = 0,
                };
                construct = new RoleWorldConstructDefinition(new ShapeId(shape!), liquidValue, capacity!.Value, producer, normalizedWorkbench);
            }
            var defaults = new RoleConstructDefaults(producerIds, workbenchId, currentWeapon, reserveWeapon, armorIds);
            result.Add(new RoleCoreDefinition(
                id, name, maxHp.Value, baseTick.Value, categories, construct, persona, defaults,
                skillSlotCapacity.Value, physicalAttack.Value, magicAttack.Value,
                physicalArmor.Value, magicArmor.Value, channelResistance));
            index++;
        }
        return result;
    }

    private static List<ArmorDefinition>? ReadArmorLibrary(JsonElement root, List<ContentError> errors)
    {
        if (!root.TryGetProperty("armorLibrary", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", "$.armorLibrary", "Property 'armorLibrary' must be an array."));
            return null;
        }

        var result = new List<ArmorDefinition>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.armorLibrary[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Armor definition must be an object."));
                index++;
                continue;
            }
            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var physicalArmor = ReadInt(item, "physicalArmor", path, errors);
            var magicArmor = ReadInt(item, "magicArmor", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            List<ChannelResistance>? resistances = null;
            if (item.TryGetProperty("channelResistances", out var resArray))
            {
                if (resArray.ValueKind != JsonValueKind.Array)
                {
                    errors.Add(new ContentError("content.field.type", path + ".channelResistances", "Property 'channelResistances' must be an array."));
                }
                else
                {
                    resistances = [];
                    var rIndex = 0;
                    foreach (var entry in resArray.EnumerateArray())
                    {
                        var entryPath = $"{path}.channelResistances[{rIndex}]";
                        if (entry.ValueKind != JsonValueKind.Object)
                        {
                            errors.Add(new ContentError("content.field.type", entryPath, "Channel resistance must be an object."));
                            rIndex++;
                            continue;
                        }
                        var channelText = ReadString(entry, "channel", entryPath, errors);
                        var bonus = ReadInt(entry, "bonusBasisPoints", entryPath, errors);
                        var channel = ParseEnum<DamageChannel>(channelText, "armor.channel.invalid", entryPath + ".channel", errors);
                        if (channel is DamageChannel c && bonus is int b)
                        {
                            resistances.Add(new ChannelResistance(c, b));
                        }
                        rIndex++;
                    }
                }
            }
            if (id is not null && name is not null && physicalArmor is int pa && magicArmor is int ma)
            {
                result.Add(new ArmorDefinition(id, name, pa, ma, resistances, note));
            }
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
            var physicalAttack = item.TryGetProperty("physicalAttack", out _)
                ? ReadInt(item, "physicalAttack", path, errors)
                : 0;
            var magicAttack = item.TryGetProperty("magicAttack", out _)
                ? ReadInt(item, "magicAttack", path, errors)
                : 0;
            var physicalArmor = item.TryGetProperty("physicalArmor", out _)
                ? ReadInt(item, "physicalArmor", path, errors)
                : 0;
            var magicArmor = item.TryGetProperty("magicArmor", out _)
                ? ReadInt(item, "magicArmor", path, errors)
                : 0;
            var channelResistance = item.TryGetProperty("channelResistanceBasisPoints", out _)
                ? ReadIntArray(item, "channelResistanceBasisPoints", path, errors)
                : null;
            var categories = ReadStringArray(item, "weaponCategories", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var world = ReadRoleWorld(item, path, errors);
            if (id is null || name is null || persona is null || maxHp is null || baseTick is null || categories is null
                || skillSlotCapacity is null || skillSlotCapacity < 0
                || physicalAttack is null || magicAttack is null
                || physicalArmor is null || magicArmor is null
                || (item.TryGetProperty("channelResistanceBasisPoints", out _) && channelResistance is null))
            {
                index++;
                continue;
            }

            result.Add(new RoleCoreDefinition(
                id, name, maxHp.Value, baseTick.Value, categories, world, persona,
                SkillSlotCapacity: skillSlotCapacity.Value,
                PhysicalAttack: physicalAttack.Value,
                MagicAttack: magicAttack.Value,
                PhysicalArmor: physicalArmor.Value,
                MagicArmor: magicArmor.Value,
                ChannelResistanceBasisPoints: channelResistance));
            index++;
        }

        return result;
    }

    private static RoleWorldConstructDefinition? ReadRoleWorld(JsonElement roleItem, string rolePath, List<ContentError> errors)
    {
        if (!roleItem.TryGetProperty("world", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            // 不包含世界对象是合法角色形态：该角色只是没有资源系统。
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ContentError("content.field.type", rolePath + ".world", "Property 'world' must be an object."));
            return null;
        }

        var world = value;
        var path = rolePath + ".world";
        var shape = ReadString(world, "shape", path, errors);
        var liquidText = ReadString(world, "liquid", path, errors);
        var liquid = ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".liquid", errors);
        var capacity = ReadInt(world, "resourceZoneInitialCapacity", path, errors);
        var producer = ReadProducerModule(world, path, errors);
        var workbench = ReadWorkbenchModule(world, path, errors);
        if (shape is null || capacity is null || (liquidText is not null && liquid is null)
            || producer is null || workbench is null)
        {
            return null;
        }

        return new RoleWorldConstructDefinition(
            new ShapeId(shape),
            liquid ?? LiquidKind.Empty,
            capacity.Value,
            producer,
            workbench);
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

        // 2.6 之前的内容包只携带一个默认生产器；将其读取为单元素有序列表可保持旧内容包兼容。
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
    /// 将解析后内容文档可访问的所有集合与可变解析器
    /// 数组分离。返回文档是稳定的内容快照；调用方获得只读
    /// 包装对象，而不是可通过强制转换重新取得并修改的数组。
    /// </summary>
    public static ContentPackV2 FreezeSnapshot(ContentPackV2 document)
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

        static ArmorDefinition FreezeArmor(ArmorDefinition armor)
            => armor with { ChannelResistances = FreezeOptional(armor.ChannelResistances) };

        var weapons = document.Weapons
            .Select(weapon => weapon with
            {
                DamagePanel = FreezeOptional(weapon.DamagePanel),
                SegmentMultipliersBasisPoints = FreezeOptional(weapon.SegmentMultipliersBasisPoints),
            })
            .ToArray();

        var skills = document.Skills
            .Select(skill => skill with
            {
                PowerTiers = FreezeOptional(skill.PowerTiers?
                    .Select(tier => tier with
                    {
                        Effects = FreezeOptional(tier.Effects),
                        SegmentMultipliersBasisPoints = FreezeOptional(tier.SegmentMultipliersBasisPoints),
                    })
                    .ToArray()),
                ExclusiveRoleIds = FreezeOptional(skill.ExclusiveRoleIds),
            })
            .ToArray();

        var roles = document.Roles
            .Select(role => role with
            {
                WeaponCategories = Freeze(role.WeaponCategories),
                World = role.World is null
                    ? null
                    : role.World with
                    {
                        Workbench = FreezeWorkbench(role.World.Workbench),
                    },
                Defaults = role.Defaults is null
                    ? null
                    : role.Defaults with
                    {
                        ProducerIds = Freeze(role.Defaults.ProducerIds ?? []),
                        ArmorIds = FreezeOptional(role.Defaults.ArmorIds),
                    },
                ChannelResistanceBasisPoints = FreezeOptional(role.ChannelResistanceBasisPoints),
            })
            .ToArray();

        var weaponCategories = document.WeaponCategories
            .Select(category => category with
            {
                DefaultSegmentMultipliersBasisPoints = FreezeOptional(category.DefaultSegmentMultipliersBasisPoints),
            })
            .ToArray();

        var pack = document.Pack with
        {
            Roles = Freeze(roles),
            WeaponCategories = Freeze(weaponCategories),
            Weapons = Freeze(weapons),
            Skills = Freeze(skills),
            ProducerLibrary = FreezeOptional(document.ProducerLibrary),
            WorkbenchLibrary = FreezeOptional(document.WorkbenchLibrary?.Select(FreezeWorkbench).ToArray()),
            OrderLibrary = FreezeOptional(document.OrderLibrary?.Select(FreezeOrder).ToArray()),
            ArmorLibrary = FreezeOptional(document.ArmorLibrary?.Select(FreezeArmor).ToArray()),
            AttackAttributeGrades = FreezeOptional(document.AttackAttributeGrades),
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

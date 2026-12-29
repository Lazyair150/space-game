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
public static partial class ContentPackV2Codec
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

    /// <summary>对规范化序列化内容计算的标准 SHA-256（小写十六进制）。</summary>
    public static string ComputeHash(ContentPackV2 document)
    {
        var canonical = Serialize(document);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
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

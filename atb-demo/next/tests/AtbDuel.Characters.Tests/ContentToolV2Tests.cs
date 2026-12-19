using System.Text.Json;
using System.Text.Json.Nodes;
using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentToolV2Tests
{
    private static string NextRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.Next.slnx")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate next/AtbDuel.Next.slnx from " + AppContext.BaseDirectory);
        }
    }

    private static string BasePackPath => Path.Combine(NextRoot, "content", "base.v2.json");

    private static string BasePackJson => File.ReadAllText(BasePackPath);

    private static ContentPackV2 BaseDocument()
    {
        var parsed = ContentPackV2Codec.Parse(BasePackJson);
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => $"{e.Code}@{e.Path}")));
        return Assert.IsType<ContentPackV2>(parsed.Document);
    }

    private static string SerializeReport(ContentBalanceReport report)
        => JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void Base_v2_content_pack_parses_with_zero_errors_and_stable_hash()
    {
        var parsed = ContentPackV2Codec.Parse(BasePackJson);
        Assert.True(parsed.Ok);
        Assert.Empty(parsed.Errors);
        var document = Assert.IsType<ContentPackV2>(parsed.Document);

        Assert.Equal("2.2.0", document.ContentVersion);
        Assert.Equal("base", document.PackId);
        Assert.Equal("2.2.0", document.Version);
        Assert.Equal(5, document.Shapes.Shapes.Count);
        Assert.Equal(30, document.Roles.Count);
        Assert.Equal(15, document.Producers.Count);
        Assert.Equal(5, document.Workbenches.Count);
        Assert.Equal(12, document.Orders.Count);
        Assert.Equal(6, document.WeaponCategories.Count);
        Assert.Equal(18, document.Weapons.Count);
        Assert.Equal(6, document.Skills.Count);
        Assert.All(document.Roles, role => Assert.False(string.IsNullOrWhiteSpace(role.Persona)));
        Assert.Equal(new ContentRuleset(3, 3,6, 2, 64), document.Ruleset);
        Assert.Equal(["c01", "c30"], [document.Roles[0].Id, document.Roles[^1].Id]);
        Assert.All(document.Orders, order =>
        {
            var liquids = order.Requirements.Select(r => r.Liquid).ToHashSet();
            Assert.False(liquids.Contains(LiquidKind.Yin) && liquids.Contains(LiquidKind.Yang), order.DefinitionId);
        });

        var hash = ContentPackV2Codec.ComputeHash(document);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, ContentPackV2Codec.ComputeHash(BaseDocument()));
        Assert.Matches("^[0-9a-f]{64}$", hash);

        // Canonical serialization round-trips to the same content hash.
        var normalized = ContentPackV2Codec.Serialize(document);
        var reparsed = ContentPackV2Codec.Parse(normalized);
        Assert.True(reparsed.Ok);
        Assert.Equal(hash, ContentPackV2Codec.ComputeHash(reparsed.Document!));
        Assert.Equal(normalized, ContentPackV2Codec.Serialize(reparsed.Document!));

        var report = ContentBalanceAnalyzer.Analyze(document);
        Assert.Equal(hash, report.ContentHash);
        Assert.Empty(report.Warnings);
        Assert.Equal(5, report.ShapeCount);
        Assert.Equal(30, report.RoleCount);
        Assert.Equal(15, report.ProducerCount);
        Assert.Equal(5, report.WorkbenchCount);
        Assert.Equal(12, report.OrderCount);
        Assert.Equal(6, report.WeaponCategoryCount);
        Assert.Equal(18, report.WeaponCount);
        Assert.Equal(6, report.SkillCount);
        Assert.Equal(0, report.UnratedOrderCount);
        Assert.Equal([1, 2, 3, 4, 5], report.DifficultyGrades.Select(g => g.Difficulty).ToArray());
        Assert.Equal(12, report.DifficultyGrades.Sum(g => g.OrderIds.Count));
        Assert.Equal("unmapped (Q5/DG5 pending)", report.RewardMapping);
        Assert.Equal(75, report.Combinations.TotalCombinations);
        Assert.True(report.Combinations.FeasibleCombinations > 0);
        Assert.True(report.Combinations.FeasibleCombinations < report.Combinations.TotalCombinations);
        Assert.Equal(report.Combinations.TotalCombinations, report.Combinations.Pairs.Count);

        // Balance report and its digest are deterministic and culture-invariant.
        var again = ContentBalanceAnalyzer.Analyze(BaseDocument());
        Assert.Equal(report.ReportDigest, again.ReportDigest);
        Assert.Equal(SerializeReport(report), SerializeReport(again));
    }

    [Fact]
    public void Invalid_content_reports_stable_readable_error_codes()
    {
        var empty = ContentPackV2Codec.Parse("");
        Assert.False(empty.Ok);
        Assert.Equal("content.json.empty", Assert.Single(empty.Errors).Code);

        var malformed = ContentPackV2Codec.Parse("{ not json");
        Assert.False(malformed.Ok);
        Assert.Equal("content.json.malformed", Assert.Single(malformed.Errors).Code);

        var notObject = ContentPackV2Codec.Parse("[]");
        Assert.False(notObject.Ok);
        Assert.Equal("content.root.notObject", Assert.Single(notObject.Errors).Code);

        // Unsupported content format version is rejected before any section is interpreted.
        var versionNode = JsonNode.Parse(BasePackJson)!.AsObject();
        versionNode["contentVersion"] = "1.0.0";
        var unsupported = ContentPackV2Codec.Parse(versionNode.ToJsonString());
        Assert.False(unsupported.Ok);
        Assert.Contains(unsupported.Errors, e => e.Code == "content.version.unsupported" && e.Path == "$.contentVersion");

        var oldVersion = JsonNode.Parse(BasePackJson)!.AsObject();
        oldVersion["contentVersion"] = "2.0.0";
        var oldVersionResult = ContentPackV2Codec.Parse(oldVersion.ToJsonString());
        Assert.False(oldVersionResult.Ok);
        Assert.Contains(oldVersionResult.Errors, e => e.Code == "content.version.unsupported" && e.Path == "$.contentVersion");

        // Missing module section (orders) is readable and path-addressed.
        var missingOrders = JsonNode.Parse(BasePackJson)!.AsObject();
        missingOrders.Remove("orders");
        var missing = ContentPackV2Codec.Parse(missingOrders.ToJsonString());
        Assert.False(missing.Ok);
        var missingError = Assert.Single(missing.Errors, e => e.Path == "$.orders");
        Assert.Equal("content.field.missing", missingError.Code);
        Assert.Contains("orders", missingError.Message, StringComparison.Ordinal);

        // Wrong JSON type for a role field.
        var wrongType = JsonNode.Parse(BasePackJson)!.AsObject();
        wrongType["roles"]![0]!["maxHp"] = "ten";
        var wrong = ContentPackV2Codec.Parse(wrongType.ToJsonString());
        Assert.False(wrong.Ok);
        Assert.Contains(wrong.Errors, e => e.Code == "content.field.type" && e.Path == "$.roles[0].maxHp");

        // Invalid enum value.
        var badEnum = JsonNode.Parse(BasePackJson)!.AsObject();
        badEnum["roles"]![0]!["liquid"] = "Plasma";
        var enumResult = ContentPackV2Codec.Parse(badEnum.ToJsonString());
        Assert.False(enumResult.Ok);
        Assert.Contains(enumResult.Errors, e => e.Code == "role.liquid.invalid" && e.Path == "$.roles[0].liquid");

        // Semantic module error: order requirement references an unregistered shape.
        var badOrder = JsonNode.Parse(BasePackJson)!.AsObject();
        badOrder["orders"]![0]!["requirements"]![0]!["shape"] = "unknown-shape";
        var semantic = ContentPackV2Codec.Parse(badOrder.ToJsonString());
        Assert.False(semantic.Ok);
        Assert.NotNull(semantic.Document);
        var semanticError = Assert.Single(semantic.Errors, e => e.Code == "order.requirement.shape.unknown");
        Assert.Equal("orders[0].requirements[0].shape", semanticError.Path);

        // Duplicate module template id is reported with its section path.
        var duplicateProducer = JsonNode.Parse(BasePackJson)!.AsObject();
        duplicateProducer["producers"]![1]!["definitionId"] = duplicateProducer["producers"]![0]!["definitionId"]!.GetValue<string>();
        var duplicate = ContentPackV2Codec.Parse(duplicateProducer.ToJsonString());
        Assert.False(duplicate.Ok);
        Assert.Contains(duplicate.Errors, e => e.Code == "pack.producer.duplicate" && e.Path == "producers[1].definitionId");

        // Invalid ruleset metadata is rejected structurally.
        var badRuleset = JsonNode.Parse(BasePackJson)!.AsObject();
        badRuleset["ruleset"]!["unitsPerSide"] = 4;
        var ruleset = ContentPackV2Codec.Parse(badRuleset.ToJsonString());
        Assert.False(ruleset.Ok);
        Assert.Contains(ruleset.Errors, e => e.Code == "ruleset.unitsPerSide.exceedsCells" && e.Path == "$.ruleset.unitsPerSide");
    }

    [Fact]
    public void Content_v2_1_catalogs_are_deterministic_and_reject_missing_duplicate_or_unknown_entries()
    {
        var document = BaseDocument();
        var categoryIds = document.WeaponCategories.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            ["axe_hammer", "bow_crossbow", "hidden_weapon", "long_weapon", "short_weapon", "sword_blade"],
            categoryIds.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(18, document.Weapons.Count);
        Assert.Equal(6, document.Skills.Count);
        Assert.All(document.Weapons, w => Assert.Contains(w.Category, categoryIds));
        Assert.All(document.Skills, s => Assert.Contains(s.Category, categoryIds));
        Assert.All(document.Roles, r => Assert.False(string.IsNullOrWhiteSpace(r.Persona)));

        var normalized = ContentPackV2Codec.Serialize(document);
        Assert.Contains("\"weaponCategories\":", normalized, StringComparison.Ordinal);
        Assert.Contains("\"weapons\":", normalized, StringComparison.Ordinal);
        Assert.Contains("\"skills\":", normalized, StringComparison.Ordinal);
        Assert.Contains("\"persona\":", normalized, StringComparison.Ordinal);
        var reparsed = ContentPackV2Codec.Parse(normalized);
        Assert.True(reparsed.Ok);
        Assert.Equal(ContentPackV2Codec.ComputeHash(document), ContentPackV2Codec.ComputeHash(reparsed.Document!));

        // Missing and empty directories: structural vs semantic errors keep stable paths.
        var missingWeapons = JsonNode.Parse(BasePackJson)!.AsObject();
        missingWeapons.Remove("weapons");
        var missing = ContentPackV2Codec.Parse(missingWeapons.ToJsonString());
        Assert.False(missing.Ok);
        Assert.Contains(missing.Errors, e => e.Code == "content.field.missing" && e.Path == "$.weapons");

        var emptySkills = JsonNode.Parse(BasePackJson)!.AsObject();
        emptySkills["skills"] = new JsonArray();
        var empty = ContentPackV2Codec.Parse(emptySkills.ToJsonString());
        Assert.False(empty.Ok);
        Assert.Contains(empty.Errors, e => e.Code == "pack.skills.empty" && e.Path == "skills");

        // Duplicate ids and unknown references are semantic content errors, not thrown exceptions.
        var duplicate = JsonNode.Parse(BasePackJson)!.AsObject();
        duplicate["weaponCategories"]!.AsArray().Add(duplicate["weaponCategories"]![0]!.DeepClone());
        duplicate["weapons"]!.AsArray().Add(duplicate["weapons"]![0]!.DeepClone());
        duplicate["skills"]!.AsArray().Add(duplicate["skills"]![0]!.DeepClone());
        var duplicateResult = ContentPackV2Codec.Parse(duplicate.ToJsonString());
        Assert.False(duplicateResult.Ok);
        Assert.Contains(duplicateResult.Errors, e => e.Code == "pack.weaponCategory.duplicate" && e.Path == "weaponCategories[6].id");
        Assert.Contains(duplicateResult.Errors, e => e.Code == "pack.weapon.duplicate" && e.Path == "weapons[18].id");
        Assert.Contains(duplicateResult.Errors, e => e.Code == "pack.skill.duplicate" && e.Path == "skills[6].id");

        var unknown = JsonNode.Parse(BasePackJson)!.AsObject();
        unknown["roles"]![0]!["weaponCategories"]![0] = "not-a-category";
        unknown["weapons"]![0]!["category"] = "not-a-category";
        unknown["skills"]![0]!["category"] = "not-a-category";
        var unknownResult = ContentPackV2Codec.Parse(unknown.ToJsonString());
        Assert.False(unknownResult.Ok);
        Assert.Contains(unknownResult.Errors, e => e.Code == "role.weaponCategory.unknown" && e.Path == "roles[0].weaponCategories[0]");
        Assert.Contains(unknownResult.Errors, e => e.Code == "weapon.category.unknown" && e.Path == "weapons[0].category");
        Assert.Contains(unknownResult.Errors, e => e.Code == "skill.category.unknown" && e.Path == "skills[0].category");

        // Invalid values and enums are addressed by their JSON paths.
        var invalidWeapon = JsonNode.Parse(BasePackJson)!.AsObject();
        invalidWeapon["weapons"]![0]!["hitCount"] = 0;
        var invalidWeaponResult = ContentPackV2Codec.Parse(invalidWeapon.ToJsonString());
        Assert.False(invalidWeaponResult.Ok);
        Assert.Contains(invalidWeaponResult.Errors, e => e.Code == "weapon.hitCount.invalid" && e.Path == "weapons[0].hitCount");

        var invalidWeaponEnum = JsonNode.Parse(BasePackJson)!.AsObject();
        invalidWeaponEnum["weapons"]![0]!["targetMode"] = "Triangle";
        var invalidWeaponEnumResult = ContentPackV2Codec.Parse(invalidWeaponEnum.ToJsonString());
        Assert.False(invalidWeaponEnumResult.Ok);
        Assert.Contains(invalidWeaponEnumResult.Errors, e => e.Code == "weapon.targetMode.invalid" && e.Path == "$.weapons[0].targetMode");

        var invalidSkill = JsonNode.Parse(BasePackJson)!.AsObject();
        invalidSkill["skills"]![0]!["maxTargets"] = 0;
        var invalidSkillResult = ContentPackV2Codec.Parse(invalidSkill.ToJsonString());
        Assert.False(invalidSkillResult.Ok);
        Assert.Contains(invalidSkillResult.Errors, e => e.Code == "skill.maxTargets.invalid" && e.Path == "skills[0].maxTargets");

        var invalidSkillEnum = JsonNode.Parse(BasePackJson)!.AsObject();
        invalidSkillEnum["skills"]![0]!["effect"] = "Banish";
        var invalidSkillEnumResult = ContentPackV2Codec.Parse(invalidSkillEnum.ToJsonString());
        Assert.False(invalidSkillEnumResult.Ok);
        Assert.Contains(invalidSkillEnumResult.Errors, e => e.Code == "skill.effect.invalid" && e.Path == "$.skills[0].effect");

        var blankPersona = JsonNode.Parse(BasePackJson)!.AsObject();
        blankPersona["roles"]![0]!["persona"] = " ";
        var blankPersonaResult = ContentPackV2Codec.Parse(blankPersona.ToJsonString());
        Assert.False(blankPersonaResult.Ok);
        Assert.Contains(blankPersonaResult.Errors, e => e.Code == "role.persona.empty" && e.Path == "roles[0].persona");

        // A declared but currently unused category is legal: S1-b validates references, not squads.
        var unusedCategory = JsonNode.Parse(BasePackJson)!.AsObject();
        unusedCategory["weaponCategories"]!.AsArray().Add(new JsonObject { ["id"] = "unused", ["name"] = "未用类别" });
        var unusedResult = ContentPackV2Codec.Parse(unusedCategory.ToJsonString());
        Assert.True(unusedResult.Ok, string.Join("; ", unusedResult.Errors.Select(e => $"{e.Code}@{e.Path}")));
    }

    [Fact]
    public void Balance_report_marks_unrated_orders_and_never_invents_reward_rules()
    {
        var document = BaseDocument();
        var withUnrated = document with
        {
            Pack = document.Pack with
            {
                Orders =
                [
                    .. document.Pack.Orders,
                    new OrderModuleDefinition(
                        "order.unrated",
                        OrderType.A,
                        [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 1)],
                        Difficulty: 0),
                ],
            },
        };

        var report = ContentBalanceAnalyzer.Analyze(withUnrated);
        Assert.Equal(1, report.UnratedOrderCount);
        var warning = Assert.Single(report.Warnings);
        Assert.Equal("balance.order.unrated", warning.Code);
        Assert.Equal("orders[order.unrated]", warning.Path);
        Assert.Equal(ContentBalanceAnalyzer.PendingRewardMapping, report.RewardMapping);
        Assert.DoesNotContain("rating", SerializeReport(report), StringComparison.OrdinalIgnoreCase);

        var second = ContentBalanceAnalyzer.Analyze(withUnrated);
        Assert.Equal(report.ReportDigest, second.ReportDigest);
        Assert.NotEqual(ContentBalanceAnalyzer.Analyze(document).ReportDigest, report.ReportDigest);
    }

    [Fact]
    public void Module_combination_enumeration_is_structural_and_deterministic()
    {
        var document = BaseDocument();
        var woodJarYin = document.Producers.Single(p => p.DefinitionId == "prod.wood.jar.yin");
        var fireJarYang = document.Producers.Single(p => p.DefinitionId == "prod.fire.jar.yang");
        var woodLiquid = document.Producers.Single(p => p.DefinitionId == "prod.wood.liquid");
        var woodBench = document.Workbenches.Single(w => w.DefinitionId == "wb.main.wood");
        var fireBench = document.Workbenches.Single(w => w.DefinitionId == "wb.main.fire");

        Assert.True(ContentBalanceAnalyzer.CheckCompatibility(woodJarYin, woodBench).Compatible);
        var rejectedShape = ContentBalanceAnalyzer.CheckCompatibility(fireJarYang, woodBench);
        Assert.False(rejectedShape.Compatible);
        Assert.Equal("producer.shape.notAccepted", rejectedShape.Reason);
        Assert.True(ContentBalanceAnalyzer.CheckCompatibility(woodLiquid, fireBench).Compatible);

        var first = ContentBalanceAnalyzer.EnumerateCombinations(document.Producers, document.Workbenches);
        var second = ContentBalanceAnalyzer.EnumerateCombinations(
            document.Producers.Reverse().ToArray(),
            document.Workbenches.Reverse().ToArray());
        Assert.Equal(first.TotalCombinations, second.TotalCombinations);
        Assert.Equal(first.FeasibleCombinations, second.FeasibleCombinations);
        Assert.Equal(
            first.Pairs.Select(p => $"{p.ProducerId}|{p.WorkbenchId}|{p.Compatible}|{p.Reason}"),
            second.Pairs.Select(p => $"{p.ProducerId}|{p.WorkbenchId}|{p.Compatible}|{p.Reason}"));

        // A pack whose templates cannot combine produces an explicit readable warning.
        var incompatible = document with
        {
            Pack = document.Pack with
            {
                Workbenches =
                [
                    new WorkbenchModuleDefinition(
                        "wb.none",
                        WorkbenchSlot.Main,
                        1,
                        1,
                        [new ShapeId("metal")],
                        [],
                        [LiquidKind.Yang],
                        LiquidKind.Yang,
                        0),
                ],
                Producers =
                [
                    new ProducerModuleDefinition(
                        "prod.wood.jar.yin.only",
                        4,
                        ProducerOutputKind.Jar,
                        1,
                        1,
                        new ShapeId("wood"),
                        LiquidKind.Yin),
                ],
            },
        };
        var report = ContentBalanceAnalyzer.Analyze(incompatible);
        Assert.Equal(1, report.Combinations.TotalCombinations);
        Assert.Equal(0, report.Combinations.FeasibleCombinations);
        Assert.Contains(report.Warnings, w => w.Code == "balance.combinations.none");
        Assert.Equal(
            "balance.order.unrated",
            ContentBalanceAnalyzer.Analyze(document with
            {
                Pack = document.Pack with
                {
                    Orders = [new OrderModuleDefinition("order.d0", OrderType.A, [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 1)])],
                },
            }).Warnings.Single().Code);
    }
}

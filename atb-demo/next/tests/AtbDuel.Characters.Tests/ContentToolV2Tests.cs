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

    private static IReadOnlyList<ProducerModuleDefinition> Producers(ContentPackV2 document)
        => ContentBalanceAnalyzer.DistinctProducers(document.Pack);

    private static IReadOnlyList<WorkbenchModuleDefinition> Workbenches(ContentPackV2 document)
        => ContentBalanceAnalyzer.DistinctWorkbenches(document.Pack);

    private static IReadOnlyList<OrderModuleDefinition> Orders(ContentPackV2 document)
        => ContentBalanceAnalyzer.DistinctOrders(document.Pack);

    private static string SerializeReport(ContentBalanceReport report)
        => JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void Base_v2_content_pack_parses_with_zero_errors_and_stable_hash()
    {
        var parsed = ContentPackV2Codec.Parse(BasePackJson);
        Assert.True(parsed.Ok);
        Assert.Empty(parsed.Errors);
        var document = Assert.IsType<ContentPackV2>(parsed.Document);

        Assert.Equal("2.7.0", document.ContentVersion);
        Assert.Equal("base", document.PackId);
        Assert.Equal("2.7.0", document.Version);
        Assert.Equal(5, document.Shapes.Shapes.Count);
        Assert.Equal(30, document.Roles.Count);
        Assert.Equal(20, Producers(document).Count);
        Assert.Equal(3, Workbenches(document).Count);
        Assert.Equal(12, Orders(document).Count);
        Assert.All(document.Roles, role => Assert.NotNull(role.World));
        Assert.Equal(6, document.WeaponCategories.Count);
        Assert.Equal(18, document.Weapons.Count);
        Assert.Equal(12, document.Skills.Count);
        Assert.All(document.Roles, role => Assert.False(string.IsNullOrWhiteSpace(role.Persona)));
        Assert.All(document.Skills.Where(skill => skill.Id.StartsWith("sk_role_", StringComparison.Ordinal)), skill =>
        {
            Assert.Equal(SkillKind.Character, skill.Kind);
            Assert.Equal(6, skill.InventoryCopies);
        });
        Assert.All(document.Skills.Where(skill => !skill.Id.StartsWith("sk_role_", StringComparison.Ordinal)), skill =>
        {
            Assert.Equal(SkillKind.Weapon, skill.Kind);
            Assert.Equal(6, skill.InventoryCopies);
        });
        Assert.Equal(new ContentRuleset(3, 3,6, 2, 64), document.Ruleset);
        Assert.Equal(["c01", "c30"], [document.Roles[0].Id, document.Roles[^1].Id]);
        Assert.All(Orders(document), order =>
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
        Assert.True(reparsed.Ok, string.Join("; ", reparsed.Errors.Select(e => $"{e.Code}@{e.Path}:{e.Message}")));
        Assert.Equal(hash, ContentPackV2Codec.ComputeHash(reparsed.Document!));
        Assert.Equal(normalized, ContentPackV2Codec.Serialize(reparsed.Document!));
        var planGrants = document.Weapons.SelectMany(weapon => weapon.DefaultSkillOrderPlans ?? []).ToArray();
        Assert.Equal(36, planGrants.Length);
        Assert.All(Orders(document), order => Assert.Null(order.SkillId));
        Assert.All(planGrants, grant =>
        {
            var skill = document.Skills.Single(item => item.Id == grant.SkillDefinitionId);
            var order = Orders(document).Single(item => item.DefinitionId == grant.OrderDefinitionId);
            var totalJars = order.Requirements.Sum(requirement => (long)requirement.Count);
            var tier = SkillPowerTierResolver.ResolveForResourceDemand(skill, totalJars);
            Assert.NotNull(tier);
            Assert.Equal(order.Difficulty, grant.Difficulty);
            Assert.True(totalJars >= tier!.MinimumTotalJars);
        });
        Assert.All(document.Roles, role => Assert.Null(role.World.Order.SkillId));

        // Skill-plan grants, not order definitions, carry the binding. Invalid references fail closed.
        var invalidGrant = JsonNode.Parse(normalized)!.AsObject();
        invalidGrant["weapons"]!.AsArray()[0]!["defaultSkillOrderPlans"]!.AsArray()[0]!["skillDefinitionId"] = "missing-skill";
        var invalidPlan = ContentPackV2Codec.Parse(invalidGrant.ToJsonString());
        Assert.False(invalidPlan.Ok);
        Assert.Contains("skillOrderPlan.skillUnknown", invalidPlan.Errors.Select(error => error.Code));
        var oldVersion = ContentPackV2Codec.Parse(normalized.Replace("\"contentVersion\": \"2.7.0\"", "\"contentVersion\": \"2.5.0\"", StringComparison.Ordinal));
        Assert.False(oldVersion.Ok);
        Assert.Contains("content.version.unsupported", oldVersion.Errors.Select(e => e.Code));
        Assert.Equal("2.7.0", ContentPackV2.SupportedContentVersion);

        var report = ContentBalanceAnalyzer.Analyze(document);
        Assert.Equal(hash, report.ContentHash);
        Assert.Empty(report.Warnings);
        Assert.Equal(5, report.ShapeCount);
        Assert.Equal(30, report.RoleCount);
        Assert.Equal(20, report.ProducerCount);
        Assert.Equal(3, report.WorkbenchCount);
        Assert.Equal(12, report.OrderCount);
        Assert.Equal(6, report.WeaponCategoryCount);
        Assert.Equal(18, report.WeaponCount);
        Assert.Equal(12, report.SkillCount);
        Assert.Equal(0, report.UnratedOrderCount);
        Assert.Equal([2, 3, 4, 5], report.DifficultyGrades.Select(g => g.Difficulty).ToArray());
        Assert.Equal(12, report.DifficultyGrades.Sum(g => g.OrderIds.Count));
        Assert.All(planGrants, grant =>
        {
            var skill = document.Skills.Single(item => item.Id == grant.SkillDefinitionId);
            var order = Orders(document).Single(item => item.DefinitionId == grant.OrderDefinitionId);
            var totalJars = order.Requirements.Sum(requirement => (long)requirement.Count);
            Assert.NotNull(SkillPowerTierResolver.ResolveForResourceDemand(skill, totalJars));
        });
        Assert.Equal("unmapped (Q5/DG5 pending)", report.RewardMapping);
        Assert.Equal(60, report.Combinations.TotalCombinations);
        Assert.True(report.Combinations.FeasibleCombinations > 0);
        Assert.True(report.Combinations.FeasibleCombinations < report.Combinations.TotalCombinations);
        Assert.Equal(report.Combinations.TotalCombinations, report.Combinations.Pairs.Count);

        // Balance report and its digest are deterministic and culture-invariant.
        var again = ContentBalanceAnalyzer.Analyze(BaseDocument());
        Assert.Equal(report.ReportDigest, again.ReportDigest);
        Assert.Equal(SerializeReport(report), SerializeReport(again));
    }

    [Fact]
    public void Skill_metadata_and_multidimensional_effect_profiles_round_trip_through_content_codec()
    {
        var json = JsonNode.Parse(BasePackJson)!.AsObject();
        json["roles"]![0]!["skillSlotCapacity"] = 2;
        json["weapons"]![0]!["skillSlotCapacity"] = 3;
        var skill = json["skills"]!.AsArray().First(node => node!["id"]!.GetValue<string>() == "sk_axe")!.AsObject();
        skill["kind"] = "Weapon";
        skill["defaultLevel"] = 3;
        skill["inventoryCopies"] = 8;
        skill["powerTiers"]![0]!["effectProfile"] = new JsonObject
        {
            ["effectMultiplier"] = 1.2m,
            ["range"] = 4,
            ["maxTargets"] = 3,
            ["targetMode"] = "Group",
            ["allowSelf"] = true,
        };

        var parsed = ContentPackV2Codec.Parse(json.ToJsonString());
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => $"{error.Code}@{error.Path}:{error.Message}")));
        Assert.Equal(2, parsed.Document!.Roles[0].SkillSlotCapacity);
        Assert.Equal(3, parsed.Document.Weapons[0].SkillSlotCapacity);
        var definition = parsed.Document.Skills.Single(item => item.Id == "sk_axe");
        Assert.Equal(SkillKind.Weapon, definition.Kind);
        Assert.Equal(3, definition.DefaultLevel);
        Assert.Equal(8, definition.InventoryCopies);
        var profile = Assert.IsType<SkillEffectProfileDefinition>(Assert.Single(definition.PowerTiers!).EffectProfile);
        Assert.Equal(1.2m, profile.EffectMultiplier);
        Assert.Equal(4, profile.Range);
        Assert.Equal(3, profile.MaxTargets);
        Assert.Equal(WeaponTargetMode.Group, profile.TargetMode);
        Assert.True(profile.AllowSelf);

        var serialized = ContentPackV2Codec.Serialize(parsed.Document);
        var reparsed = ContentPackV2Codec.Parse(serialized);
        Assert.True(reparsed.Ok, string.Join("; ", reparsed.Errors.Select(error => $"{error.Code}@{error.Path}:{error.Message}")));
        var roundTripped = reparsed.Document!.Skills.Single(item => item.Id == "sk_axe");
        Assert.Equal(definition.Kind, roundTripped.Kind);
        Assert.Equal(definition.DefaultLevel, roundTripped.DefaultLevel);
        Assert.Equal(definition.InventoryCopies, roundTripped.InventoryCopies);
        var roundTrippedProfile = Assert.Single(roundTripped.PowerTiers!).EffectProfile!;
        Assert.Equal(profile.EffectMultiplier, roundTrippedProfile.EffectMultiplier);
        Assert.Equal(profile.Range, roundTrippedProfile.Range);
        Assert.Equal(profile.MaxTargets, roundTrippedProfile.MaxTargets);
        Assert.Equal(profile.TargetMode, roundTrippedProfile.TargetMode);
        Assert.Equal(profile.AllowSelf, roundTrippedProfile.AllowSelf);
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

        // Missing factory-default reference is readable and path-addressed.
        var missingOrders = JsonNode.Parse(BasePackJson)!.AsObject();
        missingOrders["roles"]![0]!["defaults"]!.AsObject().Remove("orderId");
        var missing = ContentPackV2Codec.Parse(missingOrders.ToJsonString());
        Assert.False(missing.Ok);
        var missingError = Assert.Single(missing.Errors, e => e.Path == "$.roles[0].defaults.orderId");
        Assert.Equal("content.field.missing", missingError.Code);
        Assert.Contains("orderId", missingError.Message, StringComparison.Ordinal);

        // Wrong JSON type for a role field.
        var wrongType = JsonNode.Parse(BasePackJson)!.AsObject();
        wrongType["roles"]![0]!["maxHp"] = "ten";
        var wrong = ContentPackV2Codec.Parse(wrongType.ToJsonString());
        Assert.False(wrong.Ok);
        Assert.Contains(wrong.Errors, e => e.Code == "content.field.type" && e.Path == "$.roles[0].maxHp");

        // Invalid enum value.
        var badEnum = JsonNode.Parse(BasePackJson)!.AsObject();
        badEnum["roles"]![0]!["world"]!["liquid"] = "Plasma";
        var enumResult = ContentPackV2Codec.Parse(badEnum.ToJsonString());
        Assert.False(enumResult.Ok);
        Assert.Contains(enumResult.Errors, e => e.Code == "role.liquid.invalid" && e.Path == "$.roles[0].world.liquid");

        // Semantic library error: order requirement references an unregistered shape.
        var badOrder = JsonNode.Parse(BasePackJson)!.AsObject();
        badOrder["orders"]![0]!["requirements"]![0]!["shape"] = "unknown-shape";
        var semantic = ContentPackV2Codec.Parse(badOrder.ToJsonString());
        Assert.False(semantic.Ok);
        Assert.NotNull(semantic.Document);
        var semanticError = Assert.Single(semantic.Errors, e => e.Code == "order.requirement.shape.unknown");
        Assert.Equal("orders[0].requirements[0].shape", semanticError.Path);

        // Duplicate role id is reported with its role path.
        var duplicateRole = JsonNode.Parse(BasePackJson)!.AsObject();
        duplicateRole["roles"]![1]!["id"] = duplicateRole["roles"]![0]!["id"]!.GetValue<string>();
        var duplicate = ContentPackV2Codec.Parse(duplicateRole.ToJsonString());
        Assert.False(duplicate.Ok);
        Assert.Contains(duplicate.Errors, e => e.Code == "pack.role.duplicate" && e.Path == "roles[1].id");

        // v2.5: unitsPerSide is a legacy alias only; a stale value can never cap roster capacity.
        var badRuleset = JsonNode.Parse(BasePackJson)!.AsObject();
        badRuleset["ruleset"]!["unitsPerSide"] = 4;
        var ruleset = ContentPackV2Codec.Parse(badRuleset.ToJsonString());
        Assert.True(ruleset.Ok);
        Assert.Equal(3, ruleset.Document!.Ruleset.UnitsPerSide);
        Assert.Equal(ruleset.Document.Ruleset.CellsPerSide, ruleset.Document.Ruleset.UnitsPerSide);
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
        Assert.Equal(12, document.Skills.Count);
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
        Assert.Contains(duplicateResult.Errors, e => e.Code == "pack.skill.duplicate" && e.Path == "skills[12].id");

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
        var firstRole = document.Roles[0];
        var withUnrated = document with
        {
            Pack = document.Pack with
            {
                Roles =
                [
                    firstRole with
                    {
                        World = firstRole.World with
                        {
                            Order = new OrderModuleDefinition(
                                "order.unrated",
                                OrderType.A,
                                [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 1)],
                                Difficulty: 0,
                                SkillId: "sk_axe"),
                        },
                    },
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
        var woodJarYin = Producers(document).Single(p => p.DefinitionId == "prod.wood.jar.yin");
        var fireJarYang = Producers(document).Single(p => p.DefinitionId == "prod.fire.jar.yang");
        var woodLiquid = new ProducerModuleDefinition("prod.wood.liquid", 1, ProducerOutputKind.Liquid, 1, 2, null, LiquidKind.Yang);
        var woodBench = Workbenches(document).Single(w => w.DefinitionId == "wb.main.wood");
        var fireBench = Workbenches(document).Single(w => w.DefinitionId == "wb.main.fire");

        Assert.True(ContentBalanceAnalyzer.CheckCompatibility(woodJarYin, woodBench).Compatible);
        var rejectedShape = ContentBalanceAnalyzer.CheckCompatibility(fireJarYang, woodBench);
        Assert.False(rejectedShape.Compatible);
        Assert.Equal("producer.shape.notAccepted", rejectedShape.Reason);
        Assert.True(ContentBalanceAnalyzer.CheckCompatibility(woodLiquid, fireBench).Compatible);

        var first = ContentBalanceAnalyzer.EnumerateCombinations(Producers(document), Workbenches(document));
        var second = ContentBalanceAnalyzer.EnumerateCombinations(
            Producers(document).Reverse().ToArray(),
            Workbenches(document).Reverse().ToArray());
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
                ProducerLibrary = null,
                Roles =
                [
                    document.Roles[0] with
                    {
                        World = document.Roles[0].World with
                        {
                            Workbench = new WorkbenchModuleDefinition(
                                "wb.none",
                                WorkbenchSlot.Main,
                                1,
                                1,
                                [new ShapeId("metal")],
                                [],
                                [LiquidKind.Yang],
                                LiquidKind.Yang,
                                0),
                            Producer = new ProducerModuleDefinition(
                                "prod.wood.jar.yin.only",
                                4,
                                ProducerOutputKind.Jar,
                                1,
                                1,
                                new ShapeId("wood"),
                                LiquidKind.Yin),
                        },
                    },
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
                    Roles =
                    [
                        document.Roles[0] with
                        {
                            World = document.Roles[0].World with
                            {
                                Order = new OrderModuleDefinition(
                                    "order.d0",
                                    OrderType.A,
                                    [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 1)],
                                    SkillId: "sk_axe"),
                            },
                        },
                    ],
                },
            }).Warnings.Single().Code);
    }

    [Fact]
    public void Parsed_content_is_a_deep_read_only_snapshot()
    {
        var document = BaseDocument();

        Assert.IsNotType<RoleCoreDefinition[]>(document.Roles);
        Assert.IsNotType<string[]>(document.Roles[0].WeaponCategories);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<string>)document.Roles[0].WeaponCategories)[0] = "mutated-category");

        Assert.IsNotType<SkillPowerTierDefinition[]>(document.Skills[0].PowerTiers!);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<SkillPowerTierDefinition>)document.Skills[0].PowerTiers!)[0] =
                new SkillPowerTierDefinition(999, 999, 999));

        var workbench = document.Roles[0].World.Workbench;
        Assert.IsNotType<ShapeId[]>(workbench.MainShapes);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ShapeId>)workbench.MainShapes)[0] = new ShapeId("mutated"));

        var order = document.Roles[0].World.Order;
        Assert.IsNotType<OrderRequirement[]>(order.Requirements);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<OrderRequirement>)order.Requirements)[0] =
                new OrderRequirement(new ShapeId("mutated"), LiquidKind.Empty, 1));

        Assert.IsNotType<ShapeDefinition[]>(document.Shapes.Shapes);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ShapeDefinition>)document.Shapes.Shapes)[0] =
                new ShapeDefinition(new ShapeId("mutated"), "mutated", "?", "#000000"));

        var hash = ContentPackV2Codec.ComputeHash(document);
        Assert.Equal(hash, ContentPackV2Codec.ComputeHash(BaseDocument()));
    }


}

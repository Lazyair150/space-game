using System.Text.Json.Nodes;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// 档案 hydration 与 schema 迁移已移入 PlayerCollectionMigrator；
/// Store 只提供库存子域、定义与保存回调，并保留损坏档案保护。
/// </summary>
public sealed class PlayerCollectionMigratorTests
{
    [Fact]
    public void Unsupported_schema_preserves_archive_and_seeds_starter_characters()
    {
        var path = NewPath();
        File.WriteAllText(path, "{\"schemaVersion\":999,\"characters\":[]}");
        try
        {
            var content = LoadPack();
            var target = new StubMigrationTarget(path, content);
            PlayerCollectionMigrator.Load(target);

            Assert.Contains("archive.schema.unsupported:999", target.Warnings);
            Assert.Equal(content.Roles.Count * 2, target.CharacterInventory.Records.Count);
            Assert.Equal(0, target.SaveCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Current_schema_hydrates_valid_seat_inventories_without_schema_migration()
    {
        var path = NewPath();
        File.WriteAllText(path,
            "{\"schemaVersion\":11,\"characters\":[]," +
            "\"seatSkillInventories\":[{\"owner\":\"Player0\",\"instances\":[]},{\"owner\":\"Player1\",\"instances\":[]}]," +
            "\"seatWeaponInventories\":[{\"owner\":\"Player0\",\"instances\":[]},{\"owner\":\"Player1\",\"instances\":[]}]," +
            "\"seatArmorInventories\":[{\"owner\":\"Player0\",\"instances\":[]},{\"owner\":\"Player1\",\"instances\":[]}]}");
        try
        {
            var content = LoadPack();
            var target = new StubMigrationTarget(path, content);
            PlayerCollectionMigrator.Load(target);

            Assert.DoesNotContain(target.Warnings, warning => warning.StartsWith("archive.schema", StringComparison.Ordinal));
            Assert.DoesNotContain(target.Warnings, warning => warning.StartsWith("archive.character", StringComparison.Ordinal));
            Assert.Equal(content.Roles.Count * 2, target.CharacterInventory.Records.Count);
            // 空席位技能库存会按当前内容定义对账补齐；武器/护甲库存则保留玩家有意设置的空态。
            Assert.NotEmpty(target.SkillInventory.Inventories[PlayerSide.Player0]);
            Assert.Empty(target.WeaponInventory.Inventories[PlayerSide.Player0].Instances);
            Assert.Empty(target.ArmorInventory.Inventories[PlayerSide.Player1].Instances);
            Assert.Equal(0, target.SaveCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Schema_three_archive_migrates_seat_skill_inventories_and_inline_loadout()
    {
        var path = NewPath();
        File.WriteAllText(path, SchemaThreeArchive().ToJsonString());
        try
        {
            var content = LoadPack();
            var target = new StubMigrationTarget(path, content);
            PlayerCollectionMigrator.Load(target);

            Assert.Empty(target.Warnings);
            var character = Assert.Single(target.CharacterInventory.Records.Values);
            Assert.Equal("char-schema3-1", character.CharacterInstanceId);
            // 3 版没有 profile 字段：按角色模板派生，不算档案异常。
            Assert.NotNull(character.Profile);
            // 内联编成被提升为独立编成记录。
            Assert.True(target.CharacterCompositions.TryGet("char-schema3-1", out var selection));
            Assert.Equal("w09", selection.CurrentWeaponId);
            // 3 版的席位技能库存保留原有身份。
            var axe = Assert.Single(target.SkillInventory.Inventories[PlayerSide.Player0],
                instance => instance.DefinitionId == "sk_axe");
            Assert.Equal("seat:0/skill:sk_axe", axe.Id.Value);
            // 迁移成功后必须把升级后的档案写回磁盘。
            Assert.True(target.SaveCount > 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Schema_three_archive_is_upgraded_to_the_current_schema_on_disk()
    {
        var path = NewPath();
        File.WriteAllText(path, SchemaThreeArchive().ToJsonString());
        try
        {
            var content = LoadPack();
            using var store = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);

            Assert.Null(store.LoadWarning);
            var owned = Assert.Single(store.GetFor(PlayerSide.Player0));
            Assert.Equal("char-schema3-1", owned.CharacterInstanceId);
            Assert.NotNull(owned.Profile);
            Assert.NotNull(owned.Loadout);
            Assert.Contains(store.GetSkillInventory(PlayerSide.Player0).Instances,
                instance => instance.Id.Value == "seat:0/skill:sk_axe");

            var migrated = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.Equal(PlayerCharacterCollectionStore.CurrentSchemaVersion, migrated["schemaVersion"]!.GetValue<int>());
            Assert.Null(migrated["skillInventories"]);
            Assert.Equal(2, migrated["seatSkillInventories"]!.AsArray().Count);
            Assert.Null(migrated["characters"]!.AsArray()[0]!["loadout"]);
            var composition = Assert.Single(migrated["compositions"]!.AsArray());
            Assert.Equal("char-schema3-1", composition!["characterInstanceId"]!.GetValue<string>());
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".lock");
        }
    }

    [Fact]
    public void Schema_three_archive_with_an_unknown_role_preserves_the_original_file()
    {
        var path = NewPath();
        var original = SchemaThreeArchive(roleId: "c99-removed").ToJsonString();
        File.WriteAllText(path, original);
        try
        {
            var content = LoadPack();
            using var store = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);

            Assert.Equal("archive.character.invalid", store.LoadWarning);
            // 原档案逐字节保持不变。
            Assert.Equal(original, File.ReadAllText(path));
            // 只读保护下写入被拒绝。
            Assert.Throws<HostConflictException>(() => store.Create(PlayerSide.Player0, content.Roles[0].Id, null));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".lock");
        }
    }

    [Fact]
    public void Schema_three_archive_declaring_later_layout_keys_is_preserved_as_anomalous()
    {
        var path = NewPath();
        var archive = SchemaThreeArchive();
        // 自述 3 版却带有 6+ 的席位技能库存键：档案自相矛盾。
        archive["seatSkillInventories"] = new JsonArray
        {
            new JsonObject { ["owner"] = "Player0", ["instances"] = new JsonArray() },
        };
        var original = archive.ToJsonString();
        File.WriteAllText(path, original);
        try
        {
            var content = LoadPack();
            using var store = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);

            Assert.Equal("archive.schema.layoutMismatch:3", store.LoadWarning);
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".lock");
        }
    }

    /// <summary>
    /// 构造 schema 3 档案：角色没有 profile 字段，编成内联在角色记录上，
    /// 技能库存放在顶层 skillInventories 并按席位所有。
    /// </summary>
    private static JsonObject SchemaThreeArchive(string roleId = "c09")
    {
        return new JsonObject
        {
            ["schemaVersion"] = 3,
            ["characters"] = new JsonArray
            {
                new JsonObject
                {
                    ["characterInstanceId"] = "char-schema3-1",
                    ["owner"] = "Player0",
                    ["roleId"] = roleId,
                    ["name"] = "云中鹤",
                    ["loadout"] = new JsonObject
                    {
                        ["roleId"] = roleId,
                        ["cell"] = 0,
                        ["currentWeaponId"] = "w09",
                        ["reserveWeaponId"] = "w10",
                        ["producers"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["key"] = "p1",
                                ["definition"] = new JsonObject
                                {
                                    ["definitionId"] = "prod.metal.jar.yin",
                                    ["intervalTicks"] = 4,
                                    ["outputKind"] = "EmptyJar",
                                    ["amountPerCycle"] = 1,
                                    ["bufferCapacity"] = 2,
                                    ["shape"] = new JsonObject { ["value"] = "metal" },
                                    ["liquid"] = "Empty",
                                },
                                ["enabled"] = true,
                            },
                        },
                        ["workbenches"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["key"] = "w1",
                                ["definition"] = new JsonObject
                                {
                                    ["definitionId"] = "wb.main.fire",
                                    ["slot"] = "Main",
                                    ["jarCapacity"] = 6,
                                    ["liquidCapacity"] = 6,
                                    ["mainShapes"] = new JsonArray
                                    {
                                        new JsonObject { ["value"] = "fire" },
                                        new JsonObject { ["value"] = "metal" },
                                    },
                                    ["extraShapes"] = new JsonArray
                                    {
                                        new JsonObject { ["value"] = "wood" },
                                    },
                                    ["acceptedLiquids"] = new JsonArray { "Yin" },
                                    ["storedLiquidType"] = "Yin",
                                    ["storedLiquidCount"] = 0,
                                },
                                ["enabled"] = true,
                            },
                        },
                        ["characterSkillInstanceIds"] = new JsonArray(),
                        ["currentWeaponSkillInstanceIds"] = new JsonArray(),
                        ["reserveWeaponSkillInstanceIds"] = new JsonArray(),
                        ["characterInstanceId"] = "char-schema3-1",
                        ["currentWeaponInstanceId"] = "weapon:seat0:slot0:current:w09",
                        ["reserveWeaponInstanceId"] = "weapon:seat0:slot0:reserve:w10",
                        ["armorIds"] = null,
                    },
                },
            },
            ["skillInventories"] = new JsonArray
            {
                new JsonObject
                {
                    ["owner"] = "Player0",
                    ["instances"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["id"] = new JsonObject { ["value"] = "seat:0/skill:sk_axe" },
                            ["definitionId"] = "sk_axe",
                            ["kind"] = "Weapon",
                            ["orders"] = new JsonArray(),
                        },
                        new JsonObject
                        {
                            ["id"] = new JsonObject { ["value"] = "seat:0/skill:sk_role_bow" },
                            ["definitionId"] = "sk_role_bow",
                            ["kind"] = "Character",
                            ["orders"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["id"] = "order-1",
                                    ["requirements"] = new JsonArray
                                    {
                                        new JsonObject
                                        {
                                            ["shape"] = new JsonObject { ["value"] = "metal" },
                                            ["liquid"] = "Empty",
                                            ["count"] = 5,
                                        },
                                    },
                                    ["enabled"] = true,
                                    ["totalJars"] = 5,
                                },
                            },
                        },
                    },
                },
                new JsonObject
                {
                    ["owner"] = "Player1",
                    ["instances"] = new JsonArray(),
                },
            },
        };
    }

    private static string NewPath()
        => Path.Combine(Path.GetTempPath(), "atb-migrator-" + Guid.NewGuid().ToString("N") + ".json");

    private static ContentPackV2 LoadPack()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok);
                return parsed.Document!;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("content/base.v2.json not found.");
    }

    private sealed class StubMigrationTarget : IPlayerCollectionMigrationTarget
    {
        public StubMigrationTarget(string path, ContentPackV2 content)
        {
            ArchivePath = path;
            Roles = content.Roles.ToDictionary(role => role.Id, StringComparer.Ordinal);
            SkillDefinitions = content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
            WeaponDefinitions = content.Weapons.ToDictionary(weapon => weapon.Id, StringComparer.Ordinal);
            ArmorDefinitions = content.ArmorLibrary.ToDictionary(armor => armor.Id, StringComparer.Ordinal);
            WeaponCategoryIds = content.WeaponCategories.Select(category => category.Id).ToArray();
            Shapes = content.Shapes;
            SkillInventory = new PlayerSkillInventory(SkillDefinitions);
            ArmorInventory = new PlayerArmorInventory(ArmorDefinitions);
        }

        public string? ArchivePath { get; }
        public IReadOnlyDictionary<string, RoleCoreDefinition> Roles { get; }
        public IReadOnlyDictionary<string, SkillDefinition> SkillDefinitions { get; }
        public IReadOnlyDictionary<string, WeaponDefinition> WeaponDefinitions { get; }
        public IReadOnlyDictionary<string, ArmorDefinition> ArmorDefinitions { get; }
        public IReadOnlyCollection<string> WeaponCategoryIds { get; }
        public ShapeCatalog Shapes { get; }
        public PlayerCharacterInventory CharacterInventory { get; } = new();
        public PlayerCharacterCompositionStore CharacterCompositions { get; } = new();
        public PlayerSkillInventory SkillInventory { get; }
        public PlayerWeaponInventory WeaponInventory { get; } = new();
        public PlayerArmorInventory ArmorInventory { get; }
        public bool ArchivePreserved { get; private set; }
        public List<string> Warnings { get; } = [];
        public int SaveCount { get; private set; }

        public void PreserveArchive(string reason)
        {
            ArchivePreserved = true;
            Warnings.Add(reason);
        }

        public void Save() => SaveCount++;
        public void RebuildWeaponInventory(PlayerSide owner, IEnumerable<PlayerCharacterCollectionStore.WeaponInstanceSeed> seeds) { }

        /// <summary>与真实 Store 同义：为旧版定义级武器引用补建席位武器个体。</summary>
        public PreparationSlotSelection EnsureWeaponInstances(PlayerSide owner, string characterInstanceId, PreparationSlotSelection selection, bool migrateLegacyIds)
        {
            string? Ensure(string? definitionId, string? instanceId, string slot)
            {
                if (string.IsNullOrWhiteSpace(definitionId))
                    return null;
                if (!WeaponDefinitions.TryGetValue(definitionId, out var definition))
                    throw new InvalidOperationException($"Unknown weapon definition '{definitionId}'.");
                var id = migrateLegacyIds
                    ? $"weapon:migrated:{owner}:{characterInstanceId}:{slot}:{definitionId}"
                    : instanceId ?? $"weapon:{Guid.NewGuid():N}";
                var key = new WeaponInstanceId(id);
                if (!WeaponInventory.Inventories[owner].TryGet(key, out _))
                {
                    WeaponInventory.Inventories[owner] = WeaponInventory.Inventories[owner]
                        .Add(new WeaponInstance(key, definition, SkillInventory.WeaponRegistries[owner]));
                }
                return id;
            }

            return selection with
            {
                CurrentWeaponInstanceId = Ensure(selection.CurrentWeaponId, selection.CurrentWeaponInstanceId, "current"),
                ReserveWeaponInstanceId = Ensure(selection.ReserveWeaponId, selection.ReserveWeaponInstanceId, "reserve"),
            };
        }

        public PreparationSlotSelection EnsureArmorInstances(PlayerSide owner, string characterInstanceId, PreparationSlotSelection selection, bool migrateLegacyIds) => selection;
        public void MigrateWeaponSkillSlotsFromCompositions() { }
    }
}

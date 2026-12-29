using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// The persisted player collection is never silently reset or overwritten when content no longer
/// recognizes an archive entry. Valid entries remain usable in memory and the original file stays
/// byte-for-byte intact for recovery.
/// </summary>
public sealed class CharacterCollectionArchiveTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Unknown_role_definition_preserves_archive_and_keeps_valid_characters()
    {
        var path = NewPath("atb-archive-role-");
        try
        {
            var baseline = await SeedArchiveAsync(path);
            var tampered = Transform(path, json =>
            {
                var node = JsonNode.Parse(json)!;
                node["characters"]![0]!["roleId"] = "c99-removed";
                return node.ToJsonString();
            });
            var removedId = JsonNode.Parse(tampered)!["characters"]![0]!["characterInstanceId"]!.GetValue<string>();

            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var kept = state!.CharacterCollection!.Characters
                .Select(character => character.CharacterInstanceId)
                .ToArray();

            Assert.Equal(File.ReadAllText(path), tampered);
            Assert.Equal(
                baseline.Where(id => id != removedId).OrderBy(id => id, StringComparer.Ordinal),
                kept.OrderBy(id => id, StringComparer.Ordinal));
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public async Task Unknown_skill_definition_preserves_archive_and_keeps_valid_characters()
    {
        var path = NewPath("atb-archive-skill-");
        try
        {
            var baseline = await SeedArchiveAsync(path);
            var tampered = Transform(path, json =>
            {
                var node = JsonNode.Parse(json)!;
                node["seatSkillInventories"]![0]!["instances"]![0]!["definitionId"] = "sk_removed";
                return node.ToJsonString();
            });

            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var kept = state!.CharacterCollection!.Characters
                .Select(character => character.CharacterInstanceId)
                .ToArray();

            Assert.Equal(File.ReadAllText(path), tampered);
            Assert.Equal(baseline, kept);
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public async Task Schema_four_character_archive_migrates_profiles_without_changing_instance_identity()
    {
        var path = NewPath("atb-archive-profile-migration-");
        try
        {
            var baseline = await SeedArchiveAsync(path);
            Transform(path, json =>
            {
                var node = JsonNode.Parse(json)!;
                node["schemaVersion"] = 4;
                node.AsObject().Remove("compositions");
                foreach (var character in node["characters"]!.AsArray())
                    character!.AsObject().Remove("profile");
                return node.ToJsonString();
            });

            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var migrated = JsonNode.Parse(File.ReadAllText(path))!;

            Assert.Equal(11, migrated["schemaVersion"]!.GetValue<int>());
            Assert.Equal(
                baseline.OrderBy(id => id, StringComparer.Ordinal),
                state!.CharacterCollection!.Characters
                    .Select(character => character.CharacterInstanceId)
                    .OrderBy(id => id, StringComparer.Ordinal));
            Assert.All(state.CharacterCollection.Characters, character =>
            {
                Assert.NotNull(character.Profile);
                Assert.True(character.Profile!.BaseTick > 0);
                Assert.True(character.Profile.MaxHp > 0);
            });
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public async Task Schema_five_character_skill_libraries_merge_into_seat_inventory_without_changing_instance_ids()
    {
        var path = NewPath("atb-seat-skill-migration-");
        try
        {
            await SeedArchiveAsync(path);
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            node["schemaVersion"] = 5;
            node.AsObject().Remove("compositions");
            var seatInventories = node["seatSkillInventories"]!.AsArray();
            var player0Inventory = seatInventories.Single(item => item!["owner"]!.GetValue<string>() == "Player0")!;
            var instances = player0Inventory["instances"]!.AsArray();
            var legacyIds = instances.Select(item => item!["id"]!["value"]!.GetValue<string>()).ToArray();
            var characters = node["characters"]!.AsArray()
                .Where(item => item!["owner"]!.GetValue<string>() == "Player0")
                .ToArray();
            var legacyLibraries = new JsonArray();
            for (var index = 0; index < characters.Length; index++)
            {
                var ownedInstances = index == 0
                    ? new JsonArray(instances.Select(item => item!.DeepClone()).ToArray())
                    : new JsonArray();
                legacyLibraries.Add(new JsonObject
                {
                    ["characterInstanceId"] = characters[index]!["characterInstanceId"]!.GetValue<string>(),
                    ["instances"] = ownedInstances,
                });
            }
            node.Remove("seatSkillInventories");
            node["characterSkillLibraries"] = legacyLibraries;
            File.WriteAllText(path, node.ToJsonString());

            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var inventory = state!.Preparation!.View.SkillInventory!;
            Assert.Equal(PlayerSide.Player0, inventory.Owner);
            Assert.Equal(legacyIds.OrderBy(id => id, StringComparer.Ordinal),
                inventory.Instances.Select(instance => instance.InstanceId).OrderBy(id => id, StringComparer.Ordinal));

            var migrated = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.Equal(11, migrated["schemaVersion"]!.GetValue<int>());
            Assert.Null(migrated["characterSkillLibraries"]);
            Assert.Equal(2, migrated["seatSkillInventories"]!.AsArray().Count);
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public async Task Schema_six_inline_loadout_migrates_to_independent_composition_record()
    {
        var path = NewPath("atb-composition-migration-");
        try
        {
            await SeedArchiveAsync(path);
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            node["schemaVersion"] = 6;
            node.AsObject().Remove("compositions");

            var player0 = node["characters"]!.AsArray()
                .First(item => item!["owner"]!.GetValue<string>() == "Player0")!;
            var characterId = player0["characterInstanceId"]!.GetValue<string>();
            var roleId = player0["roleId"]!.GetValue<string>();
            var seatInventory = node["seatSkillInventories"]!.AsArray()
                .Single(item => item!["owner"]!.GetValue<string>() == "Player0")!;
            var skillId = seatInventory["instances"]!.AsArray()
                .First(item => item!["kind"]!.GetValue<string>() == "Character")!["id"]!["value"]!.GetValue<string>();
            var weaponSkillId = seatInventory["instances"]!.AsArray()
                .First(item => item!["kind"]!.GetValue<string>() == "Weapon")!["id"]!["value"]!.GetValue<string>();
            player0["loadout"] = new JsonObject
            {
                ["roleId"] = roleId,
                ["cell"] = 0,
                ["currentWeaponId"] = "w01",
                ["reserveWeaponId"] = "w02",
                ["characterSkillInstanceIds"] = new JsonArray(skillId),
                ["currentWeaponSkillInstanceIds"] = new JsonArray(weaponSkillId),
                ["reserveWeaponSkillInstanceIds"] = new JsonArray(),
                ["characterInstanceId"] = characterId,
                ["currentWeaponInstanceId"] = "legacy-current-weapon",
                ["reserveWeaponInstanceId"] = "legacy-reserve-weapon",
                ["armorIds"] = new JsonArray(),
            };
            File.WriteAllText(path, node.ToJsonString());

            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var projected = Assert.Single(state!.CharacterCollection!.Characters,
                character => character.CharacterInstanceId == characterId);
            Assert.Equal([skillId], projected.Loadout!.CharacterSkillInstanceIds);
            Assert.Equal([weaponSkillId], projected.Loadout.CurrentWeaponSkillInstanceIds);

            var migrated = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.Equal(11, migrated["schemaVersion"]!.GetValue<int>());
            Assert.Null(migrated["characters"]!.AsArray()
                .Single(item => item!["characterInstanceId"]!.GetValue<string>() == characterId)!["loadout"]);
            var composition = Assert.Single(migrated["compositions"]!.AsArray());
            Assert.Equal(characterId, composition!["characterInstanceId"]!.GetValue<string>());
            Assert.Equal(skillId,
                composition["selection"]!["characterSkillInstanceIds"]![0]!.GetValue<string>());
            var migratedCurrentWeaponId = composition["selection"]!["currentWeaponInstanceId"]!.GetValue<string>();
            var migratedReserveWeaponId = composition["selection"]!["reserveWeaponInstanceId"]!.GetValue<string>();
            Assert.StartsWith($"weapon:migrated:Player0:{characterId}:current:w01", migratedCurrentWeaponId);
            Assert.StartsWith($"weapon:migrated:Player0:{characterId}:reserve:w02", migratedReserveWeaponId);
            var seatWeapons = migrated["seatWeaponInventories"]!.AsArray()
                .Single(item => item!["owner"]!.GetValue<string>() == "Player0")!["instances"]!.AsArray();
            var currentWeapon = Assert.Single(seatWeapons, item => item!["instanceId"]!.GetValue<string>() == migratedCurrentWeaponId);
            Assert.Equal("w01", currentWeapon!["definitionId"]!.GetValue<string>());
            Assert.Equal(weaponSkillId, currentWeapon["skillSlotInstanceIds"]![0]!.GetValue<string>());
            var reserveWeapon = Assert.Single(seatWeapons, item => item!["instanceId"]!.GetValue<string>() == migratedReserveWeaponId);
            Assert.Equal("w02", reserveWeapon!["definitionId"]!.GetValue<string>());
            Assert.Empty(composition["selection"]!["currentWeaponSkillInstanceIds"]!.AsArray());
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public async Task Unsupported_schema_preserves_archive_and_starts_with_in_memory_starters()
    {
        var path = NewPath("atb-archive-schema-");
        try
        {
            await SeedArchiveAsync(path);
            var tampered = Transform(path, json =>
            {
                var node = JsonNode.Parse(json)!;
                node["schemaVersion"] = 3;
                return node.ToJsonString();
            });

            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);

            Assert.Equal(File.ReadAllText(path), tampered);
            Assert.NotEmpty(state!.CharacterCollection!.Characters);
        }
        finally
        {
            Delete(path);
        }
    }


    [Fact]
    public async Task Schema_nine_weapon_instances_migrate_individual_profiles_and_keep_skill_slots()
    {
        var path = NewPath("atb-weapon-profile-migration-");
        try
        {
            using (var seedHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path))
            {
                var initial = await seedHost.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
                var created = await seedHost.Client.PostAsJsonAsync("/api/collection/weapon/create",
                    new HostWeaponInstanceCreateRequest
                    {
                        Revision = initial!.Preparation!.View.Revision,
                        DefinitionId = initial.Preparation.Weapons[0].Id,
                    },
                    JsonOptions,
                    TestContext.Current.CancellationToken);
                created.EnsureSuccessStatusCode();
            }
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            node["schemaVersion"] = 9;
            var weapons = node["seatWeaponInventories"]!.AsArray();
            var player0 = weapons.Single(item => item!["owner"]!.GetValue<string>() == "Player0")!;
            var weapon = player0["instances"]!.AsArray().FirstOrDefault();
            Assert.NotNull(weapon);
            var instanceId = weapon!["instanceId"]!.GetValue<string>();
            var definitionId = weapon["definitionId"]!.GetValue<string>();
            var skillSlots = weapon["skillSlotInstanceIds"]?.DeepClone();
            weapon.AsObject().Remove("profile");
            File.WriteAllText(path, node.ToJsonString());

            using var migratedHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var migratedState = await migratedHost.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            Assert.True(string.IsNullOrEmpty(migratedState!.CharacterCollection!.ArchiveWarning),
                migratedState.CharacterCollection.ArchiveWarning);
            var migrated = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.Equal(11, migrated["schemaVersion"]!.GetValue<int>());
            var persisted = migrated["seatWeaponInventories"]!.AsArray()
                .SelectMany(item => item!["instances"]!.AsArray())
                .Single(item => item!["instanceId"]!.GetValue<string>() == instanceId);
            Assert.Equal(definitionId, persisted!["definitionId"]!.GetValue<string>());
            Assert.NotNull(persisted["profile"]);
            Assert.Equal(skillSlots?.ToJsonString(), persisted["skillSlotInstanceIds"]?.ToJsonString());
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public async Task Schema_ten_armor_templates_migrate_to_distinct_seat_owned_individuals()
    {
        var path = NewPath("atb-armor-inventory-migration-");
        try
        {
            using (var seedHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path))
            {
                var state = await seedHost.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
                var characters = state!.CharacterCollection!.Characters.Take(2).ToArray();
                Assert.Equal(2, characters.Length);
                var armorId = state.Preparation!.Armors!.First().Id;
                var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                node["schemaVersion"] = 10;
                node.Remove("seatArmorInventories");
                var compositions = new JsonArray();
                for (var index = 0; index < characters.Length; index++)
                {
                    var character = characters[index];
                    compositions.Add(new JsonObject
                    {
                        ["characterInstanceId"] = character.CharacterInstanceId,
                        ["selection"] = new JsonObject
                        {
                            ["roleId"] = character.RoleId,
                            ["cell"] = index,
                            ["currentWeaponId"] = null,
                            ["reserveWeaponId"] = null,
                            ["producers"] = new JsonArray(),
                            ["workbenches"] = new JsonArray(),
                            ["characterSkillInstanceIds"] = new JsonArray(),
                            ["currentWeaponSkillInstanceIds"] = new JsonArray(),
                            ["reserveWeaponSkillInstanceIds"] = new JsonArray(),
                            ["characterInstanceId"] = character.CharacterInstanceId,
                            ["currentWeaponInstanceId"] = null,
                            ["reserveWeaponInstanceId"] = null,
                            ["armorIds"] = new JsonArray(armorId),
                            ["armorInstanceIds"] = null,
                        }
                    });
                }
                node["compositions"] = compositions;
                File.WriteAllText(path, node.ToJsonString());
            }

            using var migratedHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var migratedState = await migratedHost.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var charactersAfter = migratedState!.CharacterCollection!.Characters.Take(2).ToArray();
            var ids = charactersAfter.Select(character => Assert.Single(character.Loadout!.ArmorInstanceIds!)).ToArray();
            Assert.NotEqual(ids[0], ids[1]);
            Assert.True(string.IsNullOrEmpty(migratedState.CharacterCollection.ArchiveWarning), migratedState.CharacterCollection.ArchiveWarning);
            var persisted = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.Equal(11, persisted["schemaVersion"]!.GetValue<int>());
            var armorInstances = persisted["seatArmorInventories"]!.AsArray()
                .Single(item => item!["owner"]!.GetValue<string>() == "Player0")!["instances"]!.AsArray();
            Assert.Equal(2, armorInstances.Count);
            Assert.Equal(ids.OrderBy(id => id, StringComparer.Ordinal), armorInstances.Select(item => item!["instanceId"]!.GetValue<string>()).OrderBy(id => id, StringComparer.Ordinal));
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task Armor_inventory_create_profile_update_and_delete_round_trip_through_host()
    {
        var path = NewPath("atb-armor-crud-");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var initial = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var createdResponse = await host.Client.PostAsJsonAsync("/api/collection/armor/create", new HostArmorInstanceCreateRequest
            { Revision = initial!.Preparation!.View.Revision, DefinitionId = initial.Preparation.Armors!.First().Id }, JsonOptions, TestContext.Current.CancellationToken);
            createdResponse.EnsureSuccessStatusCode();
            var createdWrite = await createdResponse.Content.ReadFromJsonAsync<HostWriteResponse>(JsonOptions, TestContext.Current.CancellationToken);
            var created = createdWrite!.State;
            var armor = Assert.Single(created.CharacterCollection!.Armors!);
            var profile = armor.Profile! with { Name = armor.Profile.Name + " individual" };
            var updatedResponse = await host.Client.PostAsJsonAsync("/api/collection/armor/profile", new HostArmorProfileUpdateRequest
            { Revision = created.Preparation!.View.Revision, ArmorInstanceId = armor.InstanceId, Profile = profile }, JsonOptions, TestContext.Current.CancellationToken);
            updatedResponse.EnsureSuccessStatusCode();
            var updatedWrite = await updatedResponse.Content.ReadFromJsonAsync<HostWriteResponse>(JsonOptions, TestContext.Current.CancellationToken);
            var updated = updatedWrite!.State;
            Assert.Equal(profile.Name, Assert.Single(updated.CharacterCollection!.Armors!).Profile!.Name);
            var deleted = await host.Client.PostAsJsonAsync("/api/collection/armor/delete", new HostArmorInstanceDeleteRequest
            { Revision = updated.Preparation!.View.Revision, ArmorInstanceId = armor.InstanceId }, JsonOptions, TestContext.Current.CancellationToken);
            deleted.EnsureSuccessStatusCode();
            var finalWrite = await deleted.Content.ReadFromJsonAsync<HostWriteResponse>(JsonOptions, TestContext.Current.CancellationToken);
            Assert.Empty(finalWrite!.State.CharacterCollection!.Armors!);
        }
        finally { Delete(path); }
    }
    private static string NewPath(string prefix)
        => Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N") + ".json");

    private static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static async Task<string[]> SeedArchiveAsync(string path)
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
        var state = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
        return state!.CharacterCollection!.Characters
            .Select(character => character.CharacterInstanceId)
            .ToArray();
    }

    private static string Transform(string path, Func<string, string> mutate)
    {
        var result = mutate(File.ReadAllText(path));
        File.WriteAllText(path, result);
        return result;
    }
}

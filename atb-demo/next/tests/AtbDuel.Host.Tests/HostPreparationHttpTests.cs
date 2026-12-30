using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// Black-box acceptance for the default S1-c journey. A fresh Host must begin in the Authority's
/// two-seat preparation, never reveal the inactive seat's draft, and compile the revealed roster
/// once into the same ordinary battle surface used by every Authority intent.
/// </summary>
public sealed class HostPreparationHttpTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Character_profile_update_is_individual_persisted_without_mutating_template()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-character-profile-" + Guid.NewGuid().ToString("N") + ".json");
        var expectedBaseTick = 0;
        var originalTemplateBaseTick = 0;
        var characterInstanceId = "";
        var savedJarStocks = new[]
        {
            new CharacterJarStock("wood", LiquidKind.Yin, 1),
        };
        try
        {
            using (var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path))
            {
                var initial = await GetAsync<HostStateDto>(host.Client, "/api/state");
                var character = initial.CharacterCollection!.Characters
                    .First(item => item.Profile?.ResourceWorld is not null);
                characterInstanceId = character.CharacterInstanceId;
                var originalProfile = Assert.IsType<CharacterInstanceProfile>(character.Profile);
                var originalResource = Assert.IsType<CharacterResourceProfile>(originalProfile.ResourceWorld);
                var originalRole = Assert.Single(initial.Preparation!.Roles, role => role.Id == character.RoleId);
                originalTemplateBaseTick = originalRole.BaseTick;

                using var createSibling = await host.Client.PostAsJsonAsync(
                    "/api/collection/create",
                    new HostCharacterCreateRequest { Revision = initial.Preparation!.View.Revision, RoleId = character.RoleId, Name = "Profile sibling" },
                    JsonOptions,
                    TestContext.Current.CancellationToken);
                createSibling.EnsureSuccessStatusCode();
                var withSibling = await ReadWriteStateAsync(createSibling);
                var sibling = withSibling!.CharacterCollection!.Characters
                    .Single(item => item.CharacterInstanceId != characterInstanceId && item.RoleId == character.RoleId);
                var siblingBaseTick = sibling.Profile!.BaseTick;
                expectedBaseTick = originalProfile.BaseTick + 1;

                using var response = await host.Client.PostAsJsonAsync(
                    "/api/collection/profile",
                    new HostCharacterProfileUpdateRequest
                    {
                        Revision = withSibling.Preparation!.View!.Revision,
                        CharacterInstanceId = character.CharacterInstanceId,
                        Profile = originalProfile with
                        {
                            BaseTick = originalProfile.BaseTick + 1,
                            ResourceWorld = originalResource with { JarStocks = savedJarStocks },
                        },
                    },
                    JsonOptions,
                    TestContext.Current.CancellationToken);
                response.EnsureSuccessStatusCode();
                var updated = await ReadWriteStateAsync(response);
                var updatedCharacter = updated!.CharacterCollection!.Characters
                    .Single(item => item.CharacterInstanceId == character.CharacterInstanceId);
                Assert.Equal(expectedBaseTick, updatedCharacter.Profile!.BaseTick);
                Assert.Equal(savedJarStocks, updatedCharacter.Profile.ResourceWorld!.JarStocks);
                Assert.Equal(siblingBaseTick, updated.CharacterCollection.Characters
                    .Single(item => item.CharacterInstanceId == sibling.CharacterInstanceId).Profile!.BaseTick);
                Assert.Equal(originalRole.BaseTick, Assert.Single(updated.Preparation!.Roles, role => role.Id == character.RoleId).BaseTick);

            }

            using var restarted = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var reloaded = await GetAsync<HostStateDto>(restarted.Client, "/api/state");
            var persisted = reloaded.CharacterCollection!.Characters
                .Single(item => item.CharacterInstanceId == characterInstanceId);
            Assert.Equal(expectedBaseTick, persisted.Profile!.BaseTick);
            Assert.Equal(savedJarStocks, persisted.Profile.ResourceWorld!.JarStocks);
            Assert.Equal(originalTemplateBaseTick, reloaded.Preparation!.Roles
                .Single(role => role.Id == persisted.RoleId).BaseTick);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }


    [Fact]
    public async Task Weapon_profile_update_is_individual_persisted_and_does_not_mutate_template()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-weapon-profile-" + Guid.NewGuid().ToString("N") + ".json");
        string weaponInstanceId = "";
        string definitionId = "";
        string expectedName = "Tempered individual blade";
        var expectedRange = 0;
        try
        {
            using (var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path))
            {
                var initial = await GetAsync<HostStateDto>(host.Client, "/api/state");
                var prep = Assert.IsType<HostPreparationDto>(initial.Preparation);
                var originalWeaponIds = initial.CharacterCollection!.Weapons!.Select(item => item.InstanceId).ToHashSet(StringComparer.Ordinal);
                var definition = prep.Weapons[0];
                definitionId = definition.Id;
                var created = await PostAsync<HostStateDto>(host.Client, "/api/collection/weapon/create", new
                {
                    revision = prep.View.Revision,
                    definitionId,
                });
                var weapon = Assert.Single(created.CharacterCollection!.Weapons!, item =>
                    item.DefinitionId == definitionId && !originalWeaponIds.Contains(item.InstanceId));
                weaponInstanceId = weapon.InstanceId;
                var originalProfile = Assert.IsType<WeaponInstanceProfile>(weapon.Profile);
                expectedRange = originalProfile.Range + 1;
                var changedProfile = originalProfile with
                {
                    Name = expectedName,
                    Range = expectedRange,
                    TickModifier = originalProfile.TickModifier - 1,
                };

                var updated = await PostAsync<HostStateDto>(host.Client, "/api/collection/weapon/profile", new
                {
                    revision = created.Preparation!.View.Revision,
                    weaponInstanceId,
                    profile = changedProfile,
                });
                var updatedWeapon = Assert.Single(updated.CharacterCollection!.Weapons!, item => item.InstanceId == weaponInstanceId);
                Assert.Equal(expectedName, updatedWeapon.Name);
                Assert.Equal(expectedRange, updatedWeapon.Profile!.Range);
                Assert.Equal(originalProfile.TickModifier - 1, updatedWeapon.Profile.TickModifier);
                Assert.Equal(definition.Name, Assert.Single(updated.Preparation!.Weapons, item => item.Id == definitionId).Name);

                var sibling = await PostAsync<HostStateDto>(host.Client, "/api/collection/weapon/create", new
                {
                    revision = updated.Preparation!.View.Revision,
                    definitionId,
                });
                var retainedAfterInventoryRebuild = Assert.Single(sibling.CharacterCollection!.Weapons!,
                    item => item.InstanceId == weaponInstanceId);
                Assert.Equal(expectedName, retainedAfterInventoryRebuild.Profile!.Name);
                Assert.Equal(expectedRange, retainedAfterInventoryRebuild.Profile.Range);
            }

            using var restarted = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var reloaded = await GetAsync<HostStateDto>(restarted.Client, "/api/state");
            var persisted = Assert.Single(reloaded.CharacterCollection!.Weapons!, item => item.InstanceId == weaponInstanceId);
            Assert.Equal(expectedName, persisted.Name);
            Assert.Equal(expectedRange, persisted.Profile!.Range);
            Assert.Equal(definitionId, persisted.DefinitionId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Default_host_journey_completes_two_private_drafts_then_compiles_real_battle_over_http()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-collection-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var meta = await GetAsync<HostMetaDto>(client, "/api/meta");
        Assert.Equal("2.12.0", meta.Content.ContentVersion);
        Assert.Equal("双人本地热座：P0→P1 各自编成任意人数与库式整备，再由 Authority 一次编译并开始真实战斗", meta.Scenario);

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Null(state.View);
        Assert.Null(state.Draft);
        Assert.Empty(state.Events);
        var preparation = Assert.IsType<HostPreparationDto>(state.Preparation);
        var initialCollection = Assert.IsType<HostCharacterCollectionDto>(state.CharacterCollection);
        Assert.Equal(PlayerSide.Player0, initialCollection.Owner);
        Assert.Equal(preparation.Roles.Count, initialCollection.Characters.Count);
        Assert.Equal(initialCollection.Characters.Count, initialCollection.Characters.Select(character => character.CharacterInstanceId).Distinct(StringComparer.Ordinal).Count());
        var initialSkillInventory = Assert.IsType<PreparationSeatSkillInventoryView>(preparation.View.SkillInventory);
        Assert.Equal(PlayerSide.Player0, initialSkillInventory.Owner);
        var allInitialSkillInstanceIds = initialSkillInventory.Instances.Select(skill => skill.InstanceId).ToArray();
        Assert.Equal(22, allInitialSkillInstanceIds.Length);
        Assert.Equal(allInitialSkillInstanceIds.Length, allInitialSkillInstanceIds.Distinct(StringComparer.Ordinal).Count());
        Assert.All(allInitialSkillInstanceIds, id => Assert.StartsWith("skill:", id, StringComparison.Ordinal));
        var initialSkillInstanceIds = allInitialSkillInstanceIds;
        Assert.Equal(11, preparation.Roles.Count);
        Assert.Equal(22, preparation.Weapons.Count);
        Assert.NotEmpty(preparation.WeaponCategories);
        Assert.All(content.Document.Roles.Where(role => role.World is not null), role => Assert.NotNull(role.World));
        var worldlessRole = Assert.Single(content.Document.Roles, role => role.Id == "c11");
        Assert.Null(worldlessRole.World);
        Assert.Empty(worldlessRole.Defaults!.ProducerIds);
        Assert.Equal(string.Empty, worldlessRole.Defaults!.WorkbenchId);
        AssertPreparingView(preparation.View, PreparationStage.PreparingPlayer0, PlayerSide.Player0, revision: 0,
            player0Locked: false, player1Locked: false, canStartBattle: false);
        Assert.All(preparation.View.DraftSlots, AssertEmptyPrivateSlot);
        Assert.Empty(preparation.View.RevealedSlots);

        var incomplete = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = preparation.View.Revision,
        });
        Assert.False(incomplete.Accepted);
        Assert.Equal(PreparationRejectCode.IncompleteRoster, incomplete.Reject);
        Assert.Null(incomplete.Ack);
        Assert.Equal(0, incomplete.State.Preparation!.View.Revision);
        Assert.Null(incomplete.State.View);

        var preferredRoleId = ChooseRoster(state, seatIndex: 0, reverseRoles: false)[0].RoleId;
        using var staleCreate = await client.PostAsJsonAsync("/api/collection/create", new
        {
            revision = preparation.View.Revision - 1,
            roleId = preferredRoleId,
            name = "must not be created",
        }, JsonOptions, TestContext.Current.CancellationToken);
        // 修订过期是「输掉版本竞争」：不是请求错误，因此是 200 + 拒绝码 + 最新投影。
        Assert.Equal(HttpStatusCode.OK, staleCreate.StatusCode);
        var staleBody = await staleCreate.Content.ReadFromJsonAsync<HostWriteResponse>(
            JsonOptions, TestContext.Current.CancellationToken);
        Assert.NotNull(staleBody);
        Assert.False(staleBody!.Accepted);
        Assert.Equal(HostWriteResponse.StaleRevision, staleBody.Reject);
        var afterStaleCreate = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(initialCollection.Characters.Count, afterStaleCreate.CharacterCollection!.Characters.Count);
        Assert.Equal(preparation.View.Revision, afterStaleCreate.Preparation!.View.Revision);
        state = await PostAsync<HostStateDto>(client, "/api/collection/create", new
        {
            revision = preparation.View.Revision,
            roleId = preferredRoleId,
            name = "00 persistent individual",
        });
        var createdCharacter = Assert.Single(state.CharacterCollection!.Characters, character => character.Name == "00 persistent individual");
        Assert.Equal(PlayerSide.Player0, state.CharacterCollection.Owner);
        Assert.Null(createdCharacter.Loadout);

        var createdProfile = Assert.IsType<CharacterInstanceProfile>(createdCharacter.Profile);
        var createdResourceProfile = Assert.IsType<CharacterResourceProfile>(createdProfile.ResourceWorld);
        var initialJarStocks = content.Document.Shapes.Shapes
            .Select((shape, index) => new CharacterJarStock(shape.Id.Value, (LiquidKind)(index % 3), 1))
            .ToArray();
        var initialJarCapacity = Math.Max(initialJarStocks.Sum(stock => stock.Count), createdResourceProfile.ResourceZoneInitialCapacity);
        state = await PostAsync<HostStateDto>(client, "/api/collection/profile", new HostCharacterProfileUpdateRequest
        {
            Revision = state.Preparation!.View.Revision,
            CharacterInstanceId = createdCharacter.CharacterInstanceId,
            Profile = createdProfile with
            {
                ResourceWorld = createdResourceProfile with
                {
                    ResourceZoneInitialCapacity = initialJarCapacity,
                    JarStocks = initialJarStocks,
                },
            },
        });

        var player0 = ChooseRoster(state, seatIndex: 0, reverseRoles: false);
        Assert.Contains(player0, pick => pick.CharacterInstanceId == createdCharacter.CharacterInstanceId);
        state = await FillSeatAsync(client, preparation, player0);
        var configuredCharacter = Assert.Single(state.CharacterCollection!.Characters, character => character.CharacterInstanceId == createdCharacter.CharacterInstanceId);
        Assert.NotNull(configuredCharacter.Loadout);
        var player0Cells = new[] { 2, 3, 1 };
        for (var i = 0; i < player0.Length; i++)
        {
            var placed = await PostPreparationAsync(client, new
            {
                operation = "SetPosition",
                revision = state.Preparation!.View.Revision,
                slotIndex = player0[i].SlotIndex,
                cell = player0Cells[i],
            });
            Assert.True(placed.Accepted, placed.Reject.ToString());
            var placedSlot = placed.State.Preparation!.View.DraftSlots[player0[i].SlotIndex];
            Assert.Equal(player0Cells[i], placedSlot.Cell);
            Assert.Equal(player0[i].RoleId, placedSlot.RoleId);
            Assert.Equal(player0[i].CurrentWeaponId, placedSlot.CurrentWeaponId);
            state = placed.State;
        }
        player0 = player0.Select((pick, index) => pick with { Cell = player0Cells[index] }).ToArray();
        // Editing the character configuration after formation must not rewrite its position.
        var reconfigured = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = state.Preparation!.View.Revision,
            slotIndex = player0[0].SlotIndex,
            selection = ToSelection(player0[0]),
        });
        Assert.True(reconfigured.Accepted, reconfigured.Reject.ToString());
        Assert.Equal(player0[0].Cell, reconfigured.State.Preparation!.View.DraftSlots[player0[0].SlotIndex].Cell);
        state = reconfigured.State;
        Assert.Null(state.View);
        Assert.Empty(state.Preparation!.View.RevealedSlots);
        var locked0 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation.View.Revision,
        });
        Assert.True(locked0.Accepted, locked0.Reject.ToString());
        Assert.Equal(PreparationRejectCode.None, locked0.Reject);
        Assert.Null(locked0.Ack);
        Assert.Null(locked0.State.View);
        Assert.Equal(PreparationStage.PreparingPlayer1, locked0.State.Preparation!.View.Stage);
        Assert.Equal(PlayerSide.Player1, locked0.State.Preparation.View.ActingSeat);
        var player1SkillInventory = Assert.IsType<PreparationSeatSkillInventoryView>(locked0.State.Preparation.View.SkillInventory);
        Assert.Equal(PlayerSide.Player1, player1SkillInventory.Owner);
        var player1SkillInstanceIds = player1SkillInventory.Instances.Select(skill => skill.InstanceId).ToArray();
        Assert.False(initialSkillInstanceIds.SequenceEqual(player1SkillInstanceIds));
        Assert.True(locked0.State.Preparation.View.Player0Locked);
        Assert.False(locked0.State.Preparation.View.Player1Locked);
        Assert.False(locked0.State.Preparation.View.CanStartBattle);
        Assert.All(locked0.State.Preparation.View.DraftSlots, AssertEmptyPrivateSlot);
        Assert.Empty(locked0.State.Preparation.View.RevealedSlots);

        // After the hand-off the new acting seat still sees only an empty own draft. A stale
        // write, including one carrying Player0's old revision, cannot leak or mutate that draft.
        var staleWrite = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = state.Preparation.View.Revision,
            slotIndex = 0,
            selection = ToSelection(player0[0]),
        });
        Assert.False(staleWrite.Accepted);
        Assert.Equal(PreparationRejectCode.StaleRevision, staleWrite.Reject);
        Assert.Equal(locked0.State.Preparation.View.Revision, staleWrite.State.Preparation!.View.Revision);
        Assert.All(staleWrite.State.Preparation.View.DraftSlots, AssertEmptyPrivateSlot);

        var incomplete1 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = staleWrite.State.Preparation.View.Revision,
        });
        Assert.False(incomplete1.Accepted);
        Assert.Equal(PreparationRejectCode.IncompleteRoster, incomplete1.Reject);
        Assert.Equal(staleWrite.State.Preparation.View.Revision, incomplete1.State.Preparation!.View.Revision);

        var player1 = ChooseRoster(locked0.State, seatIndex: 1, reverseRoles: true);
        state = await FillSeatAsync(client, preparation, player1, state: staleWrite.State);
        var player1Cells = new[] { 5, 6, 4 };
        for (var i = 0; i < player1.Length; i++)
        {
            var placed = await PostPreparationAsync(client, new
            {
                operation = "SetPosition",
                revision = state.Preparation!.View.Revision,
                slotIndex = player1[i].SlotIndex,
                cell = player1Cells[i],
            });
            Assert.True(placed.Accepted, placed.Reject.ToString());
            Assert.Equal(player1Cells[i], placed.State.Preparation!.View.DraftSlots[player1[i].SlotIndex].Cell);
            state = placed.State;
        }
        player1 = player1.Select((pick, index) => pick with { Cell = player1Cells[index] }).ToArray();
        var locked1 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(locked1.Accepted, locked1.Reject.ToString());
        Assert.Null(locked1.State.View);
        var revealed = locked1.State.Preparation!;
        AssertPreparingView(revealed.View, PreparationStage.Revealed, actingSeat: null, revealed.View.Revision,
            player0Locked: true, player1Locked: true, canStartBattle: true);
        Assert.Empty(revealed.View.DraftSlots);
        Assert.Equal(6, revealed.View.RevealedSlots.Count);
        AssertMatchesRevealed(revealed.View.RevealedSlots, player0, player1);
        AssertReserveIsNotInRevealedJson(await client.GetStringAsync("/api/state", TestContext.Current.CancellationToken));

        var staleBegin = await PostPreparationAsync(client, new
        {
            operation = "BeginBattle",
            revision = revealed.View.Revision - 1,
        });
        Assert.False(staleBegin.Accepted);
        Assert.Equal(PreparationRejectCode.StaleRevision, staleBegin.Reject);
        Assert.Null(staleBegin.Ack);
        Assert.Equal(PreparationStage.Revealed, staleBegin.State.Preparation!.View.Stage);
        Assert.Null(staleBegin.State.View);

        var began = await PostPreparationAsync(client, new
        {
            operation = "BeginBattle",
            revision = revealed.View.Revision,
        });
        Assert.True(began.Accepted, began.Reject.ToString());
        Assert.Equal(PreparationRejectCode.None, began.Reject);
        Assert.NotNull(began.Ack);
        Assert.True(began.Ack!.Accepted);
        var battle = began.State;
        Assert.Null(battle.Preparation);
        Assert.Null(battle.Draft);
        Assert.NotNull(battle.View);
        Assert.Equal(AuthoritySessionStatus.Active, battle.View!.Status);
        Assert.Equal(6, battle.View.Battle.Units.Count);
        Assert.Equal(3, battle.View.OwnUnits!.Count);
        Assert.NotEmpty(battle.Events);

        foreach (var pick in player0.Concat(player1))
        {
            var publicUnit = battle.View.Battle.Units.Single(unit => unit.UnitId == pick.UnitId);
            Assert.Equal(pick.RoleId, publicUnit.RoleId);
            Assert.Equal(pick.RoleName, publicUnit.RoleName);
            Assert.Equal(pick.Cell, publicUnit.Cell);
            Assert.Equal(pick.MaxHp, publicUnit.MaxHp);
            Assert.Equal(pick.CurrentWeaponId, publicUnit.CurrentWeaponId);
        }

        foreach (var pick in player0)
        {
            var own = battle.View.OwnUnits!.Single(unit => unit.UnitId == pick.UnitId);
            Assert.Equal(pick.CurrentWeaponId, own.CurrentWeaponId);
            Assert.Equal(pick.ReserveWeaponId, own.ReserveWeaponId);
            Assert.Equal($"character:{pick.CharacterInstanceId}", own.RoleInstanceId);
            Assert.StartsWith("weapon:", own.CurrentWeaponInstanceId);
            Assert.StartsWith("weapon:", own.ReserveWeaponInstanceId);
            Assert.NotEqual(own.CurrentWeaponInstanceId, own.ReserveWeaponInstanceId);
            var world = content.Document.Roles.Single(role => role.Id == pick.RoleId).World!;
            Assert.Contains(own.Domain!.Modules, module => module.DefinitionId == world.Producer.DefinitionId);
            Assert.Contains(own.Domain!.Modules, module => module.DefinitionId == world.Workbench.DefinitionId);
            if (pick.CharacterInstanceId == createdCharacter.CharacterInstanceId)
            {
                var resourceZone = Assert.Single(own.Domain.World!.Zones, zone => zone.Zone == 0);
                Assert.True(resourceZone.Jars.Count >= initialJarStocks.Length);
                foreach (var stock in initialJarStocks)
                {
                    var shapeName = content.Document.Shapes.Get(new ShapeId(stock.ShapeId)).Name;
                    Assert.Contains(resourceZone.Jars, jar =>
                        jar.Shape == shapeName && jar.Liquid == (int)stock.Liquid);
                }
                Assert.Contains(resourceZone.Jars, jar => jar.Liquid == (int)LiquidKind.Empty);
                Assert.Contains(resourceZone.Jars, jar => jar.Liquid == (int)LiquidKind.Yin);
                Assert.Contains(resourceZone.Jars, jar => jar.Liquid == (int)LiquidKind.Yang);
            }
        }

        var afterBattle = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = revealed.View.Revision,
            slotIndex = 0,
            selection = ToSelection(player0[0]),
        });
        Assert.False(afterBattle.Accepted);
        Assert.Equal(PreparationRejectCode.AlreadyConsumed, afterBattle.Reject);
        Assert.Null(afterBattle.State.Preparation);
        Assert.NotNull(afterBattle.State.View);
        Assert.Equal(battle.View.Battle.Revision, afterBattle.State.View!.Battle.Revision);

        // Transcript export/import: accepted preparation and intents replay through the same
        // public pipeline; the final kernel digest is verified, tampered transcripts are refused.
        var transcript = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
        Assert.Equal(LocalDuelService.TranscriptFormat, transcript.Format);
        Assert.Equal(AtbDuelApi.Version, transcript.ApiVersion);
        Assert.Equal("2.12.0", transcript.ContentVersion);
        Assert.Equal(64, transcript.Digest.Length);
        Assert.Contains(transcript.Operations, operation => operation.Op == "prep.setSlot");
        Assert.Contains(transcript.Operations, operation => operation.Op == "prep.setPosition");
        Assert.Contains(transcript.Operations, operation => operation.Op == "prep.lock");
        Assert.Contains(transcript.Operations, operation => operation.Op == "intent" && operation.Kind == IntentKind.BeginBattle);

        var resetForImport = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 9UL });
        Assert.Null(resetForImport.View);
        var imported = await PostAsync<HostStateDto>(client, "/api/session/import", transcript);
        Assert.NotNull(imported.View);
        Assert.Equal(AuthoritySessionStatus.Active, imported.View!.Status);
        Assert.Equal(ViewerScope.Player0, imported.View.Viewer);
        Assert.Equal(battle.View.Battle.Revision, imported.View.Battle.Revision);
        Assert.Equal(battle.View.Battle.Units.Count, imported.View.Battle.Units.Count);
        foreach (var original in battle.View.Battle.Units)
        {
            var replayed = imported.View.Battle.Units.Single(unit => unit.UnitId == original.UnitId);
            Assert.Equal(
                (original.Side, original.Cell, original.Hp, original.MaxHp, original.RoleId, original.CurrentWeaponId,
                    original.PhysicalAttack, original.MagicAttack, original.PhysicalArmor, original.MaxPhysicalArmor,
                    original.MagicArmor, original.MaxMagicArmor, original.TickTarget),
                (replayed.Side, replayed.Cell, replayed.Hp, replayed.MaxHp, replayed.RoleId, replayed.CurrentWeaponId,
                    replayed.PhysicalAttack, replayed.MagicAttack, replayed.PhysicalArmor, replayed.MaxPhysicalArmor,
                    replayed.MagicArmor, replayed.MaxMagicArmor, replayed.TickTarget));
            Assert.Equal(
                original.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => (item.Channel, item.BasisPoints)),
                replayed.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => (item.Channel, item.BasisPoints)));
        }
        Assert.Equal(3, imported.View.OwnUnits!.Count);
        var createdPick = player0.Single(pick => pick.CharacterInstanceId == createdCharacter.CharacterInstanceId);
        var liveJarZone = Assert.Single(
            battle.View.OwnUnits!.Single(unit => unit.UnitId == createdPick.UnitId).Domain!.World!.Zones,
            zone => zone.Zone == 0);
        var replayedJarZone = Assert.Single(
            imported.View.OwnUnits!.Single(unit => unit.UnitId == createdPick.UnitId).Domain!.World!.Zones,
            zone => zone.Zone == 0);
        Assert.Equal(
            liveJarZone.Jars.OrderBy(jar => jar.Id).Select(jar => (jar.Id, jar.Shape, jar.Liquid)),
            replayedJarZone.Jars.OrderBy(jar => jar.Id).Select(jar => (jar.Id, jar.Shape, jar.Liquid)));

        var tampered = transcript with { Digest = new string('0', transcript.Digest.Length) };
        var rejected = await PostRawAsync(client, "/api/session/import", tampered);
        Assert.Equal(HttpStatusCode.Conflict, rejected.Status);
        Assert.Contains("digest", rejected.Body, StringComparison.OrdinalIgnoreCase);
        var afterRejected = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(imported.View.Battle.Revision, afterRejected.View!.Battle.Revision);

        var wrongHash = transcript with { ContentHash = new string('f', transcript.ContentHash.Length) };
        var badRequest = await PostRawAsync(client, "/api/session/import", wrongHash);
        Assert.Equal(HttpStatusCode.BadRequest, badRequest.Status);
    }

    [Fact]
    public async Task Preparation_requests_reject_malformed_payloads_and_new_game_discards_old_draft()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-collection-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var preparation = initial.Preparation!;
        var picks = ChooseRoster(initial, seatIndex: 0, reverseRoles: false);
        var accepted = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = preparation.View.Revision,
            slotIndex = 0,
            selection = ToSelection(picks[0]),
        });
        Assert.True(accepted.Accepted);
        var selectedState = accepted.State;
        Assert.Equal(picks[0].RoleId, selectedState.Preparation!.View.DraftSlots[0].RoleId);

        var duplicateRole = preparation.Roles.Single(role => role.Id == picks[0].RoleId);
        var alternativeWeapons = preparation.Weapons
            .Where(weapon => duplicateRole.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal)
                && weapon.Id != picks[0].CurrentWeaponId
                && weapon.Id != picks[0].ReserveWeaponId)
            .Take(2)
            .ToArray();
        Assert.Equal(2, alternativeWeapons.Length);
        var duplicate = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = selectedState.Preparation.View.Revision,
            slotIndex = 1,
            selection = new
            {
                characterInstanceId = picks[0].CharacterInstanceId,
                roleId = picks[0].RoleId,
                cell = picks[1].Cell,
                currentWeaponId = alternativeWeapons[0].Id,
                reserveWeaponId = alternativeWeapons[1].Id,
            },
        });
        Assert.False(duplicate.Accepted);
        Assert.Equal(PreparationRejectCode.DuplicateCharacter, duplicate.Reject);
        Assert.Equal(selectedState.Preparation.View.Revision, duplicate.State.Preparation!.View.Revision);
        Assert.Null(duplicate.State.Preparation.View.DraftSlots[1].RoleId);
        Assert.Equal(picks[0].RoleId, duplicate.State.Preparation.View.DraftSlots[0].RoleId);

        var missingOperation = await PostRawAsync(client, "/api/preparation", new { revision = preparation.View.Revision });
        Assert.Equal(HttpStatusCode.BadRequest, missingOperation.Status);
        var missingRevision = await PostRawAsync(client, "/api/preparation", new { operation = "Lock" });
        Assert.Equal(HttpStatusCode.BadRequest, missingRevision.Status);
        var missingSlot = await PostRawAsync(client, "/api/preparation", new
        {
            operation = "ClearSlot",
            revision = preparation.View.Revision,
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingSlot.Status);
        var missingSelection = await PostRawAsync(client, "/api/preparation", new
        {
            operation = "SetSlot",
            revision = preparation.View.Revision,
            slotIndex = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingSelection.Status);

        var reset = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 777UL });
        Assert.Equal(777UL, reset.Seed);
        Assert.Null(reset.View);
        Assert.Null(reset.Draft);
        var resetPreparation = reset.Preparation!;
        AssertPreparingView(resetPreparation.View, PreparationStage.PreparingPlayer0, PlayerSide.Player0, revision: 0,
            player0Locked: false, player1Locked: false, canStartBattle: false);
        Assert.All(resetPreparation.View.DraftSlots, AssertEmptyPrivateSlot);
        Assert.Empty(resetPreparation.View.RevealedSlots);
        Assert.Equal(11, resetPreparation.Roles.Count);
    }

    [Fact]
    public async Task Host_hands_ai_opponent_turns_back_and_stops_at_the_interactive_seat()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-collection-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;
        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var catalog = initial.Preparation!;
        var player0 = ChooseRoster(initial, seatIndex: 0, reverseRoles: false);
        var state = await FillSeatAsync(client, catalog, player0);
        var locked0 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(locked0.Accepted, locked0.Reject.ToString());
        var player1 = ChooseRoster(locked0.State, seatIndex: 1, reverseRoles: true);
        state = await FillSeatAsync(client, catalog, player1, state: locked0.State);
        var locked1 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(locked1.Accepted, locked1.Reject.ToString());
        var began = await PostPreparationAsync(client, new
        {
            operation = "BeginBattle",
            revision = locked1.State.Preparation!.View.Revision,
        });
        Assert.True(began.Accepted, began.Reject.ToString());
        state = began.State;
        Assert.Null(state.AiNote);

        // P1 is a deterministic baseline controller installed by the Host only after compile.
        // Advancing must hand its pending turns back automatically and stop when P0 is pending.
        for (var step = 0; step < 100 && !state.AwaitingHuman; step++)
        {
            Assert.Equal(AuthoritySessionStatus.Active, state.View!.Status);
            var advanced = await PostAsync<HostIntentResponse>(client, "/api/intent", new { kind = IntentKind.AdvanceTick });
            Assert.True(advanced.Ack.Accepted, $"{advanced.Ack.Reject}/{advanced.Ack.ActionReject?.Code}");
            state = advanced.State;
            Assert.Null(state.AiNote);
        }

        Assert.True(state.AwaitingHuman);
        Assert.Equal(PlayerSide.Player0, state.View!.Battle.Units.Single(unit => unit.UnitId == state.View.Battle.PendingUnitId).Side);
    }

    private static async Task<HostStateDto> FillSeatAsync(
        HttpClient client,
        HostPreparationDto catalog,
        IReadOnlyList<Pick> picks,
        HostStateDto? state = null)
    {
        state ??= await GetAsync<HostStateDto>(client, "/api/state");
        foreach (var pick in picks)
        {
            var response = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = state.Preparation!.View.Revision,
                slotIndex = pick.SlotIndex,
                selection = ToSelection(pick),
            });
            Assert.True(response.Accepted, $"slot {pick.SlotIndex}: {response.Reject}");
            Assert.Equal(PreparationRejectCode.None, response.Reject);
            Assert.Equal(state.Preparation.View.Revision + 1, response.State.Preparation!.View.Revision);
            Assert.Null(response.State.View);
            var draft = response.State.Preparation.View.DraftSlots.Single(slot => slot.SlotIndex == pick.SlotIndex);
            Assert.Equal(pick.RoleId, draft.RoleId);
            Assert.Equal(pick.RoleName, draft.RoleName);
            Assert.Null(draft.Cell);
            Assert.Equal(pick.CurrentWeaponId, draft.CurrentWeaponId);
            Assert.Equal(pick.ReserveWeaponId, draft.ReserveWeaponId);
            Assert.Equal(pick.CharacterInstanceId, draft.CharacterInstanceId);
            Assert.Equal($"character:{pick.CharacterInstanceId}", draft.RoleInstanceId);
            Assert.StartsWith("weapon:", draft.CurrentWeaponInstanceId);
            Assert.StartsWith("weapon:", draft.ReserveWeaponInstanceId);
            Assert.NotEqual(draft.CurrentWeaponInstanceId, draft.ReserveWeaponInstanceId);

            var placed = await PostPreparationAsync(client, new
            {
                operation = "SetPosition",
                revision = response.State.Preparation.View.Revision,
                slotIndex = pick.SlotIndex,
                cell = pick.Cell,
            });
            Assert.True(placed.Accepted, $"formation slot {pick.SlotIndex}: {placed.Reject}");
            var formed = placed.State.Preparation!.View.DraftSlots.Single(slot => slot.SlotIndex == pick.SlotIndex);
            Assert.Equal(pick.Cell, formed.Cell);
            Assert.Equal(pick.RoleId, formed.RoleId);
            state = placed.State;
        }

        return state;
    }

    [Fact]
    public async Task Preparation_treats_exclusive_role_metadata_as_informational_and_exposes_it_in_catalog()
    {
        var collectionPath = Path.Combine(Path.GetTempPath(), "atb-exclusive-skill-" + Guid.NewGuid().ToString("N") + ".json");
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath);
        using var client = host.Client;

        var meta = await GetAsync<HostMetaDto>(client, "/api/meta");
        var catalogExclusive = meta.Catalog!.Skills.Where(skill => skill.ExclusiveRoleIds is { Count: > 0 }).ToArray();
        Assert.Equal(10, catalogExclusive.Length);
        Assert.All(catalogExclusive, skill => Assert.Single(skill.ExclusiveRoleIds!));
        Assert.Equal(22, meta.Catalog.Skills.Count);

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        var prep = Assert.IsType<HostPreparationDto>(state.Preparation);
        var exclusiveSkills = prep.Skills.Where(skill => skill.ExclusiveRoleIds is { Count: > 0 }).ToArray();
        Assert.Equal(10, exclusiveSkills.Length);

        var role = prep.Roles.First(item => item.Id == "c01");
        var otherRole = prep.Roles.First(item => item.Id == "c02");
        const string ownSkill = "sk_sig_c01";
        const string foreignSkill = "sk_sig_c02";
        Assert.Contains(role.Id, exclusiveSkills.Single(skill => skill.Id == ownSkill).ExclusiveRoleIds!);
        Assert.Contains(otherRole.Id, exclusiveSkills.Single(skill => skill.Id == foreignSkill).ExclusiveRoleIds!);
        var weapon = prep.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var character = state.CharacterCollection!.Characters.First(item => item.RoleId == role.Id);
        var inventory = prep.View.SkillInventory!.Instances;
        var ownInstance = inventory.First(item => item.DefinitionId == ownSkill).InstanceId;
        var foreignInstance = inventory.First(item => item.DefinitionId == foreignSkill).InstanceId;

        object Selection(string skillInstanceId) => new
        {
            characterInstanceId = character.CharacterInstanceId,
            roleId = role.Id,
            cell = 0,
            currentWeaponId = weapon.Id,
            reserveWeaponId = weapon.Id,
            characterSkillInstanceIds = new[] { skillInstanceId },
        };

        var foreignAccepted = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = prep.View.Revision,
            slotIndex = 0,
            selection = Selection(foreignInstance),
        });
        Assert.True(foreignAccepted.Accepted, foreignAccepted.Reject.ToString());
        Assert.Equal([foreignInstance], foreignAccepted.State.Preparation!.View.DraftSlots[0].CharacterSkillInstanceIds ?? []);

        var ownAccepted = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = foreignAccepted.State.Preparation!.View.Revision,
            slotIndex = 0,
            selection = Selection(ownInstance),
        });
        Assert.True(ownAccepted.Accepted, ownAccepted.Reject.ToString());
        Assert.Equal([ownInstance], ownAccepted.State.Preparation!.View.DraftSlots[0].CharacterSkillInstanceIds ?? []);
    }

    [Fact]
    public async Task Skill_scroll_create_and_delete_endpoints_persist_individual_inventory_changes()
    {
        var collectionPath = Path.Combine(Path.GetTempPath(), "atb-scroll-lifecycle-" + Guid.NewGuid().ToString("N") + ".json");
        string characterInstanceId;
        string definitionId;
        string originalInstanceId;
        string deletedInstanceId;

        using (var firstHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath))
        using (var client = firstHost.Client)
        {
            var initial = await GetAsync<HostStateDto>(client, "/api/state");
            var prep = Assert.IsType<HostPreparationDto>(initial.Preparation);
            characterInstanceId = initial.CharacterCollection!.Characters[0].CharacterInstanceId;
            var library = prep.View.SkillInventory!.Instances;
            var original = library.First(item => item.Kind == SkillKind.Character);
            definitionId = original.DefinitionId;
            originalInstanceId = original.InstanceId;

            var created = await PostAsync<HostStateDto>(client, "/api/collection/skill/create", new
            {
                revision = prep.View.Revision,
                characterInstanceId,
                definitionId,
            });
            var afterCreate = Assert.IsType<HostPreparationDto>(created.Preparation);
            var copies = afterCreate.View.SkillInventory!.Instances
                .Where(item => item.DefinitionId == definitionId)
                .ToArray();
            Assert.Equal(2, copies.Length);
            Assert.Contains(copies, item => item.InstanceId == originalInstanceId);
            var copy = Assert.Single(copies, item => item.InstanceId != originalInstanceId);
            deletedInstanceId = copy.InstanceId;
            var role = prep.Roles.Single(item => item.Id == initial.CharacterCollection.Characters
                .Single(character => character.CharacterInstanceId == characterInstanceId).RoleId);
            var weapon = prep.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
            var installed = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = afterCreate.View.Revision,
                slotIndex = 0,
                selection = new
                {
                    characterInstanceId,
                    roleId = role.Id,
                    cell = 0,
                    currentWeaponId = weapon.Id,
                    reserveWeaponId = weapon.Id,
                    characterSkillInstanceIds = new[] { copy.InstanceId },
                },
            });
            Assert.True(installed.Accepted, installed.Reject.ToString());
            var installedPrep = Assert.IsType<HostPreparationDto>(installed.State.Preparation);

            var deleted = await PostAsync<HostStateDto>(client, "/api/collection/skill/delete", new
            {
                revision = installedPrep.View.Revision,
                characterInstanceId,
                skillInstanceId = copy.InstanceId,
            });
            var afterDelete = Assert.IsType<HostPreparationDto>(deleted.Preparation);
            var remaining = afterDelete.View.SkillInventory!.Instances
                .Where(item => item.DefinitionId == definitionId)
                .ToArray();
            Assert.Equal(originalInstanceId, Assert.Single(remaining).InstanceId);
            var savedProfile = deleted.CharacterCollection!.Characters.Single(item => item.CharacterInstanceId == characterInstanceId);
            Assert.DoesNotContain(copy.InstanceId, savedProfile.Loadout!.CharacterSkillInstanceIds ?? []);
        }

        using (var secondHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath))
        using (var client = secondHost.Client)
        {
            var restored = await GetAsync<HostStateDto>(client, "/api/state");
            var prep = Assert.IsType<HostPreparationDto>(restored.Preparation);
            var remaining = prep.View.SkillInventory!.Instances
                .Where(item => item.DefinitionId == definitionId)
                .ToArray();
            Assert.Equal(originalInstanceId, Assert.Single(remaining).InstanceId);
            var profile = restored.CharacterCollection!.Characters.Single(item => item.CharacterInstanceId == characterInstanceId);
            Assert.DoesNotContain(deletedInstanceId, profile.Loadout?.CharacterSkillInstanceIds ?? []);
        }
    }

    [Fact]
    public async Task Persisted_skill_inventory_does_not_recreate_explicitly_removed_instances_on_restart()
    {
        var collectionPath = Path.Combine(Path.GetTempPath(), "atb-reconcile-" + Guid.NewGuid().ToString("N") + ".json");
        string characterInstanceId;
        using (var firstHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath))
        using (var firstClient = firstHost.Client)
        {
            var initial = await GetAsync<HostStateDto>(firstClient, "/api/state");
            var prep = Assert.IsType<HostPreparationDto>(initial.Preparation);
            characterInstanceId = initial.CharacterCollection!.Characters[0].CharacterInstanceId;
            var library = prep.View.SkillInventory!.Instances;
            Assert.Equal(22, library.Count);
        }

        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(collectionPath))!.AsObject();
        var inventories = document["seatSkillInventories"]!.AsArray();
        var owner = inventories.Single(item => item!["owner"]!.GetValue<string>() == "Player0")!;
        var instances = owner["instances"]!.AsArray();
        foreach (var removed in instances
                     .Where(item => item!["definitionId"]!.GetValue<string>() == "sk_sig_c02")
                     .ToArray())
        {
            instances.Remove(removed);
        }
        File.WriteAllText(collectionPath, document.ToJsonString());

        using (var secondHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath))
        using (var secondClient = secondHost.Client)
        {
            var restored = await GetAsync<HostStateDto>(secondClient, "/api/state");
            var prep = Assert.IsType<HostPreparationDto>(restored.Preparation);
            var library = prep.View.SkillInventory!.Instances;
            Assert.Equal(21, library.Count);
            Assert.DoesNotContain(library, item => item.DefinitionId == "sk_sig_c02");
        }
    }

    [Fact]
    public async Task Character_and_skill_instance_identities_survive_a_host_process_restart()
    {
        var collectionPath = Path.Combine(Path.GetTempPath(), "atb-restart-collection-" + Guid.NewGuid().ToString("N") + ".json");
        string characterInstanceId;
        string[] skillInstanceIds;
        string[] characterSkillReferences;
        string characterSkillId;
        string? currentWeaponId;
        string? currentWeaponInstanceId;
        string? reserveWeaponInstanceId;

        using (var firstHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath))
        using (var firstClient = firstHost.Client)
        {
            var initial = await GetAsync<HostStateDto>(firstClient, "/api/state");
            var prep = Assert.IsType<HostPreparationDto>(initial.Preparation);
            var pick = ChooseRoster(initial, seatIndex: 0, reverseRoles: false)[0];
            characterInstanceId = pick.CharacterInstanceId;
            var library = prep.View.SkillInventory!.Instances;
            skillInstanceIds = library.Select(skill => skill.InstanceId).ToArray();
            Assert.NotEmpty(skillInstanceIds);
            characterSkillId = library.First(skill => skill.Kind == SkillKind.Character).InstanceId;
            var characterSkillIds = new[] { characterSkillId };

            var selected = await PostPreparationAsync(firstClient, new
            {
                operation = "SetSlot",
                revision = prep.View.Revision,
                slotIndex = 0,
                selection = new
                {
                    characterInstanceId = pick.CharacterInstanceId,
                    roleId = pick.RoleId,
                    cell = pick.Cell,
                    currentWeaponId = pick.CurrentWeaponId,
                    reserveWeaponId = pick.ReserveWeaponId,
                    characterSkillInstanceIds = characterSkillIds,
                },
            });
            Assert.True(selected.Accepted, selected.Reject.ToString());
            var configuredOrder = await PostPreparationAsync(firstClient, new
            {
                operation = "ConfigureSkillOrders",
                revision = selected.State.Preparation!.View.Revision,
                skillInstanceId = characterSkillId,
                skillOrders = new[]
                {
                    new SkillOrderInstance(
                        "persisted-order",
                        [new OrderRequirement(new ShapeId(prep.Shapes[0].Id), LiquidKind.Yin, 3)]),
                },
            });
            Assert.True(configuredOrder.Accepted, configuredOrder.Reject.ToString());
            var profile = Assert.Single(configuredOrder.State.CharacterCollection!.Characters, character => character.CharacterInstanceId == characterInstanceId);
            Assert.NotNull(profile.Loadout);
            currentWeaponId = profile.Loadout!.CurrentWeaponId;
            currentWeaponInstanceId = profile.Loadout.CurrentWeaponInstanceId;
            reserveWeaponInstanceId = profile.Loadout.ReserveWeaponInstanceId;
            characterSkillReferences = profile.Loadout.CharacterSkillInstanceIds?.ToArray() ?? [];
            Assert.Equal(characterSkillIds, characterSkillReferences);
        }

        using (var archive = JsonDocument.Parse(File.ReadAllText(collectionPath)))
        {
            var root = archive.RootElement;
            Assert.Equal(11, root.GetProperty("schemaVersion").GetInt32());
            var persistedWeaponIds = root.GetProperty("seatWeaponInventories").EnumerateArray()
                .SelectMany(inventory => inventory.GetProperty("instances").EnumerateArray())
                .Select(instance => instance.GetProperty("instanceId").GetString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains(currentWeaponInstanceId, persistedWeaponIds);
            Assert.Contains(reserveWeaponInstanceId, persistedWeaponIds);
        }

        using (var secondHost = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath))
        using (var secondClient = secondHost.Client)
        {
            var restored = await GetAsync<HostStateDto>(secondClient, "/api/state");
            var profile = Assert.Single(restored.CharacterCollection!.Characters, character => character.CharacterInstanceId == characterInstanceId);
            Assert.NotNull(profile.Loadout);
            Assert.Equal(currentWeaponId, profile.Loadout!.CurrentWeaponId);
            Assert.Equal(currentWeaponInstanceId, profile.Loadout.CurrentWeaponInstanceId);
            Assert.Equal(reserveWeaponInstanceId, profile.Loadout.ReserveWeaponInstanceId);
            Assert.Equal(characterInstanceId, profile.Loadout.CharacterInstanceId);
            var restoredPreparation = Assert.IsType<HostPreparationDto>(restored.Preparation);
            var restoredLibrary = restoredPreparation.View.SkillInventory!.Instances;
            Assert.Equal(skillInstanceIds, restoredLibrary.Select(skill => skill.InstanceId).ToArray());
            var restoredCharacterSkill = restoredLibrary.Single(skill => skill.InstanceId == characterSkillId);
            var persistedOrder = Assert.Single(restoredCharacterSkill.Orders);
            Assert.Equal("persisted-order", persistedOrder.Id);
            Assert.Equal(3, persistedOrder.TotalJars);
            Assert.Equal(LiquidKind.Yin, persistedOrder.Requirements.Single().Liquid);
            var restoredSkillIds = restoredLibrary.Select(skill => skill.InstanceId).ToHashSet(StringComparer.Ordinal);
            Assert.NotEmpty(characterSkillReferences);
            Assert.All(characterSkillReferences, skillId => Assert.Contains(skillId, restoredSkillIds));
            var selectedAgain = await PostPreparationAsync(secondClient, new
            {
                operation = "SetSlot",
                revision = restoredPreparation.View.Revision,
                slotIndex = 0,
                selection = profile.Loadout!,
            });
            Assert.True(selectedAgain.Accepted, selectedAgain.Reject.ToString());
            var draft = selectedAgain.State.Preparation!.View.DraftSlots[0];
            Assert.Equal($"character:{characterInstanceId}", draft.RoleInstanceId);
            Assert.Equal(currentWeaponInstanceId, draft.CurrentWeaponInstanceId);
            Assert.Equal(reserveWeaponInstanceId, draft.ReserveWeaponInstanceId);
            Assert.Equal(characterSkillReferences, draft.CharacterSkillInstanceIds?.ToArray() ?? []);
        }
    }

    [Fact]
    public async Task Weapon_inventory_is_seat_owned_and_keeps_instances_after_uninstall_and_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-weapon-inventory-" + Guid.NewGuid().ToString("N") + ".json");
        string retainedWeaponId;
        string deletedWeaponId;
        string weaponSkillId;
        try
        {
            using (var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path))
            using (var client = host.Client)
            {
                var initial = await GetAsync<HostStateDto>(client, "/api/state");
                var prep = Assert.IsType<HostPreparationDto>(initial.Preparation);
                var pick = ChooseRoster(initial, seatIndex: 0, reverseRoles: false)[0];
                var role = Assert.Single(prep.Roles, item => item.Id == pick.RoleId);
                var definition = prep.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));

                var first = await PostAsync<HostStateDto>(client, "/api/collection/weapon/create", new
                {
                    revision = prep.View.Revision,
                    definitionId = definition.Id,
                });
                var firstWeapon = Assert.Single(first.CharacterCollection!.Weapons!, item => item.DefinitionId == definition.Id);
                deletedWeaponId = firstWeapon.InstanceId;

                var second = await PostAsync<HostStateDto>(client, "/api/collection/weapon/create", new
                {
                    revision = first.Preparation!.View.Revision,
                    definitionId = definition.Id,
                });
                var secondWeapon = Assert.Single(second.CharacterCollection!.Weapons!, item =>
                    item.DefinitionId == definition.Id && item.InstanceId != deletedWeaponId);
                retainedWeaponId = secondWeapon.InstanceId;
                Assert.NotEqual(deletedWeaponId, retainedWeaponId);
                var profiledSecond = await PostAsync<HostStateDto>(client, "/api/collection/weapon/profile", new
                {
                    revision = second.Preparation!.View.Revision,
                    weaponInstanceId = retainedWeaponId,
                    profile = secondWeapon.Profile! with
                    {
                        Name = "Inventory stable profile",
                        Range = secondWeapon.Profile.Range + 1,
                    },
                });
                weaponSkillId = profiledSecond.Preparation!.View.SkillInventory!.Instances
                    .First(item => item.Kind == SkillKind.Weapon).InstanceId;

                var installed = await PostPreparationAsync(client, new
                {
                    operation = "SetSlot",
                    revision = profiledSecond.Preparation!.View.Revision,
                    slotIndex = 0,
                    selection = new
                    {
                        characterInstanceId = pick.CharacterInstanceId,
                        roleId = pick.RoleId,
                        cell = pick.Cell,
                        currentWeaponId = definition.Id,
                        currentWeaponInstanceId = retainedWeaponId,
                        currentWeaponSkillInstanceIds = new[] { weaponSkillId },
                        characterSkillInstanceIds = Array.Empty<string>(),
                    },
                });
                Assert.True(installed.Accepted, installed.Reject.ToString());
                var equippedWeapon = Assert.Single(installed.State.CharacterCollection!.Weapons!,
                    item => item.InstanceId == retainedWeaponId);
                Assert.Equal([weaponSkillId], equippedWeapon.SkillInstanceIds);
                Assert.Equal("Inventory stable profile", equippedWeapon.Profile!.Name);

                var blockedDelete = await PostRawAsync(client, "/api/collection/weapon/delete", new
                {
                    revision = installed.State.Preparation!.View.Revision,
                    weaponInstanceId = retainedWeaponId,
                });
                Assert.Equal(HttpStatusCode.Conflict, blockedDelete.Status);

                var cleared = await PostPreparationAsync(client, new
                {
                    operation = "ClearSlot",
                    revision = installed.State.Preparation.View.Revision,
                    slotIndex = 0,
                });
                Assert.True(cleared.Accepted, cleared.Reject.ToString());
                var retainedAfterUninstall = Assert.Single(cleared.State.CharacterCollection!.Weapons!,
                    item => item.InstanceId == retainedWeaponId);
                Assert.Equal([weaponSkillId], retainedAfterUninstall.SkillInstanceIds);
                Assert.Equal("Inventory stable profile", retainedAfterUninstall.Profile!.Name);

                var deleted = await PostAsync<HostStateDto>(client, "/api/collection/weapon/delete", new
                {
                    revision = cleared.State.Preparation!.View.Revision,
                    weaponInstanceId = deletedWeaponId,
                });
                Assert.DoesNotContain(deleted.CharacterCollection!.Weapons!, item => item.InstanceId == deletedWeaponId);
                Assert.Contains(deleted.CharacterCollection.Weapons!, item => item.InstanceId == retainedWeaponId);
            }

            using var restarted = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var restored = await GetAsync<HostStateDto>(restarted.Client, "/api/state");
            var restoredWeapon = Assert.Single(restored.CharacterCollection!.Weapons!, item => item.InstanceId == retainedWeaponId);
            Assert.Equal([weaponSkillId], restoredWeapon.SkillInstanceIds);
            Assert.Equal("Inventory stable profile", restoredWeapon.Profile!.Name);
            Assert.DoesNotContain(restored.CharacterCollection.Weapons!, item => item.InstanceId == deletedWeaponId);

            var deleteSkill = await PostAsync<HostStateDto>(restarted.Client, "/api/collection/skill/delete", new
            {
                revision = restored.Preparation!.View.Revision,
                skillInstanceId = weaponSkillId,
            });
            var weaponAfterSkillDelete = Assert.Single(deleteSkill.CharacterCollection!.Weapons!,
                item => item.InstanceId == retainedWeaponId);
            Assert.Empty(weaponAfterSkillDelete.SkillInstanceIds);
            Assert.Equal("Inventory stable profile", weaponAfterSkillDelete.Profile!.Name);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Skill_inventory_is_seat_owned_and_installation_moves_without_transferring_instance()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(
            fixtureMode: false,
            characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-seat-skill-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;
        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var prep = Assert.IsType<HostPreparationDto>(initial.Preparation);
        var characters = initial.CharacterCollection!.Characters
            .Where(character => prep.Roles.Single(role => role.Id == character.RoleId).SkillSlotCapacity > 0)
            .Take(2)
            .ToArray();
        Assert.Equal(2, characters.Length);
        var inventory = prep.View.SkillInventory!.Instances;
        var scroll = inventory.First(instance => instance.Kind == SkillKind.Character);
        var inventoryIds = inventory.Select(instance => instance.InstanceId).ToHashSet(StringComparer.Ordinal);

        // Creating a scroll changes the seat inventory; it is not attached to the selected character.
        var created = await PostAsync<HostStateDto>(client, "/api/collection/skill/create", new
        {
            revision = prep.View.Revision,
            definitionId = scroll.DefinitionId,
        });
        var afterCreate = created.Preparation!.View.SkillInventory!.Instances;
        Assert.Equal(inventory.Count + 1, afterCreate.Count);
        Assert.Contains(afterCreate, instance => instance.InstanceId == scroll.InstanceId);
        var extra = Assert.Single(afterCreate, instance => !inventoryIds.Contains(instance.InstanceId));

        var roleA = prep.Roles.Single(role => role.Id == characters[0].RoleId);
        var roleB = prep.Roles.Single(role => role.Id == characters[1].RoleId);
        var weaponA = prep.Weapons.First(weapon => roleA.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal));
        var weaponB = prep.Weapons.First(weapon => roleB.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal));
        object Selection(HostOwnedCharacterDto character, RoleCoreDefinition role, WeaponDefinition weapon, string skillId) => new
        {
            characterInstanceId = character.CharacterInstanceId,
            roleId = role.Id,
            cell = 0,
            currentWeaponId = weapon.Id,
            characterSkillInstanceIds = new[] { skillId },
        };

        var installed = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = created.Preparation.View.Revision,
            slotIndex = 0,
            selection = Selection(characters[0], roleA, weaponA, scroll.InstanceId),
        });
        Assert.True(installed.Accepted, installed.Reject.ToString());

        var duplicateInstall = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = installed.State.Preparation!.View.Revision,
            slotIndex = 1,
            selection = Selection(characters[1], roleB, weaponB, scroll.InstanceId),
        });
        Assert.False(duplicateInstall.Accepted);
        Assert.Equal(PreparationRejectCode.SkillAlreadyInstalled, duplicateInstall.Reject);

        var cleared = await PostPreparationAsync(client, new
        {
            operation = "ClearSlot",
            revision = installed.State.Preparation!.View.Revision,
            slotIndex = 0,
        });
        Assert.True(cleared.Accepted, cleared.Reject.ToString());
        var reinstalled = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = cleared.State.Preparation!.View.Revision,
            slotIndex = 1,
            selection = Selection(characters[1], roleB, weaponB, scroll.InstanceId),
        });
        Assert.True(reinstalled.Accepted, reinstalled.Reject.ToString());

        var finalInventory = reinstalled.State.Preparation!.View.SkillInventory!.Instances;
        Assert.Contains(finalInventory, instance => instance.InstanceId == scroll.InstanceId);
        Assert.Contains(finalInventory, instance => instance.InstanceId == extra.InstanceId);
        Assert.Equal("Player0", reinstalled.State.Preparation.View.SkillInventory!.Owner.ToString());

        // The old character-to-character transfer endpoint is intentionally retired.
        var retiredTransfer = await PostRawAsync(client, "/api/collection/skill/transfer", new
        {
            revision = reinstalled.State.Preparation.View.Revision,
            sourceCharacterInstanceId = characters[0].CharacterInstanceId,
            targetCharacterInstanceId = characters[1].CharacterInstanceId,
            skillInstanceId = scroll.InstanceId,
        });
        Assert.Equal(HttpStatusCode.NotFound, retiredTransfer.Status);
    }

    [Fact]
    public async Task Character_transfer_does_not_transfer_seat_owned_skill_inventory()
    {
        var collectionPath = Path.Combine(Path.GetTempPath(), "atb-transfer-" + Guid.NewGuid().ToString("N") + ".json");
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: collectionPath);
        using var client = host.Client;

        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
        var sourceCollection = Assert.IsType<HostCharacterCollectionDto>(initial.CharacterCollection);
        Assert.Equal(PlayerSide.Player0, sourceCollection.Owner);

        var transferRole = catalog.Roles.Last(role => role.World is not null && role.WeaponCategories.Count >= 2);
        var created = await PostAsync<HostStateDto>(client, "/api/collection/create", new
        {
            revision = initial.Preparation!.View.Revision,
            roleId = transferRole.Id,
            name = "跨席位同一角色个体",
        });
        var candidate = Assert.Single(created.CharacterCollection!.Characters,
            character => character.Name == "跨席位同一角色个体");
        var candidateId = candidate.CharacterInstanceId;
        var candidateProfile = Assert.IsType<CharacterInstanceProfile>(candidate.Profile);
        var candidateResourceProfile = Assert.IsType<CharacterResourceProfile>(candidateProfile.ResourceWorld);
        var candidateJarStocks = new[]
        {
            new CharacterJarStock(catalog.Shapes[0].Id, LiquidKind.Yin, 1),
        };
        created = await PostAsync<HostStateDto>(client, "/api/collection/profile", new HostCharacterProfileUpdateRequest
        {
            Revision = created.Preparation!.View.Revision,
            CharacterInstanceId = candidateId,
            Profile = candidateProfile with
            {
                ResourceWorld = candidateResourceProfile with
                {
                    ResourceZoneInitialCapacity = Math.Max(1, candidateResourceProfile.ResourceZoneInitialCapacity),
                    JarStocks = candidateJarStocks,
                },
            },
        });
        candidate = Assert.Single(created.CharacterCollection!.Characters,
            character => character.CharacterInstanceId == candidateId);
        var armorCreated = await PostAsync<HostStateDto>(client, "/api/collection/armor/create", new
        {
            revision = created.Preparation!.View.Revision,
            definitionId = catalog.Armors!.First().Id,
        });
        var seatArmor = Assert.Single(armorCreated.CharacterCollection!.Armors!);
        created = armorCreated;

        var sourceInventory = created.Preparation!.View.SkillInventory!;
        var originalSkillIds = sourceInventory.Instances.Select(instance => instance.InstanceId).ToArray();
        var sourceSkillId = sourceInventory.Instances.First(instance => instance.Kind == SkillKind.Character).InstanceId;

        var changedConcept = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = created.Preparation.View.Revision,
            tempo = "swift",
        });
        Assert.True(changedConcept.Accepted, changedConcept.Reject);
        created = changedConcept.State;
        Assert.Equal(originalSkillIds,
            created.Preparation!.View.SkillInventory!.Instances.Select(instance => instance.InstanceId).ToArray());

        var configuredOrder = await PostPreparationAsync(client, new
        {
            operation = "ConfigureSkillOrders",
            revision = created.Preparation.View.Revision,
            skillInstanceId = sourceSkillId,
            skillOrders = new[]
            {
                new SkillOrderInstance(
                    "order-stays-with-seat",
                    [new OrderRequirement(new ShapeId(catalog.Shapes[0].Id), LiquidKind.Yang, 5)]),
            },
        });
        Assert.True(configuredOrder.Accepted, configuredOrder.Reject.ToString());
        created = configuredOrder.State;

        var transferred = await PostAsync<HostCharacterTransferResponse>(client, "/api/collection/transfer", new
        {
            revision = created.Preparation!.View.Revision,
            characterInstanceId = candidate.CharacterInstanceId,
        });
        Assert.True(transferred.Accepted, transferred.Reject);
        Assert.Equal(created.Preparation.View.Revision + 1, transferred.State.Preparation!.View.Revision);
        Assert.Equal(PlayerSide.Player0, transferred.State.CharacterCollection!.Owner);
        Assert.DoesNotContain(transferred.State.CharacterCollection.Characters,
            character => character.CharacterInstanceId == candidate.CharacterInstanceId);
        Assert.Contains(transferred.State.CharacterCollection.Armors!,
            armor => armor.InstanceId == seatArmor.InstanceId);

        var staleTransfer = await PostAsync<HostCharacterTransferResponse>(client, "/api/collection/transfer", new
        {
            revision = created.Preparation.View.Revision,
            characterInstanceId = candidate.CharacterInstanceId,
        });
        Assert.False(staleTransfer.Accepted);
        Assert.Equal("StaleRevision", staleTransfer.Reject);

        var player0 = ChooseRoster(transferred.State, seatIndex: 0, reverseRoles: false);
        var filled0 = await FillSeatAsync(client, transferred.State.Preparation!, player0, transferred.State);
        var deployedTransfer = await PostAsync<HostCharacterTransferResponse>(client, "/api/collection/transfer", new
        {
            revision = filled0.Preparation!.View.Revision,
            characterInstanceId = player0[0].CharacterInstanceId,
        });
        Assert.False(deployedTransfer.Accepted);
        Assert.Equal("CharacterDeployed", deployedTransfer.Reject);

        var locked0 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = filled0.Preparation.View.Revision,
        });
        Assert.True(locked0.Accepted, locked0.Reject.ToString());
        Assert.Equal(PreparationStage.PreparingPlayer1, locked0.State.Preparation!.View.Stage);
        Assert.Equal(PlayerSide.Player1, locked0.State.CharacterCollection!.Owner);
        Assert.Empty(locked0.State.CharacterCollection.Armors!);
        var received = Assert.Single(locked0.State.CharacterCollection.Characters,
            character => character.CharacterInstanceId == candidate.CharacterInstanceId);
        Assert.Equal(candidate.RoleId, received.RoleId);
        Assert.Equal(candidate.Name, received.Name);
        Assert.Null(received.Loadout);
        Assert.Equal(candidateJarStocks, received.Profile!.ResourceWorld!.JarStocks);

        var receivingInventory = locked0.State.Preparation.View.SkillInventory!;
        Assert.Equal(PlayerSide.Player1, receivingInventory.Owner);
        Assert.DoesNotContain(receivingInventory.Instances, instance => instance.InstanceId == sourceSkillId);
        Assert.Equal(22, receivingInventory.Instances.Count);

        var lockedTargetCharacter = locked0.State.CharacterCollection.Characters
            .First(character => character.CharacterInstanceId != candidate.CharacterInstanceId);
        var targetLockedTransfer = await PostAsync<HostCharacterTransferResponse>(client, "/api/collection/transfer", new
        {
            revision = locked0.State.Preparation.View.Revision,
            characterInstanceId = lockedTargetCharacter.CharacterInstanceId,
        });
        Assert.False(targetLockedTransfer.Accepted);
        Assert.Equal("TargetSeatLocked", targetLockedTransfer.Reject);

        var player1 = ChooseRoster(locked0.State, seatIndex: 1, reverseRoles: true);
        var candidatePickIndex = Array.FindIndex(player1, pick => pick.RoleId == candidate.RoleId);
        Assert.True(candidatePickIndex >= 0, "The transferred role template must remain selectable by the receiving seat.");
        player1[candidatePickIndex] = player1[candidatePickIndex] with
        {
            CharacterInstanceId = candidate.CharacterInstanceId,
        };
        var filled1 = await FillSeatAsync(client, locked0.State.Preparation!, player1, locked0.State);
        Assert.Contains(filled1.Preparation!.View.DraftSlots,
            slot => slot.CharacterInstanceId == candidate.CharacterInstanceId && slot.RoleId == candidate.RoleId);

        var locked1 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = filled1.Preparation.View.Revision,
        });
        Assert.True(locked1.Accepted, locked1.Reject.ToString());
        var began = await PostPreparationAsync(client, new
        {
            operation = "BeginBattle",
            revision = locked1.State.Preparation!.View.Revision,
        });
        Assert.True(began.Accepted, began.Reject.ToString());
        Assert.NotNull(began.State.View);

        var transcript = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
        var transferOperation = Assert.Single(transcript.Operations, operation => operation.Op == "collection.transfer");
        Assert.Equal(candidate.CharacterInstanceId, transferOperation.CharacterInstanceId);
        Assert.Equal(PlayerSide.Player0, transferOperation.FromSeat);
        Assert.Equal(PlayerSide.Player1, transferOperation.ToSeat);
        Assert.DoesNotContain(transcript.Operations, operation => operation.Op == "collection.skill.transfer");
        var profileUpdate = Assert.Single(transcript.Operations, operation =>
            operation.Op == "collection.profile.update" && operation.CharacterInstanceId == candidateId);
        Assert.Equal(candidateJarStocks, profileUpdate.CharacterProfile!.ResourceWorld!.JarStocks);

        await PostAsync<HostStateDto>(client, "/api/new", new { seed = 771UL });
        var imported = await PostAsync<HostStateDto>(client, "/api/session/import", transcript);
        Assert.NotNull(imported.View);
        Assert.Equal(began.State.View!.Battle.Revision, imported.View!.Battle.Revision);
        var candidateUnitId = player1[candidatePickIndex].UnitId;
        var transferredProfile = received.Profile!;
        var liveCandidateUnit = Assert.Single(
            began.State.View!.Battle.Units, unit => unit.UnitId == candidateUnitId);
        var replayedCandidateUnit = Assert.Single(
            imported.View!.Battle.Units, unit => unit.UnitId == candidateUnitId);
        Assert.Equal(transferredProfile.MaxHp, liveCandidateUnit.MaxHp);
        Assert.Equal(transferredProfile.PhysicalAttack, liveCandidateUnit.PhysicalAttack);
        Assert.Equal(transferredProfile.MagicAttack, liveCandidateUnit.MagicAttack);
        Assert.Equal(transferredProfile.MaxHp, replayedCandidateUnit.MaxHp);
        Assert.Equal(transferredProfile.PhysicalAttack, replayedCandidateUnit.PhysicalAttack);
        Assert.Equal(transferredProfile.MagicAttack, replayedCandidateUnit.MagicAttack);
        Assert.Equal(transcript.Digest, (await GetAsync<HostTranscriptDto>(client, "/api/session/export")).Digest);

        var forgedTransferOperations = transcript.Operations
            .Select(operation => operation.Op == "collection.transfer"
                ? operation with { FromSeat = PlayerSide.Player1 }
                : operation)
            .ToArray();
        var forgedTransfer = transcript with { Operations = forgedTransferOperations };
        var rejectedTransferReplay = await PostRawAsync(client, "/api/session/import", forgedTransfer);
        Assert.Equal(HttpStatusCode.Conflict, rejectedTransferReplay.Status);
        var afterRejectedTransferReplay = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(imported.View.Battle.Revision, afterRejectedTransferReplay.View!.Battle.Revision);

        var reset = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 772UL });
        Assert.Equal(PlayerSide.Player0, reset.Preparation!.View.SkillInventory!.Owner);
        Assert.Contains(reset.CharacterCollection!.Armors!,
            armor => armor.InstanceId == seatArmor.InstanceId);
        var sourceRestored = reset.Preparation.View.SkillInventory!.Instances.Single(instance => instance.InstanceId == sourceSkillId);
        Assert.Equal("order-stays-with-seat", Assert.Single(sourceRestored.Orders).Id);
    }

    [Fact]
    public async Task Accepted_set_slot_persists_inventory_and_composition_in_one_archive_snapshot()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-set-slot-aggregate-" + Guid.NewGuid().ToString("N") + ".json");
        string characterId = "";
        try
        {
            using (var host = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: path))
            {
                var initial = await GetAsync<HostStateDto>(host.Client, "/api/state");
                var preparation = Assert.IsType<HostPreparationDto>(initial.Preparation);
                var pick = ChooseRoster(initial, seatIndex: 0, reverseRoles: false)[0];
                var armorDefinition = preparation.Armors!.First();
                characterId = pick.CharacterInstanceId;
                var selection = ToSelection(pick) with { ArmorIds = new[] { armorDefinition.Id } };

                var accepted = await PostPreparationAsync(host.Client, new
                {
                    operation = "SetSlot",
                    revision = preparation.View.Revision,
                    slotIndex = pick.SlotIndex,
                    selection,
                });

                Assert.True(accepted.Accepted, accepted.Reject.ToString());
                var saved = Assert.Single(accepted.State.CharacterCollection!.Characters,
                    character => character.CharacterInstanceId == characterId);
                Assert.NotNull(saved.Loadout);
                Assert.Single(saved.Loadout!.ArmorInstanceIds!);
            }

            // Reopening the archive must observe the accepted inventory/composition pair.
            using var restarted = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: path);
            var reloaded = await GetAsync<HostStateDto>(restarted.Client, "/api/state");
            var persisted = Assert.Single(reloaded.CharacterCollection!.Characters,
                character => character.CharacterInstanceId == characterId);
            Assert.NotNull(persisted.Loadout);
            var armorId = Assert.Single(persisted.Loadout!.ArmorInstanceIds!);
            Assert.Contains(reloaded.CharacterCollection.Armors!, armor => armor.InstanceId == armorId);
            Assert.Contains(reloaded.CharacterCollection.Weapons!,
                weapon => weapon.InstanceId == persisted.Loadout.CurrentWeaponInstanceId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Rejected_set_slot_does_not_persist_candidate_armor_individuals()
    {
        var archivePath = Path.Combine(Path.GetTempPath(), "atb-armor-candidate-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var originalArmorIds = new HashSet<string>(StringComparer.Ordinal);
            using (var host = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: archivePath))
            {
                using var client = host.Client;
                var initial = await GetAsync<HostStateDto>(client, "/api/state");
                var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
                var picks = ChooseRoster(initial, seatIndex: 0, reverseRoles: false);
                var armorDefinition = catalog.Armors!.First();
                originalArmorIds = initial.CharacterCollection!.Armors!
                    .Select(armor => armor.InstanceId)
                    .ToHashSet(StringComparer.Ordinal);

                var rejected = await PostPreparationAsync(client, new
                {
                    operation = "SetSlot",
                    revision = catalog.View.Revision,
                    slotIndex = picks[0].SlotIndex,
                    selection = new
                    {
                        characterInstanceId = picks[0].CharacterInstanceId,
                        roleId = picks[0].RoleId,
                        cell = picks[0].Cell,
                        currentWeaponId = "missing-weapon-definition",
                        reserveWeaponId = (string?)null,
                        armorIds = new[] { armorDefinition.Id },
                    },
                });

                Assert.False(rejected.Accepted);
                Assert.Equal(PreparationRejectCode.UnknownWeapon, rejected.Reject);
                Assert.Equal(originalArmorIds.OrderBy(id => id), rejected.State.CharacterCollection!.Armors!
                    .Select(armor => armor.InstanceId).OrderBy(id => id));
            }

            // The rejected candidate must not have been written to the archive either.
            using var restarted = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: archivePath);
            var reloaded = await GetAsync<HostStateDto>(restarted.Client, "/api/state");
            Assert.Equal(originalArmorIds.OrderBy(id => id), reloaded.CharacterCollection!.Armors!
                .Select(armor => armor.InstanceId).OrderBy(id => id));
        }
        finally
        {
            if (File.Exists(archivePath)) File.Delete(archivePath);
        }
    }

    [Fact]
    public async Task Equipped_armor_individual_cannot_be_deleted()
    {
        var archivePath = Path.Combine(Path.GetTempPath(), "atb-armor-equipped-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: archivePath);
            using var client = host.Client;
            var initial = await GetAsync<HostStateDto>(client, "/api/state");
            var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
            var pick = ChooseRoster(initial, seatIndex: 0, reverseRoles: false)[0];
            var created = await PostAsync<HostStateDto>(client, "/api/collection/armor/create", new
            {
                revision = catalog.View.Revision,
                definitionId = catalog.Armors!.First().Id,
            });
            var armor = Assert.Single(created.CharacterCollection!.Armors!);
            var equipped = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = created.Preparation!.View.Revision,
                slotIndex = pick.SlotIndex,
                selection = new
                {
                    characterInstanceId = pick.CharacterInstanceId,
                    roleId = pick.RoleId,
                    cell = pick.Cell,
                    currentWeaponId = (string?)null,
                    reserveWeaponId = (string?)null,
                    armorIds = new[] { armor.DefinitionId },
                    armorInstanceIds = new[] { armor.InstanceId },
                },
            });
            Assert.True(equipped.Accepted, equipped.Reject.ToString());
            var deletion = await PostRawAsync(client, "/api/collection/armor/delete", new
            {
                revision = equipped.State.Preparation!.View.Revision,
                armorInstanceId = armor.InstanceId,
            });
            Assert.Equal(HttpStatusCode.Conflict, deletion.Status);
            Assert.Contains("installed", deletion.Body, StringComparison.OrdinalIgnoreCase);
            var after = await GetAsync<HostStateDto>(client, "/api/state");
            Assert.Contains(after.CharacterCollection!.Armors!, item => item.InstanceId == armor.InstanceId);
        }
        finally
        {
            if (File.Exists(archivePath)) File.Delete(archivePath);
        }
    }

    [Fact]
    public async Task Equipment_of_a_replaced_character_is_released_for_the_character_that_takes_its_slot()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-slot-release-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: path);
            using var client = host.Client;

            var initial = await GetAsync<HostStateDto>(client, "/api/state");
            var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
            var pick = ChooseRoster(initial, seatIndex: 0, reverseRoles: false)[0];
            var characterSkillId = catalog.View.SkillInventory!.Instances
                .First(instance => instance.Kind == SkillKind.Character).InstanceId;
            var armorDefinitionId = catalog.Armors!.First().Id;
            var successorId = await CreateCharacterAsync(client, catalog.View.Revision, pick.RoleId, "Slot successor");

            var equipped = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = catalog.View.Revision,
                slotIndex = pick.SlotIndex,
                selection = new
                {
                    characterInstanceId = pick.CharacterInstanceId,
                    roleId = pick.RoleId,
                    cell = pick.Cell,
                    currentWeaponId = pick.CurrentWeaponId,
                    armorIds = new[] { armorDefinitionId },
                    characterSkillInstanceIds = new[] { characterSkillId },
                },
            });
            Assert.True(equipped.Accepted, equipped.Reject.ToString());

            var installed = equipped.State.CharacterCollection!.Characters
                .Single(character => character.CharacterInstanceId == pick.CharacterInstanceId);
            var weaponInstanceId = installed.Loadout!.CurrentWeaponInstanceId;
            var armorInstanceId = Assert.Single(installed.Loadout!.ArmorInstanceIds!);
            Assert.NotNull(weaponInstanceId);

            // 同一个槽位换上另一个角色个体：被换下的角色必须释放它的武器、
            // 防具与技能安装，这些实例才回到可用池。否则它们会变成没有宿主的
            // 幽灵组成，使新角色永远无法装备同一实例（误报「已被其它角色装备」）。
            var replaced = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = equipped.State.Preparation!.View.Revision,
                slotIndex = pick.SlotIndex,
                selection = new
                {
                    characterInstanceId = successorId,
                    roleId = pick.RoleId,
                    cell = pick.Cell,
                    currentWeaponId = pick.CurrentWeaponId,
                    currentWeaponInstanceId = weaponInstanceId,
                    armorIds = new[] { armorDefinitionId },
                    armorInstanceIds = new[] { armorInstanceId },
                    characterSkillInstanceIds = new[] { characterSkillId },
                },
            });
            Assert.True(replaced.Accepted, replaced.Reject.ToString());

            var characters = replaced.State.CharacterCollection!.Characters;
            var successor = characters.Single(character => character.CharacterInstanceId == successorId);
            Assert.Equal(weaponInstanceId, successor.Loadout!.CurrentWeaponInstanceId);
            Assert.Equal(armorInstanceId, Assert.Single(successor.Loadout!.ArmorInstanceIds!));
            Assert.Equal(characterSkillId, Assert.Single(successor.Loadout!.CharacterSkillInstanceIds!));
            Assert.Null(characters.Single(character => character.CharacterInstanceId == pick.CharacterInstanceId).Loadout);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Equipment_installed_in_an_earlier_duel_is_available_in_the_next_duel()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-cross-duel-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: path);
            using var client = host.Client;

            var initial = await GetAsync<HostStateDto>(client, "/api/state");
            var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
            var pick = ChooseRoster(initial, seatIndex: 0, reverseRoles: false)[0];
            var characterSkillId = catalog.View.SkillInventory!.Instances
                .First(instance => instance.Kind == SkillKind.Character).InstanceId;
            var armorDefinitionId = catalog.Armors!.First().Id;
            var successorId = await CreateCharacterAsync(client, catalog.View.Revision, pick.RoleId, "Next duel successor");
            var rivalId = await CreateCharacterAsync(client, catalog.View.Revision, pick.RoleId, "Next duel rival");

            var equipped = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = catalog.View.Revision,
                slotIndex = pick.SlotIndex,
                selection = new
                {
                    characterInstanceId = pick.CharacterInstanceId,
                    roleId = pick.RoleId,
                    cell = pick.Cell,
                    currentWeaponId = pick.CurrentWeaponId,
                    armorIds = new[] { armorDefinitionId },
                    characterSkillInstanceIds = new[] { characterSkillId },
                },
            });
            Assert.True(equipped.Accepted, equipped.Reject.ToString());

            var installed = equipped.State.CharacterCollection!.Characters
                .Single(character => character.CharacterInstanceId == pick.CharacterInstanceId);
            var weaponInstanceId = installed.Loadout!.CurrentWeaponInstanceId;
            var armorInstanceId = Assert.Single(installed.Loadout!.ArmorInstanceIds!);
            Assert.NotNull(weaponInstanceId);

            // 新对局开始后，上一局残留的组成只是「已保存记录」，不再是在场占用：
            // 同一个实例必须可以装到另一个角色个体上。
            var reset = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 4242UL });
            Assert.Equal(PreparationStage.PreparingPlayer0, reset.Preparation!.View.Stage);

            var reused = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = reset.Preparation.View.Revision,
                slotIndex = pick.SlotIndex,
                selection = new
                {
                    characterInstanceId = successorId,
                    roleId = pick.RoleId,
                    cell = pick.Cell,
                    currentWeaponId = pick.CurrentWeaponId,
                    currentWeaponInstanceId = weaponInstanceId,
                    armorIds = new[] { armorDefinitionId },
                    armorInstanceIds = new[] { armorInstanceId },
                    characterSkillInstanceIds = new[] { characterSkillId },
                },
            });
            Assert.True(reused.Accepted, reused.Reject.ToString());

            // 真实占用仍然必须被拒绝：另一个仍在编的槽位不能使用同一实例。
            var conflict = await PostPreparationAsync(client, new
            {
                operation = "SetSlot",
                revision = reused.State.Preparation!.View.Revision,
                slotIndex = 1,
                selection = new
                {
                    characterInstanceId = rivalId,
                    roleId = pick.RoleId,
                    cell = 2,
                    currentWeaponId = pick.CurrentWeaponId,
                    currentWeaponInstanceId = weaponInstanceId,
                    armorIds = new[] { armorDefinitionId },
                    armorInstanceIds = new[] { armorInstanceId },
                    characterSkillInstanceIds = new[] { characterSkillId },
                },
            });
            Assert.False(conflict.Accepted);
            Assert.Equal(PreparationRejectCode.DuplicateWeapon, conflict.Reject);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static async Task<string> CreateCharacterAsync(HttpClient client, long revision, string roleId, string name)
    {
        var state = await PostAsync<HostStateDto>(client, "/api/collection/create", new
        {
            revision,
            roleId,
            name,
        });
        return state.CharacterCollection!.Characters
            .Single(character => character.Name == name).CharacterInstanceId;
    }

    private static Pick[] ChooseRoster(HostStateDto state, int seatIndex, bool reverseRoles)
    {
        var catalog = Assert.IsType<HostPreparationDto>(state.Preparation);
        var collection = Assert.IsType<HostCharacterCollectionDto>(state.CharacterCollection);
        Assert.Equal(seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1, collection.Owner);
        var roles = reverseRoles ? catalog.Roles.Reverse() : catalog.Roles;
        var usedWeapons = new HashSet<string>(StringComparer.Ordinal);
        var picks = new List<Pick>(3);
        foreach (var role in roles)
        {
            if (picks.Count == 3)
            {
                break;
            }

            var allowed = catalog.Weapons
                .Where(weapon => role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal)
                    && !usedWeapons.Contains(weapon.Id))
                .Take(2)
                .ToArray();
            if (allowed.Length < 2)
            {
                continue;
            }

            var character = collection.Characters.FirstOrDefault(item => item.RoleId == role.Id);
            Assert.NotNull(character);
            foreach (var weapon in allowed)
            {
                usedWeapons.Add(weapon.Id);
            }

            var slotIndex = picks.Count;
            picks.Add(new Pick(
                slotIndex,
                seatIndex * 3 + slotIndex + 1,
                seatIndex * 3 + slotIndex + 1,
                role.Id,
                role.Name,
                role.MaxHp,
                allowed[0].Id,
                allowed[1].Id,
                character!.CharacterInstanceId));
        }

        Assert.Equal(3, picks.Count);
        Assert.Equal(6, usedWeapons.Count);
        return picks.ToArray();
    }

    /// <summary>
    /// 准备期阵容选择载荷。具名 record 而不是匿名类型：调用方需要在
    /// 复制选择的同时改写防具装配（<c>with</c>）。
    /// </summary>
    private sealed record SelectionPayload
    {
        public string CharacterInstanceId { get; init; } = string.Empty;
        public string RoleId { get; init; } = string.Empty;
        public int Cell { get; init; }
        public string? CurrentWeaponId { get; init; }
        public string? ReserveWeaponId { get; init; }
        public IReadOnlyList<string>? ArmorIds { get; init; }
    }

    private static SelectionPayload ToSelection(Pick pick) => new()
    {
        CharacterInstanceId = pick.CharacterInstanceId,
        RoleId = pick.RoleId,
        Cell = pick.Cell,
        CurrentWeaponId = pick.CurrentWeaponId,
        ReserveWeaponId = pick.ReserveWeaponId,
    };

    private static void AssertPreparingView(
        PreparationView view,
        PreparationStage stage,
        PlayerSide? actingSeat,
        long revision,
        bool player0Locked,
        bool player1Locked,
        bool canStartBattle)
    {
        Assert.Equal(stage, view.Stage);
        Assert.Equal(actingSeat, view.ActingSeat);
        Assert.Equal(revision, view.Revision);
        Assert.Equal(player0Locked, view.Player0Locked);
        Assert.Equal(player1Locked, view.Player1Locked);
        Assert.Equal(canStartBattle, view.CanStartBattle);
        if (stage is PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1)
        {
            Assert.Equal(3, view.DraftSlots.Count);
            Assert.Equal(new[] { 0, 1, 2 }, view.DraftSlots.Select(slot => slot.SlotIndex).Order().ToArray());
        }
    }

    private static void AssertEmptyPrivateSlot(PreparationDraftSlotView slot)
    {
        Assert.Null(slot.RoleId);
        Assert.Null(slot.RoleName);
        Assert.Null(slot.Cell);
        Assert.Null(slot.CurrentWeaponId);
        Assert.Null(slot.CurrentWeaponName);
        Assert.Null(slot.ReserveWeaponId);
        Assert.Null(slot.ReserveWeaponName);
        Assert.Null(slot.CharacterInstanceId);
    }

    private static void AssertMatchesRevealed(
        IReadOnlyList<PreparationRevealedSlotView> revealed,
        IReadOnlyList<Pick> player0,
        IReadOnlyList<Pick> player1)
    {
        foreach (var expected in player0.Concat(player1))
        {
            var seat = expected.UnitId <= 3 ? PlayerSide.Player0 : PlayerSide.Player1;
            var actual = revealed.Single(slot => slot.UnitId == expected.UnitId);
            Assert.Equal(expected.SlotIndex % 3, actual.SlotIndex);
            Assert.Equal(seat, actual.Seat);
            Assert.Equal(expected.Cell, actual.Cell);
            Assert.Equal(expected.RoleId, actual.RoleId);
            Assert.Equal(expected.RoleName, actual.RoleName);
            Assert.Equal(expected.CurrentWeaponId, actual.CurrentWeaponId);
            Assert.Equal(expected.CharacterInstanceId, actual.CharacterInstanceId);
        }
    }

    private static void AssertReserveIsNotInRevealedJson(string raw)
    {
        using var document = JsonDocument.Parse(raw);
        var view = document.RootElement.GetProperty("preparation").GetProperty("view");
        Assert.Equal(JsonValueKind.Array, view.GetProperty("draftSlots").ValueKind);
        Assert.Equal(0, view.GetProperty("draftSlots").GetArrayLength());
        var revealedSlots = view.GetProperty("revealedSlots");
        Assert.Equal(6, revealedSlots.GetArrayLength());
        foreach (var slot in revealedSlots.EnumerateArray())
        {
            foreach (var property in slot.EnumerateObject())
            {
                Assert.DoesNotContain("reserve", property.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"GET {path} -> {(int)response.StatusCode}: {raw}");
        var value = JsonSerializer.Deserialize<T>(raw, JsonOptions);
        Assert.NotNull(value);
        return value!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object payload)
    {
        using var response = await client.PostAsJsonAsync(path, payload, JsonOptions, TestContext.Current.CancellationToken);
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"POST {path} -> {(int)response.StatusCode}: {raw}");
        if (typeof(T) == typeof(HostStateDto))
        {
            using var document = JsonDocument.Parse(raw);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("accepted", out _)
                && document.RootElement.TryGetProperty("state", out _))
            {
                var write = JsonSerializer.Deserialize<HostWriteResponse>(raw, JsonOptions);
                Assert.NotNull(write);
                Assert.True(write!.Accepted, $"POST {path} rejected: {write.Reject}");
                return (T)(object)write.State;
            }
        }
        var value = JsonSerializer.Deserialize<T>(raw, JsonOptions);
        Assert.NotNull(value);
        return value!;
    }

    private static async Task<HostStateDto> ReadWriteStateAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"POST write -> {(int)response.StatusCode}: {raw}");
        var write = JsonSerializer.Deserialize<HostWriteResponse>(raw, JsonOptions);
        Assert.NotNull(write);
        Assert.True(write!.Accepted, $"POST write rejected: {write.Reject}");
        return write.State;
    }

    private static Task<HostPreparationResponse> PostPreparationAsync(HttpClient client, object payload)
        => PostAsync<HostPreparationResponse>(client, "/api/preparation", payload);

    private static async Task<(HttpStatusCode Status, string Body)> PostRawAsync(HttpClient client, string path, object payload)
    {
        using var response = await client.PostAsJsonAsync(path, payload, JsonOptions, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private sealed record Pick(
        int SlotIndex,
        int UnitId,
        int Cell,
        string RoleId,
        string RoleName,
        int MaxHp,
        string CurrentWeaponId,
        string ReserveWeaponId,
        string CharacterInstanceId);
    [Fact]
    public async Task Hotseat_transcript_replay_enforces_handoff_and_recorded_active_seat()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, hotSeat: true, characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-collection-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
        var createdArmor = await PostAsync<HostStateDto>(client, "/api/collection/armor/create", new
        {
            revision = catalog.View.Revision,
            definitionId = catalog.Armors!.First().Id,
        });
        var transcriptArmor = Assert.Single(createdArmor.CharacterCollection!.Armors!);
        var profiledArmor = await PostAsync<HostStateDto>(client, "/api/collection/armor/profile", new
        {
            revision = createdArmor.Preparation!.View.Revision,
            armorInstanceId = transcriptArmor.InstanceId,
            profile = transcriptArmor.Profile! with { Name = "Transcript armor individual" },
        });
        var deletedArmor = await PostAsync<HostStateDto>(client, "/api/collection/armor/delete", new
        {
            revision = profiledArmor.Preparation!.View.Revision,
            armorInstanceId = transcriptArmor.InstanceId,
        });
        Assert.DoesNotContain(deletedArmor.CharacterCollection!.Armors!, item => item.InstanceId == transcriptArmor.InstanceId);
        catalog = deletedArmor.Preparation!;

        var createdWeapon = await PostAsync<HostStateDto>(client, "/api/collection/weapon/create", new
        {
            revision = catalog.View.Revision,
            definitionId = catalog.Weapons[0].Id,
        });
        var transcriptWeapon = Assert.Single(createdWeapon.CharacterCollection!.Weapons!,
            item => item.DefinitionId == catalog.Weapons[0].Id);
        var profiledWeapon = await PostAsync<HostStateDto>(client, "/api/collection/weapon/profile", new
        {
            revision = createdWeapon.Preparation!.View.Revision,
            weaponInstanceId = transcriptWeapon.InstanceId,
            profile = transcriptWeapon.Profile! with
            {
                Name = "Transcript profile individual",
                Range = transcriptWeapon.Profile.Range + 1,
            },
        });
        var deletedWeapon = await PostAsync<HostStateDto>(client, "/api/collection/weapon/delete", new
        {
            revision = profiledWeapon.Preparation!.View.Revision,
            weaponInstanceId = transcriptWeapon.InstanceId,
        });
        Assert.DoesNotContain(deletedWeapon.CharacterCollection!.Weapons!, item => item.InstanceId == transcriptWeapon.InstanceId);
        catalog = deletedWeapon.Preparation!;
        var player0 = ChooseRoster(deletedWeapon, seatIndex: 0, reverseRoles: false);
        var state = await FillSeatAsync(client, catalog, player0);
        var locked0 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(locked0.Accepted);

        var player1 = ChooseRoster(locked0.State, seatIndex: 1, reverseRoles: true);
        state = await FillSeatAsync(client, catalog, player1, locked0.State);
        var locked1 = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(locked1.Accepted);

        var revealed = locked1.State.Preparation!;
        var began = await PostPreparationAsync(client, new
        {
            operation = "BeginBattle",
            revision = revealed.View.Revision,
        });
        Assert.True(began.Accepted);
        Assert.True(began.Ack!.Accepted);
        state = began.State;

        for (var step = 0; step < 200 && state.PendingSeat != PlayerSide.Player1; step++)
        {
            Assert.Equal(PlayerSide.Player0, state.ActiveSeat);
            HostIntentResponse response;
            if (state.AwaitingHuman)
            {
                response = await PostAsync<HostIntentResponse>(client, "/api/intent", new
                {
                    kind = IntentKind.SubmitPlan,
                    plan = new { steps = Array.Empty<object>() },
                });
            }
            else
            {
                response = await PostAsync<HostIntentResponse>(client, "/api/intent", new
                {
                    kind = IntentKind.AdvanceTick,
                });
            }

            Assert.True(response.Ack.Accepted, $"step {step}: {response.Ack.Reject}/{response.Ack.ActionReject?.Code}");
            state = response.State;
        }

        Assert.Equal(PlayerSide.Player1, state.PendingSeat);
        var handed = await PostAsync<HostStateDto>(client, "/api/handoff", new { });
        Assert.Equal(PlayerSide.Player1, handed.ActiveSeat);
        Assert.Equal(PlayerSide.Player1, handed.PendingSeat);

        var player1Turn = await PostAsync<HostIntentResponse>(client, "/api/intent", new
        {
            kind = IntentKind.SubmitPlan,
            plan = new { steps = Array.Empty<object>() },
        });
        Assert.True(player1Turn.Ack.Accepted, player1Turn.Ack.Reject.ToString());

        var transcript = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
        Assert.True(transcript.HotSeat);
        Assert.Contains(transcript.Operations, operation => operation.Op == "collection.armor.create");
        Assert.Contains(transcript.Operations, operation => operation.Op == "collection.armor.profile.update");
        Assert.Contains(transcript.Operations, operation => operation.Op == "collection.armor.delete");
        Assert.Contains(transcript.Operations, operation => operation.Op == "handoff");
        Assert.Contains(transcript.Operations,
            operation => operation.Op == "intent" && operation.Seat == PlayerSide.Player1);

        await PostAsync<HostStateDto>(client, "/api/new", new { seed = 912UL });
        var imported = await PostAsync<HostStateDto>(client, "/api/session/import", transcript);
        Assert.Equal(PlayerSide.Player1, imported.ActiveSeat);
        var importedTranscript = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
        Assert.Equal(transcript.Digest, importedTranscript.Digest);
        Assert.Equal(transcript.Operations.Count, importedTranscript.Operations.Count);

        var forgedOperations = transcript.Operations
            .Select(operation => operation.Op == "intent" && operation.Seat == PlayerSide.Player1
                ? operation with { Seat = PlayerSide.Player0 }
                : operation)
            .ToArray();
        var forged = transcript with { Operations = forgedOperations };
        var rejected = await PostRawAsync(client, "/api/session/import", forged);
        Assert.Equal(HttpStatusCode.Conflict, rejected.Status);
        Assert.Contains("seat", rejected.Body, StringComparison.OrdinalIgnoreCase);
        var afterRejected = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(imported.ReplayDigest, afterRejected.ReplayDigest);
        Assert.Equal(PlayerSide.Player1, afterRejected.ActiveSeat);

    }

    [Fact]
    public async Task Transcript_import_recreates_characters_created_during_the_recorded_preparation()
    {
        var archivePath = Path.Combine(Path.GetTempPath(), "atb-create-replay-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(
                fixtureMode: false, characterCollectionPath: archivePath);
            using var client = host.Client;
            string createdId;
            string createdName;
            CharacterInstanceProfile editedProfile;
            long battleRevision;
            {
                var initial = await GetAsync<HostStateDto>(client, "/api/state");
                var catalog = Assert.IsType<HostPreparationDto>(initial.Preparation);
                var role = catalog.Roles.First(candidate => candidate.WeaponCategories.Count >= 2);
                createdName = "转录重建的角色个体";
                var created = await PostAsync<HostStateDto>(client, "/api/collection/create", new
                {
                    revision = catalog.View.Revision,
                    roleId = role.Id,
                    name = createdName,
                });
                var individual = Assert.Single(created.CharacterCollection!.Characters,
                    candidate => candidate.Name == createdName);
                createdId = individual.CharacterInstanceId;
                var profile = Assert.IsType<CharacterInstanceProfile>(individual.Profile);
                editedProfile = profile with { BaseTick = profile.BaseTick + 2 };
                var edited = await PostAsync<HostStateDto>(client, "/api/collection/profile", new HostCharacterProfileUpdateRequest
                {
                    Revision = created.Preparation!.View.Revision,
                    CharacterInstanceId = createdId,
                    Profile = editedProfile,
                });
                Assert.Equal(editedProfile.BaseTick, Assert.Single(edited.CharacterCollection!.Characters,
                    candidate => candidate.CharacterInstanceId == createdId).Profile!.BaseTick);

                var picks0 = ChooseRoster(edited, seatIndex: 0, reverseRoles: false);
                picks0[0] = picks0[0] with { CharacterInstanceId = createdId, RoleId = role.Id, RoleName = role.Name };
                var filled0 = await FillSeatAsync(client, catalog, picks0, edited);
                var locked0 = await PostPreparationAsync(client, new
                {
                    operation = "Lock",
                    revision = filled0.Preparation!.View.Revision,
                });
                Assert.True(locked0.Accepted, locked0.Reject.ToString());

                var picks1 = ChooseRoster(locked0.State, seatIndex: 1, reverseRoles: true);
                var filled1 = await FillSeatAsync(client, catalog, picks1, locked0.State);
                var locked1 = await PostPreparationAsync(client, new
                {
                    operation = "Lock",
                    revision = filled1.Preparation!.View.Revision,
                });
                Assert.True(locked1.Accepted, locked1.Reject.ToString());
                var began = await PostPreparationAsync(client, new
                {
                    operation = "BeginBattle",
                    revision = locked1.State.Preparation!.View.Revision,
                });
                Assert.True(began.Accepted, began.Reject.ToString());
                battleRevision = began.State.View!.Battle.Revision;

                var transcript = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
                var createOp = Assert.Single(transcript.Operations,
                    operation => operation.Op == "collection.character.create" && operation.CharacterInstanceId == createdId);
                Assert.Equal(PlayerSide.Player0, createOp.Seat);
                Assert.Equal(role.Id, createOp.CharacterRoleId);
                Assert.Equal(createdName, createOp.CharacterName);

                await PostAsync<HostStateDto>(client, "/api/new", new { seed = 1081UL });
                var imported = await PostAsync<HostStateDto>(client, "/api/session/import", transcript);
                Assert.Equal(battleRevision, imported.View!.Battle.Revision);
                var restoredUnit = Assert.Single(imported.View!.OwnUnits ?? [],
                    unit => unit.RoleInstanceId == "character:" + createdId);
                Assert.Equal(editedProfile.MaxHp, imported.View!.Battle.Units
                    .Single(unit => unit.UnitId == restoredUnit.UnitId).MaxHp);
                var exported = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
                Assert.Equal(transcript.Digest, exported.Digest);
                Assert.Equal(transcript.Operations.Count, exported.Operations.Count);
            }
        }
        finally
        {
            if (File.Exists(archivePath)) File.Delete(archivePath);
        }
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// Black-box acceptance for the Host concept catalog and POST /api/concepts write endpoint:
/// read-only catalog, single-slot replacement, replay of accepted preparation commands,
/// post-battle freeze, and transcript round-trip of the selected concepts.
/// </summary>
public sealed class ConceptSelectionHttpTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Catalog_exposes_all_slots_and_single_slot_selection_preserves_other_concepts()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(
            fixtureMode: false,
            characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-concepts-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var meta = await GetAsync<HostMetaDto>(client, "/api/meta");
        Assert.NotNull(meta.Concepts);
        var slots = meta.Concepts.Select(item => item.Slot).Distinct(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            [
                HostConceptCatalog.BattlefieldSlot,
                HostConceptCatalog.PhaseGraphSlot,
                HostConceptCatalog.TempoSlot,
                HostConceptCatalog.VisibilitySlot,
                HostConceptCatalog.RuleSetSlot,
                HostConceptCatalog.ProtocolSlot,
            ],
            slots);
        Assert.All(meta.Concepts, descriptor => Assert.False(string.IsNullOrWhiteSpace(descriptor.Signature)));
        Assert.All(meta.Concepts, descriptor => Assert.NotEmpty(descriptor.Capabilities));

        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(PlayerSide.Player0, initial.Preparation!.View.InitialActingSeat);
        Assert.Equal("standard", initial.Concepts!.Ids[HostConceptCatalog.VisibilitySlot]);
        Assert.Equal("standard", initial.Concepts.Ids[HostConceptCatalog.RuleSetSlot]);
        var initialVisibilitySignature = initial.Concepts.Signatures[HostConceptCatalog.VisibilitySlot];

        var visibility = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = initial.Preparation!.View.Revision,
            visibility = "open",
        });
        Assert.True(visibility.Accepted, visibility.Reject);
        Assert.Equal("open", visibility.State.Concepts!.Ids[HostConceptCatalog.VisibilitySlot]);
        Assert.Equal("standard", visibility.State.Concepts.Ids[HostConceptCatalog.RuleSetSlot]);
        Assert.Equal("standard", visibility.State.Concepts.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.NotEqual(initialVisibilitySignature, visibility.State.Concepts.Signatures[HostConceptCatalog.VisibilitySlot]);

        var rules = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = visibility.State.Preparation!.View.Revision,
            ruleSet = "first-fall",
        });
        Assert.True(rules.Accepted, rules.Reject);
        Assert.Equal("open", rules.State.Concepts!.Ids[HostConceptCatalog.VisibilitySlot]);
        Assert.Equal("first-fall", rules.State.Concepts.Ids[HostConceptCatalog.RuleSetSlot]);
        Assert.Equal("standard", rules.State.Concepts.Ids[HostConceptCatalog.TempoSlot]);
        Assert.Equal("standard", rules.State.Concepts.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.Equal(visibility.State.Concepts.Signatures[HostConceptCatalog.TempoSlot], rules.State.Concepts.Signatures[HostConceptCatalog.TempoSlot]);

        var tempo = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = rules.State.Preparation!.View.Revision,
            tempo = "swift",
        });
        Assert.True(tempo.Accepted, tempo.Reject);
        Assert.Equal("first-fall", tempo.State.Concepts!.Ids[HostConceptCatalog.RuleSetSlot]);
        Assert.Equal("swift", tempo.State.Concepts.Ids[HostConceptCatalog.TempoSlot]);
        Assert.Equal(rules.State.Concepts.Signatures[HostConceptCatalog.RuleSetSlot], tempo.State.Concepts.Signatures[HostConceptCatalog.RuleSetSlot]);

        var phaseGraph = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = tempo.State.Preparation!.View.Revision,
            phaseGraph = "duel-flow",
        });
        Assert.True(phaseGraph.Accepted, phaseGraph.Reject);
        Assert.Equal("duel-flow", phaseGraph.State.Concepts!.Ids[HostConceptCatalog.PhaseGraphSlot]);
        Assert.Equal("standard", phaseGraph.State.Concepts.Ids[HostConceptCatalog.ProtocolSlot]);
        Assert.Equal("first-fall", phaseGraph.State.Concepts.Ids[HostConceptCatalog.RuleSetSlot]);
        Assert.Equal("swift", phaseGraph.State.Concepts.Ids[HostConceptCatalog.TempoSlot]);
        Assert.Equal(tempo.State.Concepts.Ids[HostConceptCatalog.VisibilitySlot], phaseGraph.State.Concepts.Ids[HostConceptCatalog.VisibilitySlot]);
        Assert.Equal(tempo.State.Concepts.Ids[HostConceptCatalog.BattlefieldSlot], phaseGraph.State.Concepts.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.NotEqual(tempo.State.Concepts.Signatures[HostConceptCatalog.PhaseGraphSlot], phaseGraph.State.Concepts.Signatures[HostConceptCatalog.PhaseGraphSlot]);

        var protocol = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = phaseGraph.State.Preparation!.View.Revision,
            protocol = "player-two-first",
        });
        Assert.True(protocol.Accepted, protocol.Reject);
        Assert.Equal("player-two-first", protocol.State.Concepts!.Ids[HostConceptCatalog.ProtocolSlot]);
        Assert.Equal("duel-flow", protocol.State.Concepts.Ids[HostConceptCatalog.PhaseGraphSlot]);
        Assert.Equal("first-fall", protocol.State.Concepts.Ids[HostConceptCatalog.RuleSetSlot]);
        Assert.Equal("swift", protocol.State.Concepts.Ids[HostConceptCatalog.TempoSlot]);
        Assert.Equal(phaseGraph.State.Concepts.Ids[HostConceptCatalog.VisibilitySlot], protocol.State.Concepts.Ids[HostConceptCatalog.VisibilitySlot]);
        Assert.Equal(phaseGraph.State.Concepts.Ids[HostConceptCatalog.BattlefieldSlot], protocol.State.Concepts.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.NotEqual(phaseGraph.State.Concepts.Signatures[HostConceptCatalog.ProtocolSlot], protocol.State.Concepts.Signatures[HostConceptCatalog.ProtocolSlot]);
        Assert.Equal("PreparingPlayer1", protocol.State.Preparation!.View.Stage.ToString());
        Assert.Equal("Player1", protocol.State.Preparation.View.ActingSeat?.ToString());
        Assert.Equal(PlayerSide.Player1, protocol.State.Preparation.View.InitialActingSeat);
        Assert.Equal("player-two-first", protocol.State.Preparation.View.ProtocolId);

        var fetched = await GetAsync<HostStateDto>(client, "/api/state");
        AssertConceptStateEqual(protocol.State.Concepts, fetched.Concepts);
    }

    [Fact]
    public async Task Unknown_concept_and_stale_revision_are_rejected_without_mutating_session()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(
            fixtureMode: false,
            characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-concepts-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var revision = initial.Preparation!.View.Revision;

        using var unknown = await client.PostAsJsonAsync("/api/concepts", new
        {
            revision,
            visibility = "does-not-exist",
        }, JsonOptions, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var stale = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = revision + 99,
            ruleSet = "direct-hp",
        });
        Assert.False(stale.Accepted);
        Assert.Equal("StaleRevision", stale.Reject);

        var after = await GetAsync<HostStateDto>(client, "/api/state");
        AssertConceptStateEqual(initial.Concepts, after.Concepts);
        Assert.Equal(revision, after.Preparation!.View.Revision);
    }

    [Fact]
    public async Task Battlefield_switch_replays_accepted_preparation_and_rejects_incompatible_roster()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(
            fixtureMode: false,
            characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-concepts-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        var catalog = Assert.IsType<HostPreparationDto>(state.Preparation);
        var duel = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = catalog.View.Revision,
            battlefield = "duel",
        });
        Assert.True(duel.Accepted, duel.Reject);
        Assert.Equal("duel", duel.State.Concepts!.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.Equal(1, duel.State.Preparation!.View.Battlefield.Positions.Count(position => position.Side == BattlefieldSide.Player0));

        var first = FirstPick(catalog, catalog.Roles[0], slotIndex: 0);
        state = await DeployAsync(client, first, duel.State, cell: 1);
        Assert.Equal(first.RoleId, state.Preparation!.View.DraftSlots[0].RoleId);

        var standard = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = state.Preparation.View.Revision,
            battlefield = "standard",
        });
        Assert.True(standard.Accepted, standard.Reject);
        Assert.Equal(first.RoleId, standard.State.Preparation!.View.DraftSlots[0].RoleId);
        Assert.Equal(1, standard.State.Preparation.View.DraftSlots[0].Cell);
        Assert.Equal("standard", standard.State.Concepts!.Ids[HostConceptCatalog.BattlefieldSlot]);

        var second = FirstPick(catalog, catalog.Roles[1], slotIndex: 1);
        state = await DeployAsync(client, second, standard.State, cell: 2);
        var rejected = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = state.Preparation!.View.Revision,
            battlefield = "duel",
        });
        Assert.False(rejected.Accepted);
        Assert.Equal("IncompatibleWithPreparation", rejected.Reject);
        Assert.Equal("standard", rejected.State.Concepts!.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.Equal(second.RoleId, rejected.State.Preparation!.View.DraftSlots[1].RoleId);
    }

    [Fact]
    public async Task Connected_linear_concepts_expose_arbitrary_asymmetric_lines()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(
            fixtureMode: false,
            characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-connected-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        var catalog = Assert.IsType<HostPreparationDto>(state.Preparation);
        var descriptors = HostConceptCatalog.Descriptors
            .Where(descriptor => descriptor.Slot == HostConceptCatalog.BattlefieldSlot)
            .Select(descriptor => descriptor.Id)
            .ToArray();
        Assert.Contains("connected-4v5", descriptors);
        Assert.Contains("connected-5v5", descriptors);

        var selected = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = catalog.View.Revision,
            battlefield = "connected-4v5",
        });
        Assert.True(selected.Accepted, selected.Reject);
        Assert.Equal("connected-4v5", selected.State.Concepts!.Ids[HostConceptCatalog.BattlefieldSlot]);
        Assert.Equal(9, selected.State.Preparation!.View.Battlefield.Positions.Count);
        Assert.Equal(4, selected.State.Preparation.View.Battlefield.Positions.Count(position => position.Side == BattlefieldSide.Player0));
        Assert.Equal(5, selected.State.Preparation.View.Battlefield.Positions.Count(position => position.Side == BattlefieldSide.Player1));
        Assert.Contains("跨侧连通 是", HostConceptCatalog.Descriptors
            .Single(descriptor => descriptor.Id == "connected-4v5").Capabilities);
    }

    [Fact]
    public async Task Concepts_freeze_after_battle_and_survive_transcript_replay()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync(
            fixtureMode: false,
            characterCollectionPath: Path.Combine(Path.GetTempPath(), "atb-concepts-" + Guid.NewGuid().ToString("N") + ".json"));
        using var client = host.Client;

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        var catalog = Assert.IsType<HostPreparationDto>(state.Preparation);
        var selected = await PostAsync<HostConceptResponse>(client, "/api/concepts", new
        {
            revision = catalog.View.Revision,
            ruleSet = "first-fall",
            visibility = "open",
            tempo = "swift",
        });
        Assert.True(selected.Accepted, selected.Reject);
        var expectedConcepts = selected.State.Concepts!;

        state = await DeployAndLockAsync(client, catalog, selected.State, seatIndex: 0, cell: 3);
        state = await DeployAndLockAsync(client, catalog, state, seatIndex: 1, cell: 4);
        var began = await PostPreparationAsync(client, new
        {
            operation = "BeginBattle",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(began.Accepted, began.Reject.ToString());
        Assert.True(began.Ack!.Accepted);
        AssertConceptStateEqual(expectedConcepts, began.State.Concepts);

        using var frozen = await client.PostAsJsonAsync("/api/concepts", new
        {
            revision = began.State.Preparation?.View.Revision ?? 0,
            ruleSet = "direct-hp",
        }, JsonOptions, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, frozen.StatusCode);
        var frozenResponse = await frozen.Content.ReadFromJsonAsync<HostConceptResponse>(JsonOptions, TestContext.Current.CancellationToken);
        Assert.False(frozenResponse!.Accepted);
        Assert.Equal("BattleStarted", frozenResponse.Reject);

        var transcript = await GetAsync<HostTranscriptDto>(client, "/api/session/export");
        Assert.Contains(transcript.Operations, operation => operation.Op == "concept.select");
        await PostAsync<HostStateDto>(client, "/api/new", new { seed = 20261218UL });
        var imported = await PostAsync<HostStateDto>(client, "/api/session/import", transcript);
        AssertConceptStateEqual(expectedConcepts, imported.Concepts);
        Assert.Equal(transcript.Digest, (await GetAsync<HostTranscriptDto>(client, "/api/session/export")).Digest);
    }

    private static void AssertConceptStateEqual(HostConceptStateDto? expected, HostConceptStateDto? actual)
    {
        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.Equal(
            expected.Ids.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            actual.Ids.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(
            expected.Signatures.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            actual.Signatures.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    private sealed record Pick(int SlotIndex, string RoleId, string CharacterInstanceId, string CurrentWeaponId, string ReserveWeaponId);

    private static Pick FirstPick(HostPreparationDto catalog, RoleCoreDefinition role, int slotIndex)
    {
        var weapons = catalog.Weapons
            .Where(weapon => role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal))
            .Take(2)
            .ToArray();
        Assert.Equal(2, weapons.Length);
        return new Pick(slotIndex, role.Id, "", weapons[0].Id, weapons[1].Id);
    }

    private static async Task<HostStateDto> DeployAsync(HttpClient client, Pick pick, HostStateDto state, int cell)
    {
        var collection = Assert.IsType<HostCharacterCollectionDto>(state.CharacterCollection);
        var character = collection.Characters.First(item => item.RoleId == pick.RoleId);
        var selection = new
        {
            characterInstanceId = character.CharacterInstanceId,
            roleId = pick.RoleId,
            currentWeaponId = pick.CurrentWeaponId,
            reserveWeaponId = pick.ReserveWeaponId,
        };
        var set = await PostPreparationAsync(client, new
        {
            operation = "SetSlot",
            revision = state.Preparation!.View.Revision,
            slotIndex = pick.SlotIndex,
            selection,
        });
        Assert.True(set.Accepted, set.Reject.ToString());
        var placed = await PostPreparationAsync(client, new
        {
            operation = "SetPosition",
            revision = set.State.Preparation!.View.Revision,
            slotIndex = pick.SlotIndex,
            cell,
        });
        Assert.True(placed.Accepted, placed.Reject.ToString());
        return placed.State;
    }

    private static async Task<HostStateDto> DeployAndLockAsync(
        HttpClient client,
        HostPreparationDto catalog,
        HostStateDto state,
        int seatIndex,
        int cell)
    {
        var role = seatIndex == 0 ? catalog.Roles[0] : catalog.Roles[1];
        var pick = FirstPick(catalog, role, slotIndex: 0);
        state = await DeployAsync(client, pick, state, cell);
        var locked = await PostPreparationAsync(client, new
        {
            operation = "Lock",
            revision = state.Preparation!.View.Revision,
        });
        Assert.True(locked.Accepted, locked.Reject.ToString());
        return locked.State;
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
        var value = JsonSerializer.Deserialize<T>(raw, JsonOptions);
        Assert.NotNull(value);
        return value!;
    }

    private static Task<HostPreparationResponse> PostPreparationAsync(HttpClient client, object payload)
        => PostAsync<HostPreparationResponse>(client, "/api/preparation", payload);
}

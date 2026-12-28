using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// 写命令契约的验收：修订过期是「输掉版本竞争」，因此统一为 HTTP 200 + 拒绝码 + 最新投影；
/// 真正的错误按性质分层：请求契约 400、业务冲突 409、未知异常 500。
/// </summary>
public sealed class HostWriteContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static string NewPath(string prefix)
        => Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N") + ".json");

    private static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Stale_revision_on_a_weapon_write_is_a_rejection_with_the_latest_state()
    {
        var path = NewPath("atb-write-stale-weapon-");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var initial = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var current = initial!.Preparation!.View.Revision;
            var weaponsBefore = initial.CharacterCollection?.Weapons?.Count ?? 0;

            using var rejected = await host.Client.PostAsJsonAsync(
                "/api/collection/weapon/create",
                new HostWeaponInstanceCreateRequest
                {
                    Revision = current + 1000,
                    DefinitionId = initial.Preparation.Weapons[0].Id,
                },
                JsonOptions,
                TestContext.Current.CancellationToken);

            // 修订过期不再是异常：200 + 明确的拒绝码 + 最新投影。
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var body = await rejected.Content.ReadFromJsonAsync<HostWriteResponse>(JsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(body);
            Assert.False(body!.Accepted);
            Assert.Equal("StaleRevision", body.Reject);
            Assert.NotNull(body.State);
            Assert.NotNull(body.State!.Preparation);
            Assert.Equal(current, body.State.Preparation!.View.Revision);
            Assert.Equal(weaponsBefore, body.State.CharacterCollection?.Weapons?.Count ?? 0);

            // 拒绝不得留下半提交状态：用当前修订号重试一次，只会新增一个个体。
            using var accepted = await host.Client.PostAsJsonAsync(
                "/api/collection/weapon/create",
                new HostWeaponInstanceCreateRequest
                {
                    Revision = current,
                    DefinitionId = initial.Preparation.Weapons[0].Id,
                },
                JsonOptions,
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            var retry = await accepted.Content.ReadFromJsonAsync<HostWriteResponse>(JsonOptions, TestContext.Current.CancellationToken);
            Assert.True(retry!.Accepted);
            Assert.Null(retry.Reject);
            Assert.Equal(weaponsBefore + 1, retry.State.CharacterCollection?.Weapons?.Count ?? 0);
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task Stale_revision_on_a_character_profile_write_is_a_rejection_with_the_latest_state()
    {
        var path = NewPath("atb-write-stale-profile-");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var initial = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var current = initial!.Preparation!.View.Revision;
            var character = initial.CharacterCollection!.Characters.First();

            using var rejected = await host.Client.PostAsJsonAsync(
                "/api/collection/profile",
                new HostCharacterProfileUpdateRequest
                {
                    Revision = current + 1000,
                    CharacterInstanceId = character.CharacterInstanceId,
                    Profile = character.Profile,
                },
                JsonOptions,
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var body = await rejected.Content.ReadFromJsonAsync<HostWriteResponse>(JsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(body);
            Assert.False(body!.Accepted);
            Assert.Equal("StaleRevision", body.Reject);
            Assert.NotNull(body.State);
            Assert.Equal(current, body.State!.Preparation!.View.Revision);
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task Unknown_skill_definition_is_a_request_contract_error()
    {
        var path = NewPath("atb-write-unknown-skill-");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var initial = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);

            using var response = await host.Client.PostAsJsonAsync(
                "/api/collection/skill/create",
                new HostSkillInstanceCreateRequest
                {
                    Revision = initial!.Preparation!.View.Revision,
                    DefinitionId = "sk_definition_that_does_not_exist",
                },
                JsonOptions,
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task Deleting_an_inventory_instance_the_player_does_not_own_is_a_business_conflict()
    {
        var path = NewPath("atb-write-conflict-");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var initial = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);

            using var response = await host.Client.PostAsJsonAsync(
                "/api/collection/weapon/delete",
                new HostWeaponInstanceDeleteRequest
                {
                    Revision = initial!.Preparation!.View.Revision,
                    WeaponInstanceId = "weapon:not-owned-by-this-seat",
                },
                JsonOptions,
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task Missing_profile_body_is_a_request_contract_error()
    {
        var path = NewPath("atb-write-missing-profile-");
        try
        {
            using var host = await HostHttpTests.HostProcess.StartAsync(fixtureMode: false, characterCollectionPath: path);
            var initial = await host.Client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
            var character = initial!.CharacterCollection!.Characters.First();

            using var response = await host.Client.PostAsJsonAsync(
                "/api/collection/profile",
                new HostCharacterProfileUpdateRequest
                {
                    Revision = initial.Preparation!.View.Revision,
                    CharacterInstanceId = character.CharacterInstanceId,
                    Profile = null,
                },
                JsonOptions,
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally { Delete(path); }
    }

    [Fact]
    public void Error_mapping_separates_conflicts_request_errors_and_unknown_failures()
    {
        Assert.Equal(400, HostApiErrorMapper.StatusCodeFor(new HostRequestException("bad request")));
        Assert.Equal(400, HostApiErrorMapper.StatusCodeFor(new ArgumentException("bad argument")));
        Assert.Equal(409, HostApiErrorMapper.StatusCodeFor(new HostConflictException("conflict")));
        Assert.Equal(409, HostApiErrorMapper.StatusCodeFor(new InvalidOperationException("legacy conflict")));
        Assert.Equal(500, HostApiErrorMapper.StatusCodeFor(new Exception("unknown")));
        Assert.Equal(500, HostApiErrorMapper.StatusCodeFor(new NotSupportedException("unknown")));
    }
}

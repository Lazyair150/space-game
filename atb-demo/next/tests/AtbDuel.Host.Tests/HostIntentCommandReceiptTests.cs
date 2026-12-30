using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// Host command receipts make /api/intent retries idempotent even though each HTTP submission
/// generates a fresh Authority IntentId. The receipt binds the accepted ack to the client key
/// and fingerprint of the command payload so retries cannot advance the battle twice.
/// </summary>
public sealed class HostIntentCommandReceiptTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Repeating_an_accepted_intent_command_id_replays_the_receipt_without_advancing_battle()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync();
        using var client = host.Client;

        var payload = new { kind = IntentKind.SubmitPlan, plan = new { steps = Array.Empty<object>() }, commandId = "receipt-advance-1" };
        var first = await client.PostAsJsonAsync("/api/intent", payload, JsonOptions, TestContext.Current.CancellationToken);
        first.EnsureSuccessStatusCode();
        var firstResponse = await first.Content.ReadFromJsonAsync<HostIntentResponse>(JsonOptions, TestContext.Current.CancellationToken);
        Assert.NotNull(firstResponse);
        Assert.True(firstResponse.Ack.Accepted, firstResponse.Ack.Reject.ToString());
        Assert.False(firstResponse.Ack.Replayed);

        var retry = await client.PostAsJsonAsync("/api/intent", payload, JsonOptions, TestContext.Current.CancellationToken);
        retry.EnsureSuccessStatusCode();
        var retryResponse = await retry.Content.ReadFromJsonAsync<HostIntentResponse>(JsonOptions, TestContext.Current.CancellationToken);
        Assert.NotNull(retryResponse);
        Assert.Equal(firstResponse.Ack.IntentId, retryResponse.Ack.IntentId);
        Assert.Equal(firstResponse.Ack.Revision, retryResponse.Ack.Revision);
        Assert.True(retryResponse.Ack.Replayed);
        Assert.Equal(firstResponse.State.View!.Battle.Revision, retryResponse.State.View!.Battle.Revision);
        var stateAfterRetry = await client.GetFromJsonAsync<HostStateDto>("/api/state", JsonOptions, TestContext.Current.CancellationToken);
        Assert.NotNull(stateAfterRetry);
        Assert.Equal(firstResponse.State.View!.Battle.Revision, stateAfterRetry.View!.Battle.Revision);
    }

    [Fact]
    public async Task Reusing_an_intent_command_id_with_a_different_payload_is_rejected_as_duplicate_conflict()
    {
        using var host = await HostHttpTests.HostProcess.StartAsync();
        using var client = host.Client;

        var firstPayload = new { kind = IntentKind.SubmitPlan, plan = new { steps = Array.Empty<object>() }, commandId = "receipt-conflict-1" };
        var first = await client.PostAsJsonAsync("/api/intent", firstPayload, JsonOptions, TestContext.Current.CancellationToken);
        first.EnsureSuccessStatusCode();
        var firstResponse = await first.Content.ReadFromJsonAsync<HostIntentResponse>(JsonOptions, TestContext.Current.CancellationToken);
        Assert.NotNull(firstResponse);
        Assert.True(firstResponse.Ack.Accepted, firstResponse.Ack.Reject.ToString());

        var conflictPayload = new { kind = IntentKind.AdvanceTick, commandId = "receipt-conflict-1" };
        var conflict = await client.PostAsJsonAsync("/api/intent", conflictPayload, JsonOptions, TestContext.Current.CancellationToken);
        conflict.EnsureSuccessStatusCode();
        var conflictResponse = await conflict.Content.ReadFromJsonAsync<HostIntentResponse>(JsonOptions, TestContext.Current.CancellationToken);
        Assert.NotNull(conflictResponse);
        Assert.False(conflictResponse.Ack.Accepted);
        Assert.Equal(AuthorityRejectCode.DuplicateConflict, conflictResponse.Ack.Reject);
        Assert.Equal(firstResponse.State.View!.Battle.Revision, conflictResponse.State.View!.Battle.Revision);
    }
}

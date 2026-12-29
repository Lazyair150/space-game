using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Host-scoped idempotency for browser intent commands. Authority's own ledger protects
/// individual envelopes; this ledger preserves the original acknowledgement across HTTP retries
/// even after the live Authority revision has advanced.
/// </summary>
internal sealed class HostIntentCommandLedger
{
    private sealed record Entry(string Fingerprint, IntentAck Ack);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public bool TryResolve(
        PlayerSide seat,
        HostIntentRequest request,
        long currentRevision,
        Func<HostStateDto> snapshot,
        out HostIntentResponse response)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(snapshot);

        var commandId = request.CommandId;
        if (string.IsNullOrWhiteSpace(commandId))
        {
            response = null!;
            return false;
        }

        var key = Key(seat, commandId);
        if (!_entries.TryGetValue(key, out var entry))
        {
            response = null!;
            return false;
        }

        var ack = string.Equals(entry.Fingerprint, Fingerprint(request), StringComparison.Ordinal)
            ? entry.Ack with { Replayed = true }
            : new IntentAck
            {
                IntentId = commandId.Trim(),
                Accepted = false,
                Reject = AuthorityRejectCode.DuplicateConflict,
                Revision = currentRevision,
                Replayed = false,
            };
        response = new HostIntentResponse(ack, snapshot());
        return true;
    }

    public void Record(PlayerSide seat, HostIntentRequest request, IntentAck ack)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ack);
        if (string.IsNullOrWhiteSpace(request.CommandId))
            return;

        _entries[Key(seat, request.CommandId)] = new Entry(Fingerprint(request), ack);
    }

    public void Clear() => _entries.Clear();

    private static string Key(PlayerSide seat, string commandId)
        => string.Concat(((int)seat).ToString(System.Globalization.CultureInfo.InvariantCulture), "|", commandId.Trim());

    private static string Fingerprint(HostIntentRequest request)
    {
        var payload = JsonSerializer.Serialize(new
        {
            request.Kind,
            request.Plan,
            request.UnitId,
            request.NewTarget,
        }, JsonOptions);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

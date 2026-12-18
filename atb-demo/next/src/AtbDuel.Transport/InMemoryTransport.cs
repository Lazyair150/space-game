namespace AtbDuel.Transport;

/// <summary>
/// Server-side transport listener implemented by the authority gateway. Transport itself
/// holds no rules or session state; it only carries envelopes between a client connection
/// and the listener.
/// </summary>
public interface ITransportListener
{
    ServerMessage? OnMessage(string connectionId, ClientMessage message);

    void OnDisconnected(string connectionId);
}

/// <summary>
/// Deterministic in-process transport hub for local/loopback sessions and tests. It is a
/// mechanism adapter only: no wall-clock timing, threads or ordering races. Online transport
/// selection (WebSocket or other) remains a DG4/Q9 decision; the wire DTOs above are the
/// stable contract any future transport adapter carries.
/// </summary>
public sealed class InMemoryTransportHub
{
    private readonly Dictionary<string, InMemoryTransportClient> _clients = new(StringComparer.Ordinal);
    private int _nextConnection;

    public ITransportListener? Listener { get; set; }

    public InMemoryTransportClient Connect()
    {
        var connectionId = "conn-" + (++_nextConnection).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var client = new InMemoryTransportClient(this, connectionId);
        _clients.Add(connectionId, client);
        return client;
    }

    internal void Send(string connectionId, ClientMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!_clients.TryGetValue(connectionId, out var client))
        {
            return;
        }

        var response = Listener?.OnMessage(connectionId, message);
        if (response is not null)
        {
            client.Enqueue(response);
        }
    }

    internal void Disconnect(string connectionId)
    {
        if (!_clients.Remove(connectionId))
        {
            return;
        }

        Listener?.OnDisconnected(connectionId);
    }
}

/// <summary>A deterministic client endpoint: Send synchronously delivers replies into Received.</summary>
public sealed class InMemoryTransportClient
{
    private readonly InMemoryTransportHub _hub;
    private readonly List<ServerMessage> _received = [];
    private bool _connected = true;

    internal InMemoryTransportClient(InMemoryTransportHub hub, string connectionId)
    {
        _hub = hub;
        ConnectionId = connectionId;
    }

    public string ConnectionId { get; }

    public bool Connected => _connected;

    public IReadOnlyList<ServerMessage> Received => _received.ToArray();

    public void Send(ClientMessage message)
    {
        if (!_connected)
        {
            throw new InvalidOperationException("Transport connection is closed; reconnect before sending.");
        }

        _hub.Send(ConnectionId, message);
    }

    public void Disconnect()
    {
        if (!_connected)
        {
            return;
        }

        _connected = false;
        _hub.Disconnect(ConnectionId);
    }

    public void ClearReceived() => _received.Clear();

    internal void Enqueue(ServerMessage message) => _received.Add(message);
}

using System.Security.Cryptography;
using System.Text;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

public enum SupplyProducerKind { Jar, Liquid }
public enum SupplyProducerStatus { Running, Buffering, Backpressured, Paused, Faulted }

public sealed record SupplyProducerSnapshot(
    string ProducerId,
    SupplyProducerKind Kind,
    string ResourceType,
    int UnitsPerInterval,
    int IntervalCycles,
    int Accumulator,
    int BufferCapacity,
    int Buffered,
    int DeliveryRate,
    bool Paused,
    SupplyProducerStatus Status,
    long ProducedTotal,
    long DeliveredTotal,
    long BlockedTotal,
    long LastCommitId,
    long? LastDeliveryCycle,
    string? LastError);

public sealed record SupplyDeliveryRecord(
    long SimulationCycle,
    string ProducerId,
    string ResourceType,
    int Count,
    long CommitId,
    string IdentityRange);

public sealed record SupplyCycleSnapshot(
    long SimulationCycle,
    IReadOnlyList<SupplyProducerSnapshot> Producers,
    IReadOnlyList<SupplyDeliveryRecord> RecentDeliveries);

/// <summary>
/// Host-side upstream supply simulation. It owns no World/Core objects and
/// delivers exclusively through V3WorldSession's public Runtime commands.
/// All methods are called on the Session owner thread by V3SessionDispatcher.
/// </summary>
public sealed class ResourceSupplyEngine
{
    private sealed class Producer
    {
        public required string Id { get; init; }
        public required SupplyProducerKind Kind { get; init; }
        public required string ResourceType { get; init; }
        public required V3JarType JarType { get; init; }
        public required V3Liquid LiquidType { get; init; }
        public required int UnitsPerInterval { get; set; }
        public required int IntervalCycles { get; set; }
        public required int BufferCapacity { get; init; }
        public required int DeliveryRate { get; init; }
        public int Accumulator { get; set; }
        public bool Paused { get; set; }
        public long Sequence { get; set; }
        public Queue<long> JarBuffer { get; } = new();
        public int LiquidBuffer { get; set; }
        public long Produced { get; set; }
        public long Delivered { get; set; }
        public long Blocked { get; set; }
        public long LastCommitId { get; set; }
        public long? LastDeliveryCycle { get; set; }
        public string? LastError { get; set; }
        public int Buffered => Kind == SupplyProducerKind.Jar ? JarBuffer.Count : LiquidBuffer;
    }

    private readonly List<Producer> _producers =
    [
        new Producer
        {
            Id = "jar-circle-empty", Kind = SupplyProducerKind.Jar,
            ResourceType = "圆形空 Jar", JarType = new V3JarType("圆", V3Liquid.Empty),
            LiquidType = V3Liquid.Empty, UnitsPerInterval = 1, IntervalCycles = 3,
            BufferCapacity = 8, DeliveryRate = 1
        },
        new Producer
        {
            Id = "jar-triangle-yin", Kind = SupplyProducerKind.Jar,
            ResourceType = "三角形阴 Jar", JarType = new V3JarType("三角", V3Liquid.Yin),
            LiquidType = V3Liquid.Yin, UnitsPerInterval = 2, IntervalCycles = 4,
            BufferCapacity = 8, DeliveryRate = 1
        },
        new Producer
        {
            Id = "liquid-yin", Kind = SupplyProducerKind.Liquid,
            ResourceType = "阴液", JarType = default,
            LiquidType = V3Liquid.Yin, UnitsPerInterval = 2, IntervalCycles = 5,
            BufferCapacity = 20, DeliveryRate = 2
        }
    ];

    private readonly List<SupplyDeliveryRecord> _deliveries = [];
    public long SimulationCycle { get; private set; }

    public SupplyCycleSnapshot Snapshot() => new(
        SimulationCycle,
        Array.AsReadOnly(_producers.Select(ToSnapshot).ToArray()),
        Array.AsReadOnly(_deliveries.TakeLast(100).ToArray()));

    public SupplyCycleSnapshot AdvanceSupplyCycle(V3WorldSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        SimulationCycle++;

        foreach (var producer in _producers)
        {
            if (producer.Paused) continue;
            producer.Accumulator = checked(producer.Accumulator + producer.UnitsPerInterval);
            var theoretical = producer.Accumulator / producer.IntervalCycles;
            producer.Accumulator %= producer.IntervalCycles;

            var room = Math.Max(0, producer.BufferCapacity - producer.Buffered);
            var accepted = Math.Min(theoretical, room);
            var rejected = theoretical - accepted;
            if (producer.Kind == SupplyProducerKind.Jar)
            {
                for (var i = 0; i < accepted; i++)
                    producer.JarBuffer.Enqueue(++producer.Sequence);
            }
            else
            {
                producer.LiquidBuffer += accepted;
            }

            producer.Produced += accepted;
            producer.Blocked += rejected;
            producer.LastError = null;
            Deliver(session, producer);
        }

        return Snapshot();
    }

    public SupplyCycleSnapshot AdvanceSimulationCycle(V3WorldSession session)
    {
        var supply = AdvanceSupplyCycle(session);
        session.AdvanceTick();
        return supply;
    }

    public SupplyProducerSnapshot SetPaused(string producerId, bool paused)
    {
        var producer = Find(producerId);
        producer.Paused = paused;
        return ToSnapshot(producer);
    }

    public SupplyProducerSnapshot SetRate(string producerId, int unitsPerInterval, int intervalCycles)
    {
        if (unitsPerInterval <= 0) throw new ArgumentOutOfRangeException(nameof(unitsPerInterval));
        if (intervalCycles <= 0) throw new ArgumentOutOfRangeException(nameof(intervalCycles));
        var producer = Find(producerId);
        producer.UnitsPerInterval = unitsPerInterval;
        producer.IntervalCycles = intervalCycles;
        producer.Accumulator = Math.Min(producer.Accumulator, intervalCycles - 1);
        return ToSnapshot(producer);
    }

    private void Deliver(V3WorldSession session, Producer producer)
    {
        var count = Math.Min(producer.Buffered, producer.DeliveryRate);
        if (count <= 0) return;

        if (producer.Kind == SupplyProducerKind.Jar)
        {
            var delivered = 0;
            var firstSequence = producer.JarBuffer.Peek();
            for (var i = 0; i < count; i++)
            {
                var sequence = producer.JarBuffer.Peek();
                var identity = CreateIdentity(producer.Id, sequence);
                var result = session.AddJar(
                    V3ResourceAddress.InZone(V3Zone.Resource),
                    producer.JarType,
                    identity,
                    out _);
                if (!result.Accepted)
                {
                    producer.LastError = result.Message ?? result.ErrorCode.ToString();
                    break;
                }

                producer.JarBuffer.Dequeue();
                delivered++;
                producer.LastCommitId = session.LastCommitId;
            }

            if (delivered > 0)
            {
                producer.Delivered += delivered;
                producer.LastDeliveryCycle = SimulationCycle;
                Record(producer, delivered, producer.LastCommitId,
                    $"{firstSequence}-{firstSequence + delivered - 1}");
            }
        }
        else
        {
            var result = session.AddLiquid(
                V3ResourceAddress.InZone(V3Zone.Resource),
                producer.LiquidType,
                count);
            if (!result.Accepted)
            {
                producer.LastError = result.Message ?? result.ErrorCode.ToString();
                return;
            }

            producer.LiquidBuffer -= count;
            producer.Delivered += count;
            producer.LastCommitId = session.LastCommitId;
            producer.LastDeliveryCycle = SimulationCycle;
            Record(producer, count, producer.LastCommitId, "aggregated-batch");
        }
    }

    private void Record(Producer producer, int count, long commitId, string identityRange)
    {
        _deliveries.Add(new SupplyDeliveryRecord(
            SimulationCycle, producer.Id, producer.ResourceType, count, commitId, identityRange));
        if (_deliveries.Count > 512) _deliveries.RemoveRange(0, _deliveries.Count - 512);
    }

    private Producer Find(string id) =>
        _producers.FirstOrDefault(item => item.Id == id)
        ?? throw new ArgumentException($"未知资源生产器：{id}", nameof(id));

    private static Guid CreateIdentity(string producerId, long sequence)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{producerId}:{sequence}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static SupplyProducerSnapshot ToSnapshot(Producer producer)
    {
        var status = producer.Paused
            ? SupplyProducerStatus.Paused
            : producer.LastError is not null
                ? SupplyProducerStatus.Faulted
                : producer.Blocked > 0 && producer.Buffered >= producer.BufferCapacity
                    ? SupplyProducerStatus.Backpressured
                    : producer.Buffered > 0
                        ? SupplyProducerStatus.Buffering
                        : SupplyProducerStatus.Running;
        return new SupplyProducerSnapshot(
            producer.Id, producer.Kind, producer.ResourceType,
            producer.UnitsPerInterval, producer.IntervalCycles, producer.Accumulator,
            producer.BufferCapacity, producer.Buffered, producer.DeliveryRate,
            producer.Paused, status, producer.Produced, producer.Delivered,
            producer.Blocked, producer.LastCommitId, producer.LastDeliveryCycle,
            producer.LastError);
    }
}

public sealed record SetProducerPauseRequest(bool Paused);
public sealed record SetProducerRateRequest(int UnitsPerInterval, int IntervalCycles);

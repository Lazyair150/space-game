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
    string? Shape,
    V3Liquid Liquid,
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

public sealed record ResourceSourceLedgerEntry(
    string ResourceType,
    long InitialStock,
    long ProducerDelivered,
    long ManualInjected,
    int CurrentStock);

/// <summary>
/// Host-side upstream supply simulation. It owns no World/Core objects and
/// delivers exclusively through V3WorldSession's public Runtime commands.
/// All methods are called on the Session owner thread by V3SessionDispatcher.
/// </summary>
public sealed class ResourceSupplyEngine
{
    private readonly record struct ResourceKey(SupplyProducerKind Kind, string Shape, V3Liquid Liquid)
    {
        public string DisplayText => Kind == SupplyProducerKind.Jar
            ? JarResourceKey(Shape, Liquid)
            : LiquidResourceKey(Liquid);
    }

    private static ResourceKey JarKey(V3JarType type) =>
        new(SupplyProducerKind.Jar, type.Shape, type.Liquid);

    private static ResourceKey LiquidKey(V3Liquid type) =>
        new(SupplyProducerKind.Liquid, string.Empty, type);

    private sealed class Producer
    {
        public required string Id { get; init; }
        public required ResourceKey Key { get; set; }
        public required int UnitsPerInterval { get; set; }
        public required int IntervalCycles { get; set; }
        public required int BufferCapacity { get; set; }
        public required int DeliveryRate { get; set; }
        public int Accumulator { get; set; }
        public bool Paused { get; set; }
        public bool Backpressured { get; set; }
        public long Sequence { get; set; }
        public Queue<long> JarBuffer { get; } = new();
        public int LiquidBuffer { get; set; }
        public long Produced { get; set; }
        public long Delivered { get; set; }
        public long Blocked { get; set; }
        public long LastCommitId { get; set; }
        public long? LastDeliveryCycle { get; set; }
        public string? LastError { get; set; }
        public int Buffered => Key.Kind == SupplyProducerKind.Jar ? JarBuffer.Count : LiquidBuffer;
    }

    private readonly List<Producer> _producers;
    private readonly IReadOnlyList<V3ShapeDefinition> _shapeCatalog;
    private readonly List<SupplyDeliveryRecord> _deliveries = [];
    private readonly Dictionary<ResourceKey, long> _initialStock = new();
    private readonly Dictionary<ResourceKey, long> _producerDelivered = new();
    private readonly Dictionary<ResourceKey, long> _manualInjected = new();

    /// <summary>
    /// 本引擎实例的随机数。参与供给产物身份，使 RecreateWorld 后的新引擎
    /// （sequence 归零）不会与重建前的批次产生相同 Guid。
    /// </summary>
    private readonly Guid _engineNonce = Guid.NewGuid();

    public long SimulationCycle { get; private set; }

    /// <summary>把世界启动时资源区的 Jar 计入初始库存来源；供给引擎每个世界只调用一次。</summary>
    public void RecordInitialResourceJars(V3WorldSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var resource = snapshot.Zones.Single(zone => zone.Zone == V3Zone.Resource);
        foreach (var group in resource.Jars.GroupBy(jar => JarKey(jar.Type)))
            _initialStock[group.Key] = checked(_initialStock.GetValueOrDefault(group.Key) + group.Count());
    }

    public ResourceSupplyEngine(int initialResourceYinLiquid = 6)
        : this(null, V3Liquid.Yin, initialResourceYinLiquid)
    {
    }

    public ResourceSupplyEngine(
        IReadOnlyList<V3ShapeDefinition>? shapeCatalog,
        V3Liquid initialResourceLiquidType,
        int initialResourceLiquidCount)
    {
        if (initialResourceLiquidCount < 0)
            throw new ArgumentOutOfRangeException(nameof(initialResourceLiquidCount));
        if (initialResourceLiquidCount > 0 && initialResourceLiquidType == V3Liquid.Empty)
            throw new ArgumentException("初始散装液库存必须指定阴液或阳液。", nameof(initialResourceLiquidType));

        var shapes = shapeCatalog ??
        [
            new V3ShapeDefinition(1, "圆", "○"),
            new V3ShapeDefinition(2, "方", "□"),
            new V3ShapeDefinition(3, "长", "▱"),
            new V3ShapeDefinition(4, "三角", "△"),
        ];
        if (shapes.Count == 0)
            throw new ArgumentException("资源生产器至少需要一种可用形状。", nameof(shapeCatalog));

        _shapeCatalog = Array.AsReadOnly(shapes.ToArray());
        var emptyShape = shapes.FirstOrDefault(shape => shape.Name == "圆") ?? shapes[0];
        var yinShape = shapes.FirstOrDefault(shape => shape.Name == "三角")
            ?? shapes.Skip(1).FirstOrDefault()
            ?? emptyShape;
        _producers =
        [
            CreateJarProducer(emptyShape, V3Liquid.Empty, 1, 3, 1),
            CreateJarProducer(yinShape, V3Liquid.Yin, 2, 4, 1),
            new Producer
            {
                Id = "liquid-yin", Key = LiquidKey(V3Liquid.Yin),
                UnitsPerInterval = 2, IntervalCycles = 5,
                BufferCapacity = 20, DeliveryRate = 2
            }
        ];

        if (initialResourceLiquidCount > 0)
            _initialStock[LiquidKey(initialResourceLiquidType)] = initialResourceLiquidCount;
    }

    private static Producer CreateJarProducer(
        V3ShapeDefinition shape,
        V3Liquid liquid,
        int unitsPerInterval,
        int intervalCycles,
        int deliveryRate)
    {
        var legacyId = shape.Name == "圆" && liquid == V3Liquid.Empty
            ? "jar-circle-empty"
            : shape.Name == "三角" && liquid == V3Liquid.Yin
                ? "jar-triangle-yin"
                : $"jar-shape-{shape.Id}-{liquid.ToString().ToLowerInvariant()}";
        var type = new V3JarType(shape.Name, liquid);
        return new Producer
        {
            Id = legacyId, Key = JarKey(type),
            UnitsPerInterval = unitsPerInterval, IntervalCycles = intervalCycles,
            BufferCapacity = 8, DeliveryRate = deliveryRate
        };
    }

    public SupplyProducerSnapshot CreateJarProducer(
        string shape, V3Liquid liquid, int unitsPerInterval, int intervalCycles,
        int bufferCapacity, int deliveryRate)
    {
        if (!_shapeCatalog.Any(item => item.Name == shape))
            throw new ArgumentException($"形状未在当前世界目录中注册：{shape}", nameof(shape));
        if (liquid is not (V3Liquid.Empty or V3Liquid.Yin or V3Liquid.Yang))
            throw new ArgumentOutOfRangeException(nameof(liquid));
        ValidateProducerNumbers(unitsPerInterval, intervalCycles, bufferCapacity, deliveryRate);
        var type = new V3JarType(shape, liquid);
        return AddProducer(new Producer
        {
            Id = $"producer-{Guid.NewGuid():N}", Key = JarKey(type),
            UnitsPerInterval = unitsPerInterval, IntervalCycles = intervalCycles,
            BufferCapacity = bufferCapacity, DeliveryRate = deliveryRate
        });
    }

    public SupplyProducerSnapshot CreateLiquidProducer(
        V3Liquid liquid, int unitsPerInterval, int intervalCycles,
        int bufferCapacity, int deliveryRate)
    {
        if (liquid is not (V3Liquid.Yin or V3Liquid.Yang))
            throw new ArgumentException("散装液生产器只能生产阴液或阳液。", nameof(liquid));
        ValidateProducerNumbers(unitsPerInterval, intervalCycles, bufferCapacity, deliveryRate);
        return AddProducer(new Producer
        {
            Id = $"producer-{Guid.NewGuid():N}", Key = LiquidKey(liquid),
            UnitsPerInterval = unitsPerInterval, IntervalCycles = intervalCycles,
            BufferCapacity = bufferCapacity, DeliveryRate = deliveryRate
        });
    }

    public SupplyProducerSnapshot UpdateProducer(
        string producerId, string? shape, V3Liquid liquid,
        int unitsPerInterval, int intervalCycles, int bufferCapacity, int deliveryRate)
    {
        var producer = Find(producerId);
        ValidateProducerNumbers(unitsPerInterval, intervalCycles, bufferCapacity, deliveryRate);
        var kind = producer.Key.Kind;
        if (kind == SupplyProducerKind.Jar && liquid is not (V3Liquid.Empty or V3Liquid.Yin or V3Liquid.Yang))
            throw new ArgumentOutOfRangeException(nameof(liquid));

        var nextKey = kind == SupplyProducerKind.Jar
            ? JarKey(new V3JarType(shape ?? "", liquid))
            : LiquidKey(liquid);
        if (kind == SupplyProducerKind.Jar && !_shapeCatalog.Any(item => item.Name == nextKey.Shape))
            throw new ArgumentException($"形状未在当前世界目录中注册：{nextKey.Shape}", nameof(shape));
        if (kind == SupplyProducerKind.Liquid && liquid is not (V3Liquid.Yin or V3Liquid.Yang))
            throw new ArgumentException("散装液生产器只能生产阴液或阳液。", nameof(liquid));
        if (producer.Buffered > 0 && nextKey != producer.Key)
            throw new InvalidOperationException("生产器缓冲区仍有旧类型产物，交付或清空缓冲后才能修改产物类型。");
        if (bufferCapacity < producer.Buffered)
            throw new ArgumentException("缓冲容量不能小于当前已缓存数量。", nameof(bufferCapacity));

        producer.Accumulator = ScaleAccumulatorProgress(producer.Accumulator, producer.IntervalCycles, intervalCycles);
        producer.Key = nextKey;
        producer.UnitsPerInterval = unitsPerInterval;
        producer.IntervalCycles = intervalCycles;
        producer.BufferCapacity = bufferCapacity;
        producer.DeliveryRate = deliveryRate;
        producer.Accumulator = Math.Min(producer.Accumulator, intervalCycles - 1);
        return ToSnapshot(producer);
    }

    public void DeleteProducer(string producerId)
    {
        var producer = Find(producerId);
        if (producer.Buffered != 0)
            throw new InvalidOperationException("生产器缓冲区非空，必须先交付或等待交付完成后才能删除。");
        _producers.Remove(producer);
    }

    private SupplyProducerSnapshot AddProducer(Producer producer)
    {
        if (_producers.Any(item => item.Id == producer.Id))
            throw new InvalidOperationException("生产器 ID 冲突。");
        _producers.Add(producer);
        return ToSnapshot(producer);
    }

    private static void ValidateProducerNumbers(int units, int interval, int capacity, int delivery)
    {
        if (units <= 0) throw new ArgumentOutOfRangeException(nameof(units));
        if (interval <= 0) throw new ArgumentOutOfRangeException(nameof(interval));
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (delivery <= 0) throw new ArgumentOutOfRangeException(nameof(delivery));
    }

    public void RecordManualJarInjection(V3JarType type, int count = 1)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        var key = JarKey(type);
        _manualInjected[key] = checked(_manualInjected.GetValueOrDefault(key) + count);
    }

    public void RecordManualLiquidInjection(V3Liquid type, int count)
    {
        if (type == V3Liquid.Empty) throw new ArgumentException("散装液不能使用 Empty 类型。", nameof(type));
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        var key = LiquidKey(type);
        _manualInjected[key] = checked(_manualInjected.GetValueOrDefault(key) + count);
    }

    public IReadOnlyList<ResourceSourceLedgerEntry> GetSourceLedger(V3WorldSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var resource = snapshot.Zones.Single(zone => zone.Zone == V3Zone.Resource);
        var current = new Dictionary<ResourceKey, int>();
        foreach (var jar in resource.Jars)
        {
            var key = JarKey(jar.Type);
            current[key] = checked(current.GetValueOrDefault(key) + 1);
        }
        foreach (var liquid in resource.LiquidStocks ?? Array.Empty<V3LiquidStock>())
        {
            var key = LiquidKey(liquid.Type);
            current[key] = checked(current.GetValueOrDefault(key) + liquid.Count);
        }

        var producerDelivered = _producerDelivered;
        var keys = _initialStock.Keys
            .Concat(producerDelivered.Keys)
            .Concat(_manualInjected.Keys)
            .Concat(current.Keys)
            .Distinct()
            .OrderBy(key => key.DisplayText, StringComparer.Ordinal);

        return Array.AsReadOnly(keys.Select(key => new ResourceSourceLedgerEntry(
            key.DisplayText,
            _initialStock.GetValueOrDefault(key),
            producerDelivered.GetValueOrDefault(key),
            _manualInjected.GetValueOrDefault(key),
            current.GetValueOrDefault(key))).ToArray());
    }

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
            // Accumulator and UnitsPerInterval are each Int32, but their sum may exceed Int32.
            // Compute the cycle numerator in Int64 and keep only the normalized remainder.
            var accumulated = (long)producer.Accumulator + producer.UnitsPerInterval;
            var theoretical = accumulated / producer.IntervalCycles;
            producer.Accumulator = (int)(accumulated % producer.IntervalCycles);

            var room = Math.Max(0, producer.BufferCapacity - producer.Buffered);
            var accepted = (int)Math.Min(theoretical, room);
            var rejected = theoretical - accepted;
            producer.Backpressured = rejected > 0;
            if (producer.Key.Kind == SupplyProducerKind.Jar)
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
        producer.Accumulator = ScaleAccumulatorProgress(producer.Accumulator, producer.IntervalCycles, intervalCycles);
        producer.UnitsPerInterval = unitsPerInterval;
        producer.IntervalCycles = intervalCycles;
        return ToSnapshot(producer);
    }

    private void Deliver(V3WorldSession session, Producer producer)
    {
        var count = Math.Min(producer.Buffered, producer.DeliveryRate);
        if (count <= 0) return;

        if (producer.Key.Kind == SupplyProducerKind.Jar)
        {
            var delivered = 0;
            var firstSequence = producer.JarBuffer.Peek();
            for (var i = 0; i < count; i++)
            {
                var sequence = producer.JarBuffer.Peek();
                var identity = CreateIdentity(producer.Id, sequence, _engineNonce);
                var result = session.AddJar(
                    V3ResourceAddress.InZone(V3Zone.Resource),
                    new V3JarType(producer.Key.Shape, producer.Key.Liquid),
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
                producer.Key.Liquid,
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
        _producerDelivered[producer.Key] = checked(_producerDelivered.GetValueOrDefault(producer.Key) + count);
        _deliveries.Add(new SupplyDeliveryRecord(
            SimulationCycle, producer.Id, producer.Key.DisplayText, count, commitId, identityRange));
        if (_deliveries.Count > 512) _deliveries.RemoveRange(0, _deliveries.Count - 512);
    }

    private static int ScaleAccumulatorProgress(int accumulator, int previousInterval, int newInterval)
    {
        var scaled = (long)accumulator * newInterval / previousInterval;
        return (int)Math.Min(scaled, newInterval - 1L);
    }

    private static string JarResourceKey(string shape, V3Liquid liquid) =>
        $"Jar · {shape} / {LiquidName(liquid)}";

    private static string LiquidResourceKey(V3Liquid type) =>
        $"Liquid · {LiquidName(type)}";

    private static string LiquidName(V3Liquid type) => type switch
    {
        V3Liquid.Empty => "空",
        V3Liquid.Yin => "阴液",
        V3Liquid.Yang => "阳液",
        _ => type.ToString()
    };

    private Producer Find(string id) =>
        _producers.FirstOrDefault(item => item.Id == id)
        ?? throw new SupplyProducerNotFoundException(id);

    private static Guid CreateIdentity(string producerId, long sequence, Guid engineNonce)
    {
        // 引擎实例随机数参与哈希：同一引擎内 (producerId, sequence) 仍确定可复现，
        // 但 RecreateWorld 后的新引擎 sequence 归零，不会与重建前的批次产生相同 Guid。
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{engineNonce}:{producerId}:{sequence}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static SupplyProducerSnapshot ToSnapshot(Producer producer)
    {
        var status = producer.Paused
            ? SupplyProducerStatus.Paused
            : producer.LastError is not null
                ? SupplyProducerStatus.Faulted
                : producer.Backpressured
                    ? SupplyProducerStatus.Backpressured
                    : producer.Buffered > 0
                        ? SupplyProducerStatus.Buffering
                        : SupplyProducerStatus.Running;
        return new SupplyProducerSnapshot(
            producer.Id, producer.Key.Kind, producer.Key.DisplayText,
            producer.Key.Kind == SupplyProducerKind.Jar ? producer.Key.Shape : null,
            producer.Key.Liquid,
            producer.UnitsPerInterval, producer.IntervalCycles, producer.Accumulator,
            producer.BufferCapacity, producer.Buffered, producer.DeliveryRate,
            producer.Paused, status, producer.Produced, producer.Delivered,
            producer.Blocked, producer.LastCommitId, producer.LastDeliveryCycle,
            producer.LastError);
    }
}

public sealed record SetProducerPauseRequest(bool Paused);
public sealed record SetProducerRateRequest(int UnitsPerInterval, int IntervalCycles);
public sealed record CreateJarProducerRequest(string Shape, V3Liquid Liquid, int UnitsPerInterval, int IntervalCycles, int BufferCapacity, int DeliveryRate);
public sealed record CreateLiquidProducerRequest(V3Liquid Liquid, int UnitsPerInterval, int IntervalCycles, int BufferCapacity, int DeliveryRate);
public sealed record UpdateProducerRequest(string? Shape, V3Liquid Liquid, int UnitsPerInterval, int IntervalCycles, int BufferCapacity, int DeliveryRate);

public sealed class SupplyProducerNotFoundException(string producerId)
    : ArgumentException($"未知资源生产器：{producerId}", "producerId");

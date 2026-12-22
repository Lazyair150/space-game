using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 工作台实例：容量、类型编号集、液性集、存量液、jar 槽。
/// 它只对自己的操作负责，不知道订单、路线或其它工作台。
/// </summary>
internal sealed partial class Workbench
{
    internal Action? Changed;

    internal Zone? OwnerZone { get; set; }

    private readonly List<Jar> _jars = [];
    private readonly Dictionary<JarId, Jar> _jarsById = [];
    private readonly ReadOnlyCollection<Jar> _jarsView;
    private readonly List<JarTypeId> _mainTypeIds;
    private readonly ReadOnlyCollection<JarTypeId> _mainTypeIdsView;
    private readonly List<JarTypeId> _extraTypeIds;
    private readonly ReadOnlyCollection<JarTypeId> _extraTypeIdsView;
    private readonly HashSet<JarTypeId> _mainSet;
    private readonly HashSet<JarTypeId> _extraSet;
    private readonly IReadOnlyList<ShapeId> _legacyMainShapesView;
    private readonly IReadOnlyList<ShapeId> _legacyExtraShapesView;
    private readonly HashSet<LiquidMark> _acceptedLiquids;
    private readonly ReadOnlySet<LiquidMark> _acceptedLiquidsView;
    private LiquidMark _storedLiquidType;
    private int _storedLiquidCount;

    /// <summary>兼容旧 ShapeId 构造入口。</summary>
    public Workbench(
        int jarCapacity,
        int liquidCapacity,
        IEnumerable<ShapeId> mainShapes,
        IEnumerable<ShapeId> extraShapes,
        IEnumerable<LiquidMark> acceptedLiquids,
        LiquidMark storedLiquidType,
        int storedLiquidCount,
        WorkbenchId? identity = null)
        : this(
            jarCapacity,
            liquidCapacity,
            mainShapes?.Select(id => (JarTypeId)id) ?? throw new ArgumentNullException(nameof(mainShapes)),
            extraShapes?.Select(id => (JarTypeId)id) ?? throw new ArgumentNullException(nameof(extraShapes)),
            acceptedLiquids,
            storedLiquidType,
            storedLiquidCount,
            identity)
    {
    }

    public Workbench(
        int jarCapacity,
        int liquidCapacity,
        IEnumerable<JarTypeId> mainTypeIds,
        IEnumerable<JarTypeId> extraTypeIds,
        IEnumerable<LiquidMark> acceptedLiquids,
        LiquidMark storedLiquidType,
        int storedLiquidCount,
        WorkbenchId? identity = null)
    {
        ArgumentNullException.ThrowIfNull(mainTypeIds);
        ArgumentNullException.ThrowIfNull(extraTypeIds);
        ArgumentNullException.ThrowIfNull(acceptedLiquids);

        Id = identity ?? WorkbenchId.New();

        if (jarCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(jarCapacity));
        if (liquidCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(liquidCapacity));

        _jarsView = _jars.AsReadOnly();
        _mainTypeIds = [.. mainTypeIds];
        _mainTypeIdsView = _mainTypeIds.AsReadOnly();
        _legacyMainShapesView = Array.AsReadOnly(_mainTypeIds.Select(id => (ShapeId)id).ToArray());
        if (_mainTypeIds.Count is < 1 or > 2)
        {
            throw new ArgumentException("主类型编号必须是 1 到 2 个。", nameof(mainTypeIds));
        }

        _mainSet = new HashSet<JarTypeId>(_mainTypeIds);
        if (_mainSet.Count != _mainTypeIds.Count)
        {
            throw new ArgumentException("主类型编号不能重复。", nameof(mainTypeIds));
        }

        _extraTypeIds = [.. extraTypeIds];
        _extraTypeIdsView = _extraTypeIds.AsReadOnly();
        _legacyExtraShapesView = Array.AsReadOnly(_extraTypeIds.Select(id => (ShapeId)id).ToArray());
        _extraSet = new HashSet<JarTypeId>(_extraTypeIds);
        if (_extraSet.Count != _extraTypeIds.Count)
        {
            throw new ArgumentException("附加类型编号不能重复。", nameof(extraTypeIds));
        }

        if (_mainSet.Overlaps(_extraSet))
        {
            throw new ArgumentException("主类型编号与附加类型编号不能重叠。", nameof(extraTypeIds));
        }

        _acceptedLiquids = new HashSet<LiquidMark>(acceptedLiquids);
        if (_acceptedLiquids.Count == 0)
        {
            throw new ArgumentException("工作台至少接受一种液性。", nameof(acceptedLiquids));
        }

        if (_acceptedLiquids.Contains(LiquidMark.Empty))
        {
            throw new ArgumentException("液性集不能包含空。", nameof(acceptedLiquids));
        }

        _acceptedLiquidsView = new ReadOnlySet<LiquidMark>(_acceptedLiquids);

        if (storedLiquidType == LiquidMark.Empty)
        {
            throw new ArgumentException("工作台的存量液性必须是阴或阳。", nameof(storedLiquidType));
        }

        if (!_acceptedLiquids.Contains(storedLiquidType))
        {
            throw new ArgumentException("存量液性必须在液性集内。", nameof(storedLiquidType));
        }

        if (storedLiquidCount < 0 || storedLiquidCount > liquidCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(storedLiquidCount));
        }

        JarCapacity = jarCapacity;
        LiquidCapacity = liquidCapacity;
        _storedLiquidType = storedLiquidType;
        _storedLiquidCount = storedLiquidCount;
        OperationQueue = new WorkbenchOperationQueue(this);
    }

    /// <summary>工作台实例的稳定身份；构造后不可变，装配/卸载与槽位变化都不影响它。</summary>
    public WorkbenchId Id { get; }

    public int JarCapacity { get; }

    public int LiquidCapacity { get; }

    /// <summary>该工作台的原子操作队列；严格 FIFO，入队不占用工作台。</summary>
    public WorkbenchOperationQueue OperationQueue { get; }

    public IReadOnlyList<Jar> Jars => _jarsView;

    /// <summary>正式的类型编号配置；新增领域逻辑应优先使用此视图。</summary>
    public IReadOnlyList<JarTypeId> MainTypeIds => _mainTypeIdsView;

    /// <summary>正式的附加类型编号配置；新增领域逻辑应优先使用此视图。</summary>
    public IReadOnlyList<JarTypeId> ExtraTypeIds => _extraTypeIdsView;

    /// <summary>兼容旧 API；新代码应使用 MainTypeIds。</summary>
    public IReadOnlyList<ShapeId> MainShapes => _legacyMainShapesView;

    /// <summary>兼容旧 API；新代码应使用 ExtraTypeIds。</summary>
    public IReadOnlyList<ShapeId> ExtraShapes => _legacyExtraShapesView;

    public IReadOnlySet<LiquidMark> AcceptedLiquids => _acceptedLiquidsView;

    public LiquidMark StoredLiquidType => _storedLiquidType;

    public int StoredLiquidCount => _storedLiquidCount;

    internal void AddJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (_jars.Count >= JarCapacity)
        {
            throw new InvalidOperationException("工作台 jar 槽已满。");
        }

        _jars.Add(jar);
        _jarsById[jar.Id] = jar;
    }

    internal bool RemoveJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!_jars.Remove(jar))
            return false;
        if (_jarsById.TryGetValue(jar.Id, out var mapped) && ReferenceEquals(mapped, jar))
            _jarsById.Remove(jar.Id);
        return true;
    }

    internal int RemoveJars(IReadOnlySet<Jar> jars)
    {
        ArgumentNullException.ThrowIfNull(jars);
        var removed = 0;
        for (var index = _jars.Count - 1; index >= 0; index--)
        {
            var jar = _jars[index];
            if (!jars.Contains(jar)) continue;
            _jars.RemoveAt(index);
            if (_jarsById.TryGetValue(jar.Id, out var mapped) && ReferenceEquals(mapped, jar))
                _jarsById.Remove(jar.Id);
            removed++;
        }

        return removed;
    }

    internal bool TryGetJar(JarId id, [NotNullWhen(true)] out Jar? jar) =>
        _jarsById.TryGetValue(id, out jar);

    public bool Contains(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return _jars.Contains(jar);
    }

    /// <summary>返回该 jar 当前可用的操作，顺序确定：倒入、倒出、改形目标。</summary>
    public IReadOnlyList<WorkbenchOperation> EnabledOps(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!_jars.Contains(jar))
        {
            return Array.Empty<WorkbenchOperation>();
        }

        var ops = new List<WorkbenchOperation>();

        if (IsMainTypeId(jar.Type.TypeId) && jar.Type.IsEmpty && _storedLiquidCount > 0)
        {
            ops.Add(WorkbenchOperation.Fill());
        }

        if (jar.Type.HasLiquid && jar.Type.Liquid == _storedLiquidType && _storedLiquidCount < LiquidCapacity)
        {
            ops.Add(WorkbenchOperation.Drain());
        }

        if (CanReshape(jar, out var targets))
        {
            foreach (var target in targets)
            {
                ops.Add(WorkbenchOperation.Reshape(target));
            }
        }

        return ops;
    }

    internal int RequiredLiquidFor(Jar jar, WorkbenchOperation operation) => operation.Kind switch
    {
        WorkbenchOperationKind.Fill => 1,
        WorkbenchOperationKind.Reshape when jar.Type.IsEmpty => 1,
        _ => 0,
    };

    internal bool TryApply(Jar jar, WorkbenchOperation operation, out string? error, bool notify = true)
    {
        ArgumentNullException.ThrowIfNull(jar);

        if (!EnabledOps(jar).Contains(operation))
        {
            error = $"操作 {operation} 对 {jar.Type} 不可用。";
            return false;
        }

        switch (operation.Kind)
        {
            case WorkbenchOperationKind.Fill:
                jar.Type = jar.Type with { Liquid = _storedLiquidType };
                _storedLiquidCount--;
                if (notify) Changed?.Invoke();
                error = null;
                return true;

            case WorkbenchOperationKind.Drain:
                jar.Type = jar.Type with { Liquid = LiquidMark.Empty };
                _storedLiquidCount++;
                if (notify) Changed?.Invoke();
                error = null;
                return true;

            case WorkbenchOperationKind.Reshape:
                if (operation.TargetTypeId is not { } target)
                {
                    error = "改形缺少目标类型编号。";
                    return false;
                }

                if (jar.Type.IsEmpty)
                {
                    _storedLiquidCount--;
                }

                jar.Type = new JarType(target, LiquidMark.Empty);
                if (notify) Changed?.Invoke();
                error = null;
                return true;

            default:
                error = $"未知操作 {operation.Kind}。";
                return false;
        }
    }

    /// <summary>纯判定：能否加入指定液性与数量的散装液。</summary>
    internal bool CanAcceptLiquid(LiquidMark type, int count) =>
        type != LiquidMark.Empty &&
        count > 0 &&
        _acceptedLiquids.Contains(type) &&
        _storedLiquidType == type &&
        _storedLiquidCount + count <= LiquidCapacity;

    internal bool TryAddLiquid(LiquidMark type, int count, bool notify = true)
    {
        if (type == LiquidMark.Empty || count <= 0) return false;
        if (!_acceptedLiquids.Contains(type)) return false;
        if (_storedLiquidType != type) return false;
        if (_storedLiquidCount + count > LiquidCapacity) return false;

        _storedLiquidCount += count;
        if (notify) Changed?.Invoke();
        return true;
    }

    internal int RemoveLiquid(int count, bool notify = true)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > _storedLiquidCount) throw new InvalidOperationException("存量液不足。");
        _storedLiquidCount -= count;
        if (count > 0 && notify) Changed?.Invoke();
        return count;
    }

    /// <summary>
    /// 纯判定：该工作台能否用**一次**操作把 <paramref name="source"/> 变成 <paramref name="target"/>。
    /// 液体代价只表示这次操作消耗的液体数量；液体从存量/助手罐/上游散装液来，由求解器负责。
    /// </summary>
    public bool CanProduce(JarType target, JarType source, out int liquidCost)
    {
        liquidCost = 0;

        if (target.Liquid != LiquidMark.Empty)
        {
            // 倒入：目标必须是主形，且目标液性 = 存量当前类型；源是同形空罐。
            if (!IsMainTypeId(target.TypeId)) return false;
            if (target.Liquid != _storedLiquidType) return false;
            if (source != new JarType(target.TypeId, LiquidMark.Empty)) return false;
            liquidCost = 1;
            return true;
        }

        // 改形：源液体为空（耗存量液）或 = 存量当前类型（耗自身液）；结果一律为空。
        if (source.Liquid != LiquidMark.Empty && source.Liquid != _storedLiquidType) return false;
        liquidCost = source.Liquid == LiquidMark.Empty ? 1 : 0;

        if (IsMainTypeId(source.TypeId))
        {
            if (target.TypeId.Equals(source.TypeId)) return false;
            return IsMainTypeId(target.TypeId) || _extraSet.Contains(target.TypeId);
        }

        return IsMainTypeId(target.TypeId);
    }

    private bool IsMainTypeId(JarTypeId typeId) => _mainSet.Contains(typeId);

    private bool CanReshape(Jar jar, out IReadOnlyList<JarTypeId> targets)
    {
        targets = Array.Empty<JarTypeId>();

        if (jar.Type.IsEmpty)
        {
            if (_storedLiquidCount == 0) return false;
        }
        else if (jar.Type.Liquid != _storedLiquidType)
        {
            return false;
        }

        var allowed = new List<JarTypeId>();
        if (IsMainTypeId(jar.Type.TypeId))
        {
            allowed.AddRange(_extraTypeIds);
            foreach (var main in _mainTypeIds)
            {
                if (!main.Equals(jar.Type.TypeId))
                {
                    allowed.Add(main);
                }
            }
        }
        else
        {
            allowed.AddRange(_mainTypeIds);
        }

        targets = allowed;
        return allowed.Count > 0;
    }

    // ---- R1：预留账本跟随资源持有者（P1b） ----

    private readonly Dictionary<int, int> _liquidReservations = [];

    /// <summary>本工作台已被执行预留、其它执行不可用的散装液数量。</summary>
    public int ReservedLiquidCount => _liquidReservations.Values.Sum();

    /// <summary>本工作台当前未被预留的散装液数量。</summary>
    public int AvailableLiquidCount => Math.Max(0, StoredLiquidCount - ReservedLiquidCount);

    internal int ReservedLiquidCountFor(int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        return _liquidReservations.GetValueOrDefault(executionId);
    }

    internal IReadOnlyDictionary<int, int> LiquidReservationSnapshot() =>
        new Dictionary<int, int>(_liquidReservations);

    internal int ReleaseAllLiquidReservations(int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        return _liquidReservations.Remove(executionId, out var released) ? released : 0;
    }

    internal bool TryReserveLiquid(LiquidMark type, int count, int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (type == LiquidMark.Empty || count <= 0) return false;
        if (StoredLiquidCount == 0 || StoredLiquidType != type) return false;
        if (AvailableLiquidCount < count) return false;
        _liquidReservations[executionId] = _liquidReservations.GetValueOrDefault(executionId) + count;
        return true;
    }

    internal void ConsumeReservedLiquid(int executionId, int count)
    {
        if (count <= 0) return;
        var owned = _liquidReservations.GetValueOrDefault(executionId);
        var remaining = owned - count;
        if (remaining <= 0) _liquidReservations.Remove(executionId);
        else _liquidReservations[executionId] = remaining;
    }

    internal void AddReservedLiquid(int executionId, int count)
    {
        _liquidReservations[executionId] = _liquidReservations.GetValueOrDefault(executionId) + count;
    }
}

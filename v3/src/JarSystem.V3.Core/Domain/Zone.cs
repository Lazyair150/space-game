using System.Collections.ObjectModel;

namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 世界中的一个区。工作台区把 jar 槽与液体存量委托给工作台；普通区自己持有。
/// 区自己回答“还能不能接受一只 jar / 一份散装液”，并负责把一只 jar 或一份液体
/// 单件转移到另一个区；一次调用是一个原子操作。
/// </summary>
public sealed class Zone
{
    internal Action? Changed;

    private readonly List<Jar> _jars = [];
    private readonly ReadOnlyCollection<Jar> _jarsView;
    private LiquidMark _storedLiquidType = LiquidMark.Empty;
    private int _storedLiquidCount;
    private readonly Dictionary<int, int> _liquidReservations = [];
    private readonly int _jarCapacity;
    private readonly int _liquidCapacity;
    private readonly HashSet<LiquidMark> _acceptedLiquids;
    private readonly ReadOnlySet<LiquidMark> _acceptedLiquidsView;

    /// <summary>直接发布一次变化；只供没有提交上下文的入口使用。</summary>
    internal void NotifyChanged() => Changed?.Invoke();

    /// <summary>在提交上下文内登记变更；没有上下文时立即发布。</summary>
    private void Publish(WorldTransitionScope? scope)
    {
        if (scope is null)
        {
            NotifyChanged();
            return;
        }

        scope.MarkChanged(this);
    }

    public Zone(
        string name,
        Workbench? workbench = null,
        int jarCapacity = int.MaxValue,
        int liquidCapacity = int.MaxValue,
        IEnumerable<LiquidMark>? acceptedLiquids = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("区名不能为空。", nameof(name));
        }

        if (jarCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(jarCapacity));
        if (liquidCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(liquidCapacity));

        Name = name;
        _jarsView = _jars.AsReadOnly();
        Workbench = workbench;
        if (workbench is not null)
        {
            // 工作台是区的内部槽；预留账本与工作台操作由所属 Zone 统一提交。
            if (workbench.OwnerZone is not null)
                throw new InvalidOperationException("一个工作台不能同时属于多个 Zone。");
            workbench.OwnerZone = this;
            workbench.Changed = () => Changed?.Invoke();
        }

        _jarCapacity = jarCapacity;
        _liquidCapacity = liquidCapacity;
        _acceptedLiquids = new HashSet<LiquidMark>(
            acceptedLiquids ?? new[] { LiquidMark.Yin, LiquidMark.Yang });
        if (_acceptedLiquids.Contains(LiquidMark.Empty))
        {
            throw new ArgumentException("接受液性不能包含空。", nameof(acceptedLiquids));
        }

        _acceptedLiquidsView = new ReadOnlySet<LiquidMark>(_acceptedLiquids);
    }

    public string Name { get; }

    public Workbench? Workbench { get; }

    public IReadOnlyList<Jar> Jars => Workbench?.Jars ?? _jarsView;

    public int JarCapacity => Workbench?.JarCapacity ?? _jarCapacity;

    public int LiquidCapacity => Workbench?.LiquidCapacity ?? _liquidCapacity;

    public IReadOnlySet<LiquidMark> AcceptedLiquids =>
        Workbench?.AcceptedLiquids ?? _acceptedLiquidsView;

    public LiquidMark StoredLiquidType => Workbench?.StoredLiquidType ?? _storedLiquidType;

    public int StoredLiquidCount => Workbench?.StoredLiquidCount ?? _storedLiquidCount;

    /// <summary>已被执行实例预留、其它执行不可用的散装液数量。</summary>
    public int ReservedLiquidCount => _liquidReservations.Values.Sum();

    /// <summary>读取指定执行实例在本区持有的预留数量；Zone 是预留数量的唯一权威账本。</summary>
    internal int ReservedLiquidCountFor(int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        return _liquidReservations.GetValueOrDefault(executionId);
    }

    /// <summary>返回预留归属的只读快照，供世界不变式检查使用。</summary>
    internal IReadOnlyDictionary<int, int> LiquidReservationSnapshot() =>
        new Dictionary<int, int>(_liquidReservations);

    /// <summary>释放指定执行实例在本区的全部预留；终态清理不依赖执行器镜像数量。</summary>
    internal int ReleaseAllLiquidReservations(int executionId, WorldTransitionScope? scope = null)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (!_liquidReservations.Remove(executionId, out var released)) return 0;
        Publish(scope);
        return released;
    }

    /// <summary>当前可供新执行预留/阀门移动的散装液数量。</summary>
    public int AvailableLiquidCount => Math.Max(0, StoredLiquidCount - ReservedLiquidCount);

    /// <summary>预留散装液；只检查剩余可用量，不移动液体。</summary>
    internal bool TryReserveLiquid(
        LiquidMark type,
        int count,
        int executionId,
        WorldTransitionScope? scope = null)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (type == LiquidMark.Empty || count <= 0) return false;
        if (StoredLiquidCount == 0 || StoredLiquidType != type) return false;
        if (AvailableLiquidCount < count) return false;

        _liquidReservations[executionId] = _liquidReservations.GetValueOrDefault(executionId) + count;
        Publish(scope);
        return true;
    }

    /// <summary>释放指定执行实例自己的预留；不会触碰其它执行的资源份额。</summary>
    internal int ReleaseLiquid(int executionId, int count, WorldTransitionScope? scope = null)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));

        var reserved = _liquidReservations.GetValueOrDefault(executionId);
        var released = Math.Min(count, reserved);
        if (released == 0) return 0;

        if (released == reserved) _liquidReservations.Remove(executionId);
        else _liquidReservations[executionId] = reserved - released;
        Publish(scope);
        return released;
    }

    /// <summary>
    /// 在同一个基本转移中复核执行归属、执行工作台操作并消费该执行自己的液体预留。
    /// 失败不改变 Jar、总量或任何执行的预留；成功只发布一次 Changed。
    /// </summary>
    internal WorkbenchHeadResult TryApplyWorkbenchOperation(
        WorkbenchQueueEntry entry,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (Workbench is null)
            return WorkbenchHeadResult.Rejected(entry, $"区 {Name} 没有工作台。");
        if (entry.Jar.ExecutionId != entry.ExecutionId)
            return WorkbenchHeadResult.Rejected(entry, $"jar {entry.Jar.Type} 不属执行 #{entry.ExecutionId}。");
        if (!Workbench.Contains(entry.Jar))
            return WorkbenchHeadResult.Rejected(entry, $"jar {entry.Jar.Type} 不在工作台。");

        var required = Workbench.RequiredLiquidFor(entry.Jar, entry.Operation);
        var ownedReservation = _liquidReservations.GetValueOrDefault(entry.ExecutionId);
        var reservedConsumed = Math.Min(required, ownedReservation);
        var unreservedRequired = required - reservedConsumed;
        if (AvailableLiquidCount < unreservedRequired)
            return WorkbenchHeadResult.Rejected(entry,
                $"液体可用量不足：需要 {required}，执行自有预留 {reservedConsumed}，未预留可用量 {AvailableLiquidCount}。");

        var before = entry.Jar.Type;
        if (!Workbench.TryApply(entry.Jar, entry.Operation, out var error, notify: false))
            return WorkbenchHeadResult.Rejected(entry, error ?? "工作台操作失败。");

        if (reservedConsumed > 0)
        {
            var remaining = ownedReservation - reservedConsumed;
            if (remaining == 0) _liquidReservations.Remove(entry.ExecutionId);
            else _liquidReservations[entry.ExecutionId] = remaining;
        }

        Publish(scope);
        return WorkbenchHeadResult.Applied(entry, before, entry.Jar.Type, reservedConsumed);
    }

    internal void AddJar(Jar jar, WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        AddJarCore(jar);
        Publish(scope);
    }

    private void AddJarCore(Jar jar)
    {
        if (Workbench is not null) Workbench.AddJar(jar);
        else _jars.Add(jar);
    }

    private bool RemoveJarCore(Jar jar) =>
        Workbench is not null ? Workbench.RemoveJar(jar) : _jars.Remove(jar);

    /// <summary>目标区是否还能接受这一只 jar（容量；不判断占用）。</summary>
    public bool CanAcceptJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return !Jars.Contains(jar) && Jars.Count < JarCapacity;
    }

    /// <summary>接受一只 jar；不接受返回 false。</summary>
    internal bool TryAcceptJar(Jar jar, WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!CanAcceptJar(jar))
        {
            return false;
        }

        AddJar(jar, scope);
        return true;
    }

    /// <summary>目标区是否还能接受一份该液性的散装液。</summary>
    public bool CanAcceptLiquid(LiquidMark type)
    {
        if (type == LiquidMark.Empty || !AcceptedLiquids.Contains(type))
        {
            return false;
        }

        if (StoredLiquidCount >= LiquidCapacity)
        {
            return false;
        }

        // 工作台区即使存量为 0 也保留声明的液性，作为接受基准；
        // 普通区在 0 时可以换成被接受的另一种液性。
        return Workbench is not null
            ? StoredLiquidType == type
            : StoredLiquidCount == 0 || StoredLiquidType == type;
    }

    /// <summary>接受一份散装液；不接受返回 false。</summary>
    internal bool TryAcceptLiquid(LiquidMark type, int count = 1, WorldTransitionScope? scope = null)
    {
        if (count <= 0 || !CanAcceptLiquid(type))
        {
            return false;
        }

        return TryAddLiquid(type, count, scope);
    }

    /// <summary>把一只 jar 单件转移到目标区；目标不接受返回 false，源区不变。</summary>
    internal bool TryTransferJarTo(
        Zone target,
        Jar jar,
        int? executionId = null,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);
        if (!Jars.Contains(jar))
        {
            return false;
        }

        if (jar.ExecutionId is not null && jar.ExecutionId != executionId)
        {
            throw new InvalidOperationException($"jar {jar.ExecutionId} 正被占用，只有属主事务可以移动它。");
        }

        if (!target.CanAcceptJar(jar))
        {
            return false;
        }

        // 两侧先静默提交，最后才通知观察者，避免回调读到半转移状态。
        target.AddJarCore(jar);
        if (!RemoveJarCore(jar))
        {
            target.RemoveJarCore(jar);
            return false;
        }

        Publish(scope);
        target.Publish(scope);
        return true;
    }

    /// <summary>把一份散装液单件转移到目标区；目标不接受返回 false，源区不变。</summary>
    internal bool TryTransferLiquidTo(
        Zone target,
        LiquidMark type,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(this, target) ||
            type == LiquidMark.Empty || StoredLiquidCount == 0 || StoredLiquidType != type)
        {
            return false;
        }

        if (AvailableLiquidCount < 1 || !target.CanAcceptLiquid(type))
        {
            return false;
        }

        // 两侧先静默提交，最后才通知观察者，避免回调读到半转移状态。
        if (!target.TryAddLiquidCore(type, 1))
        {
            return false;
        }

        if (RemoveLiquidCore(1) != 1)
        {
            target.RemoveLiquidCore(1);
            return false;
        }

        Publish(scope);
        target.Publish(scope);
        return true;
    }

    internal bool TryTransferReservedLiquidTo(
        Zone target,
        LiquidMark type,
        int executionId,
        out bool sourceReservationConsumed,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        sourceReservationConsumed = false;

        if (ReferenceEquals(this, target) ||
            type == LiquidMark.Empty ||
            StoredLiquidCount == 0 ||
            StoredLiquidType != type ||
            !target.CanAcceptLiquid(type))
        {
            return false;
        }

        var ownedReservation = _liquidReservations.GetValueOrDefault(executionId);
        sourceReservationConsumed = ownedReservation > 0;
        if (!sourceReservationConsumed && AvailableLiquidCount < 1)
        {
            return false;
        }

        // 两侧容量/液性和源资源均已预检；静默修改后统一发布两个 Zone 的 Changed。
        if (RemoveLiquidCore(1) != 1)
        {
            return false;
        }

        if (!target.TryAddLiquidCore(type, 1))
        {
            TryAddLiquidCore(type, 1);
            return false;
        }

        if (sourceReservationConsumed)
        {
            if (ownedReservation == 1) _liquidReservations.Remove(executionId);
            else _liquidReservations[executionId] = ownedReservation - 1;
        }

        target._liquidReservations[executionId] =
            target._liquidReservations.GetValueOrDefault(executionId) + 1;

        Publish(scope);
        target.Publish(scope);
        return true;
    }

    private bool TryAddLiquidCore(LiquidMark type, int count)
    {
        if (Workbench is not null)
            return Workbench.TryAddLiquid(type, count, notify: false);

        if (type == LiquidMark.Empty || count <= 0 ||
            (_storedLiquidCount > 0 && _storedLiquidType != type))
            return false;

        if (_storedLiquidCount == 0) _storedLiquidType = type;
        _storedLiquidCount += count;
        return true;
    }

    private int RemoveLiquidCore(int count)
    {
        if (Workbench is not null)
            return Workbench.RemoveLiquid(count, notify: false);

        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > _storedLiquidCount) return 0;
        _storedLiquidCount -= count;
        return count;
    }

    internal bool RemoveJar(Jar jar, int? executionId = null, WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (jar.ExecutionId is not null && jar.ExecutionId != executionId)
        {
            throw new InvalidOperationException($"jar {jar.ExecutionId} 正被占用，只有属主事务可以移动它。");
        }

        var removed = RemoveJarCore(jar);
        if (removed) Publish(scope);
        return removed;
    }
    /// <summary>批量交付：全部 Jar 归属验证通过后一次性移除并解除占用。</summary>
    internal bool TryDeliverJars(
        IReadOnlyList<Jar> jars,
        int executionId,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jars);
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (jars.Count == 0) return true;

        var unique = new HashSet<Jar>(ReferenceEqualityComparer.Instance);
        foreach (var jar in jars)
        {
            if (jar is null ||
                !unique.Add(jar) ||
                jar.ExecutionId != executionId ||
                Jars.Count(existing => ReferenceEquals(existing, jar)) != 1)
            {
                return false;
            }
        }

        var removed = Workbench is not null
            ? Workbench.RemoveJars(unique)
            : _jars.RemoveAll(unique.Contains);
        if (removed != jars.Count)
            throw new InvalidOperationException("交付批次在预检后发生变化，无法完成一致提交。");

        foreach (var jar in jars)
        {
            jar.ExecutionId = null;
        }

        Publish(scope);
        return true;
    }


    internal bool TryAddLiquid(LiquidMark type, int count, WorldTransitionScope? scope = null)
    {
        if (Workbench is not null)
        {
            var added = Workbench.TryAddLiquid(type, count, notify: false);
            if (added) Publish(scope);
            return added;
        }

        if (type == LiquidMark.Empty || count <= 0) return false;
        if (_storedLiquidCount > 0 && _storedLiquidType != type) return false;
        if (_storedLiquidCount == 0) _storedLiquidType = type;

        _storedLiquidCount += count;
        Publish(scope);
        return true;
    }

    internal int RemoveLiquid(int count, WorldTransitionScope? scope = null)
    {
        if (Workbench is not null)
        {
            var removed = Workbench.RemoveLiquid(count, notify: false);
            if (removed > 0) Publish(scope);
            return removed;
        }

        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > _storedLiquidCount) throw new InvalidOperationException("存量液不足。");
        _storedLiquidCount -= count;
        if (count > 0) Publish(scope);
        return count;
    }
}

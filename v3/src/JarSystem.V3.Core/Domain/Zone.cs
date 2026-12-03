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
    private LiquidMark _storedLiquidType = LiquidMark.Empty;
    private int _storedLiquidCount;
    private int _reservedLiquidCount;
    private readonly int _jarCapacity;
    private readonly int _liquidCapacity;
    private readonly HashSet<LiquidMark> _acceptedLiquids;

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
        Workbench = workbench;
        if (workbench is not null)
        {
            // 工作台是区的内部槽，工作台上的操作同样改变区状态。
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
    }

    public string Name { get; }

    public Workbench? Workbench { get; }

    public IReadOnlyList<Jar> Jars => Workbench?.Jars ?? _jars;

    public int JarCapacity => Workbench?.JarCapacity ?? _jarCapacity;

    public int LiquidCapacity => Workbench?.LiquidCapacity ?? _liquidCapacity;

    public IReadOnlySet<LiquidMark> AcceptedLiquids =>
        Workbench?.AcceptedLiquids ?? _acceptedLiquids;

    public LiquidMark StoredLiquidType => Workbench?.StoredLiquidType ?? _storedLiquidType;

    public int StoredLiquidCount => Workbench?.StoredLiquidCount ?? _storedLiquidCount;

    /// <summary>已被执行实例预留、其它执行不可用的散装液数量。</summary>
    public int ReservedLiquidCount => _reservedLiquidCount;

    /// <summary>当前可供新执行预留/阀门移动的散装液数量。</summary>
    public int AvailableLiquidCount => Math.Max(0, StoredLiquidCount - _reservedLiquidCount);

    /// <summary>预留散装液；只检查剩余可用量，不移动液体。</summary>
    internal bool TryReserveLiquid(LiquidMark type, int count)
    {
        if (type == LiquidMark.Empty || count <= 0) return count == 0;
        if (StoredLiquidCount == 0 || StoredLiquidType != type) return false;
        if (AvailableLiquidCount < count) return false;

        _reservedLiquidCount += count;
        Changed?.Invoke();
        return true;
    }

    /// <summary>释放预留；不会超过已预留量。</summary>
    internal int ReleaseLiquid(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        var released = Math.Min(count, _reservedLiquidCount);
        _reservedLiquidCount -= released;
        if (released > 0) Changed?.Invoke();
        return released;
    }

    internal void AddJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (Workbench is not null)
        {
            Workbench.AddJar(jar);
            Changed?.Invoke();
            return;
        }

        _jars.Add(jar);
        Changed?.Invoke();
    }

    /// <summary>目标区是否还能接受这一只 jar（容量；不判断占用）。</summary>
    public bool CanAcceptJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return !Jars.Contains(jar) && Jars.Count < JarCapacity;
    }

    /// <summary>接受一只 jar；不接受返回 false。</summary>
    internal bool TryAcceptJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!CanAcceptJar(jar))
        {
            return false;
        }

        AddJar(jar);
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
    internal bool TryAcceptLiquid(LiquidMark type, int count = 1)
    {
        if (count <= 0 || !CanAcceptLiquid(type))
        {
            return false;
        }

        return TryAddLiquid(type, count);
    }

    /// <summary>把一只 jar 单件转移到目标区；目标不接受返回 false，源区不变。</summary>
    internal bool TryTransferJarTo(Zone target, Jar jar, int? executionId = null)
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

        RemoveJar(jar, executionId);
        target.AddJar(jar);
        return true;
    }

    /// <summary>把一份散装液单件转移到目标区；目标不接受返回 false，源区不变。</summary>
    internal bool TryTransferLiquidTo(Zone target, LiquidMark type)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (type == LiquidMark.Empty || StoredLiquidCount == 0 || StoredLiquidType != type)
        {
            return false;
        }

        if (AvailableLiquidCount < 1 || !target.CanAcceptLiquid(type))
        {
            return false;
        }

        RemoveLiquid(1);
        return target.TryAcceptLiquid(type, 1);
    }

    internal bool RemoveJar(Jar jar, int? executionId = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (jar.ExecutionId is not null && jar.ExecutionId != executionId)
        {
            throw new InvalidOperationException($"jar {jar.ExecutionId} 正被占用，只有属主事务可以移动它。");
        }

        var removed = Workbench is not null ? Workbench.RemoveJar(jar) : _jars.Remove(jar);
        if (removed) Changed?.Invoke();
        return removed;
    }

    internal bool TryAddLiquid(LiquidMark type, int count)
    {
        if (Workbench is not null)
        {
            var added = Workbench.TryAddLiquid(type, count);
            if (added) Changed?.Invoke();
            return added;
        }

        if (type == LiquidMark.Empty || count <= 0) return false;
        if (_storedLiquidCount > 0 && _storedLiquidType != type) return false;
        if (_storedLiquidCount == 0) _storedLiquidType = type;

        _storedLiquidCount += count;
        Changed?.Invoke();
        return true;
    }

    internal int RemoveLiquid(int count)
    {
        if (Workbench is not null)
        {
            var removed = Workbench.RemoveLiquid(count);
            if (removed > 0) Changed?.Invoke();
            return removed;
        }

        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > _storedLiquidCount) throw new InvalidOperationException("存量液不足。");
        _storedLiquidCount -= count;
        if (count > 0) Changed?.Invoke();
        return count;
    }
}

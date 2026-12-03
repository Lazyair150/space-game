namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 世界机制：资源区、主工作台区、从工作台区、订单区。它只搭结构、持有区/资源；
/// 不持有求解器/执行器/监视器，不硬编码求解/执行/监视。见 09-求解器与执行器。
/// 区之间没有阀门对象：路线只是订单领域使用的区序列，转移由区自己完成。
/// </summary>
public sealed class World
{
    private int _executionCounter;
    private int _changeCounter;
    private readonly Dictionary<Zone, int> _zoneVersions = [];
    private readonly Zone[] _routeA;
    private readonly Zone[] _routeB;
    private readonly IReadOnlyList<Zone> _routeAView;
    private readonly IReadOnlyList<Zone> _routeBView;

    public World(Workbench main, Workbench secondary)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(secondary);

        Resource = new Zone("资源区");
        Main = new Zone("主工作台区", main);
        Secondary = new Zone("从工作台区", secondary);
        Order = new Zone("订单区", acceptedLiquids: Array.Empty<LiquidMark>());

        _routeA = [Resource, Main, Order];
        _routeB = [Resource, Main, Secondary, Order];
        _routeAView = Array.AsReadOnly(_routeA);
        _routeBView = Array.AsReadOnly(_routeB);

        Wire(Resource);
        Wire(Main);
        Wire(Secondary);
        Wire(Order);
    }

    public Zone Resource { get; }

    public Zone Main { get; }

    public Zone Secondary { get; }

    public Zone Order { get; }

    /// <summary>
    /// 运行时状态命令入口。外部调用方不得直接修改 Zone/Workbench 的内部集合。
    /// 初始化场景与运行时操作共用此边界，以确保初始状态同样满足世界不变量。
    /// </summary>
    public bool TryAddJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        if (!Owns(zone) || jar.ExecutionId is not null ||
            new[] { Resource, Main, Secondary, Order }.Any(candidate => candidate.Jars.Contains(jar)) ||
            !zone.CanAcceptJar(jar))
        {
            return false;
        }

        zone.AddJar(jar);
        return true;
    }

    public bool TryRemoveJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        return Owns(zone) && jar.ExecutionId is null && zone.RemoveJar(jar);
    }

    public bool TryAddLiquid(Zone zone, LiquidMark type, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!Owns(zone) || count <= 0 || type == LiquidMark.Empty ||
            !zone.AcceptedLiquids.Contains(type) ||
            count > zone.LiquidCapacity - zone.StoredLiquidCount ||
            !zone.CanAcceptLiquid(type))
        {
            return false;
        }

        return zone.TryAddLiquid(type, count);
    }

    public bool TryRemoveLiquid(Zone zone, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!Owns(zone) || count <= 0 || count > zone.AvailableLiquidCount)
        {
            return false;
        }

        return zone.RemoveLiquid(count) == count;
    }

    public bool TryTransferJar(Zone source, Zone target, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);
        return Owns(source) && Owns(target) && jar.ExecutionId is null &&
            source.TryTransferJarTo(target, jar);
    }

    public bool TryTransferLiquid(Zone source, Zone target, LiquidMark type)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return Owns(source) && Owns(target) && source.TryTransferLiquidTo(target, type);
    }

    private bool Owns(Zone zone) =>
        ReferenceEquals(zone, Resource) || ReferenceEquals(zone, Main) ||
        ReferenceEquals(zone, Secondary) || ReferenceEquals(zone, Order);

    /// <summary>A 路线：资源区 → 主工作台区 → 订单区。</summary>
    public IReadOnlyList<Zone> RouteA => _routeAView;

    /// <summary>B 路线：资源区 → 主工作台区 → 从工作台区 → 订单区。</summary>
    public IReadOnlyList<Zone> RouteB => _routeBView;

    /// <summary>
    /// 订单实现路径：按先后经过的区。A 经主工作台区直接到订单区；
    /// B 经主工作台区、从工作台区再到订单区。路径属于订单领域，不是世界对象。
    /// </summary>
    public IReadOnlyList<Zone> RouteFor(OrderType type) => type switch
    {
        OrderType.A => _routeAView,
        OrderType.B => _routeBView,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// 全局世界版本：只读派生值，不是世界状态的一部分。
    /// 由各区的 Changed 回调递增；Execution 直接改 jar.ExecutionId 时显式调用 Touch。
    /// </summary>
    public int Version => _changeCounter;

    /// <summary>某个区自己的版本；只有该区状态变化时才递增。</summary>
    public int ZoneVersion(Zone zone) => _zoneVersions.GetValueOrDefault(zone);

    /// <summary>
    /// 订单路径版本：只覆盖该订单会经过的区（A：资源/主；B：资源/主/从）。
    /// 监视器按它缓存，路径外的区变化不会让这张订单重解。
    /// </summary>
    public int RouteVersion(OrderType type)
    {
        var hash = new HashCode();
        foreach (var zone in RouteFor(type))
        {
            hash.Add(ZoneVersion(zone));
        }

        return hash.ToHashCode();
    }

    /// <summary>执行直接改 jar 占用/释放时，通知相应区版本变化。</summary>
    internal void Touch(Zone zone) => Bump(zone);

    private void Wire(Zone zone) => zone.Changed = () => Bump(zone);

    private void Bump(Zone zone)
    {
        _changeCounter++;
        _zoneVersions[zone] = ZoneVersion(zone) + 1;
    }

    /// <summary>执行编号：只在占用/归属判断中使用，不是持久身份。</summary>
    public int NextExecutionId() => ++_executionCounter;

    /// <summary>返回 jar 当前所在区；不属于任何区时抛异常。</summary>
    public Zone ZoneOf(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);

        if (Resource.Jars.Contains(jar))
        {
            return Resource;
        }

        if (Main.Jars.Contains(jar))
        {
            return Main;
        }

        if (Secondary.Jars.Contains(jar))
        {
            return Secondary;
        }

        if (Order.Jars.Contains(jar))
        {
            return Order;
        }

        throw new InvalidOperationException("jar 不在世界的任何区。");
    }
}

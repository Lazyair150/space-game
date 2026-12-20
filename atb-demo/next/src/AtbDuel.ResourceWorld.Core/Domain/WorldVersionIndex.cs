namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// World 的派生版本索引。只记录各 Zone 变化代数和全局变化代数，
/// 不拥有 Zone 状态；RouteVersion 是指定路线各区版本的稳定哈希。
/// </summary>
internal sealed class WorldVersionIndex
{
    private int _version;
    private readonly Dictionary<Zone, int> _zoneVersions = new(ReferenceEqualityComparer.Instance);

    public int Version => _version;

    public int ZoneVersion(Zone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return _zoneVersions.GetValueOrDefault(zone);
    }

    public int RouteVersion(IEnumerable<Zone> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        var hash = new HashCode();
        foreach (var zone in route)
        {
            hash.Add(ZoneVersion(zone));
        }

        return hash.ToHashCode();
    }

    public void Bump(Zone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        _version++;
        _zoneVersions[zone] = ZoneVersion(zone) + 1;
    }
}

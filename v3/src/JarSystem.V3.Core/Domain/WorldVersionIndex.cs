namespace JarSystem.V3.Core.Domain;

/// <summary>
/// World 的版本索引：全局版本和逐区版本只用于缓存失效与快照比较，不是资源库存本身。
/// </summary>
internal sealed class WorldVersionIndex
{
    private int _worldVersion;
    private readonly Dictionary<Zone, int> _zoneVersions = [];

    public int Version => _worldVersion;

    public int ZoneVersion(Zone zone) => _zoneVersions.GetValueOrDefault(zone);

    public int RouteVersion(IEnumerable<Zone> route)
    {
        var hash = new HashCode();
        foreach (var zone in route)
        {
            hash.Add(ZoneVersion(zone));
        }

        return hash.ToHashCode();
    }

    public void Bump(Zone zone)
    {
        _worldVersion++;
        _zoneVersions[zone] = ZoneVersion(zone) + 1;
    }
}

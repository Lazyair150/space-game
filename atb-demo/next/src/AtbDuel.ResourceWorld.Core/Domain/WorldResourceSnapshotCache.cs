namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 提交后资源快照的结构共享缓存（ADR-0018）：按区版本、工作台装配代次与队列版本
/// 复用未变化区的不可变 <see cref="ZoneResourceSnapshot"/>。缓存持有上一次快照的区分片，
/// 世界类仍是唯一状态所有者；快照值本身不随后续提交变化。
/// </summary>
internal sealed class WorldResourceSnapshotCache
{
    private readonly record struct ZoneKey(
        int ZoneIndex,
        int ZoneVersion,
        int Generation,
        WorkbenchId? WorkbenchId,
        long QueueVersion);

    private readonly ZoneResourceSnapshot?[] _snapshots = new ZoneResourceSnapshot?[4];
    private readonly ZoneKey[] _keys = new ZoneKey[4];

    internal WorldResourceSnapshot Capture(
        IReadOnlyList<Zone> zones,
        int worldVersion,
        Func<Zone, int> zoneVersion)
    {
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(zoneVersion);
        if (zones.Count > _snapshots.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(zones), "快照缓存按固定四区容量设计。");
        }

        var captured = new ZoneResourceSnapshot[zones.Count];
        for (var index = 0; index < zones.Count; index++)
        {
            var zone = zones[index];
            var version = zoneVersion(zone);
            var key = new ZoneKey(
                index,
                version,
                zone.Generation,
                zone.Workbench?.Id,
                zone.Workbench?.OperationQueue.Version ?? -1);
            if (_snapshots[index] is { } cached && _keys[index] == key)
            {
                captured[index] = cached;
                continue;
            }

            var snapshot = WorldResourceSnapshotProjector.CaptureZone(zone, index, version);
            _snapshots[index] = snapshot;
            _keys[index] = key;
            captured[index] = snapshot;
        }

        return new WorldResourceSnapshot(worldVersion, Array.AsReadOnly(captured));
    }
}

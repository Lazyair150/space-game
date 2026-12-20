using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// 提交缓冲投影的结构共享缓存（ADR-0018）：未变化的区快照与工作台快照复用同一份
/// 不可变 DTO 实例，避免每条历史提交复制整个世界。每条记录仍是点-时只读视图。
/// </summary>
internal sealed class V3CommitSnapshotCache
{
    private readonly record struct ZoneKey(
        int ZoneVersion,
        V3Domain.WorkbenchId? WorkbenchId,
        int SlotGeneration);

    private readonly record struct WorkbenchKey(
        int ZoneIndex,
        int ZoneVersion,
        V3Domain.WorkbenchId WorkbenchId,
        int SlotGeneration,
        long QueueVersion,
        int QueueCount,
        int PendingResultCount,
        int JarCount,
        V3Domain.LiquidMark StoredLiquidType,
        int StoredLiquidCount,
        int ReservedLiquidCount,
        int AvailableLiquidCount);

    private readonly record struct JarKey(
        V3Domain.JarId Id,
        V3Domain.ShapeId Shape,
        V3Domain.LiquidMark Liquid,
        int? ExecutionId);

    private readonly Dictionary<int, (ZoneKey Key, V3ZoneSnapshot Snapshot)> _zones = new();
    private readonly Dictionary<int, (WorkbenchKey Key, V3WorkbenchSnapshot Snapshot)> _workbenches = new();
    private readonly Dictionary<int, Dictionary<V3Domain.JarId, (JarKey Key, V3JarSnapshot Snapshot)>> _jarsByZone = new();

    internal V3ZoneSnapshot CaptureZone(
        V3Domain.ZoneResourceSnapshot zone,
        V3SnapshotProjector projector)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(projector);
        var workbenchId = zone.Workbench?.WorkbenchId;
        var slotGeneration = workbenchId is null ? 0 : projector.SlotGeneration(workbenchId.Value);
        var key = new ZoneKey(zone.ZoneVersion, workbenchId, slotGeneration);
        if (_zones.TryGetValue(zone.ZoneIndex, out var cached) && cached.Key == key)
        {
            return cached.Snapshot;
        }

        _jarsByZone.TryGetValue(zone.ZoneIndex, out var previousJars);
        var currentJars = new Dictionary<V3Domain.JarId, (JarKey Key, V3JarSnapshot Snapshot)>(zone.Jars.Count);
        var snapshot = projector.CaptureCommitZone(zone, jar =>
        {
            var jarKey = new JarKey(jar.JarId, new V3Domain.ShapeId(jar.Shape.Id), jar.Liquid, jar.ExecutionId);
            if (previousJars is not null &&
                previousJars.TryGetValue(jar.JarId, out var cachedJar) &&
                cachedJar.Key == jarKey)
            {
                currentJars[jar.JarId] = cachedJar;
                return cachedJar.Snapshot;
            }

            var projected = projector.CaptureCommitJar(jar);
            currentJars[jar.JarId] = (jarKey, projected);
            return projected;
        });
        _jarsByZone[zone.ZoneIndex] = currentJars;
        _zones[zone.ZoneIndex] = (key, snapshot);
        return snapshot;
    }

    internal V3WorkbenchSnapshot CaptureWorkbench(
        V3Domain.ZoneResourceSnapshot zone,
        V3SnapshotProjector projector)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(projector);
        var workbench = zone.Workbench ?? throw new InvalidOperationException("区快照不含工作台。");
        var slotGeneration = projector.SlotGeneration(workbench.WorkbenchId);
        var key = new WorkbenchKey(
            zone.ZoneIndex,
            zone.ZoneVersion,
            workbench.WorkbenchId,
            slotGeneration,
            workbench.QueueVersion,
            workbench.Queue.Count,
            workbench.PendingResultCount,
            zone.Jars.Count,
            workbench.StoredLiquidType,
            workbench.StoredLiquidCount,
            zone.ReservedLiquidCount,
            zone.AvailableLiquidCount);
        if (_workbenches.TryGetValue(zone.ZoneIndex, out var cached) && cached.Key == key)
        {
            return cached.Snapshot;
        }

        var snapshot = projector.CaptureCommitWorkbench(zone);
        _workbenches[zone.ZoneIndex] = (key, snapshot);
        return snapshot;
    }
}

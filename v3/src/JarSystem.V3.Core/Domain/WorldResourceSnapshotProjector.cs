namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 将 World 当前物理状态投影为不可变资源快照。
/// 只读投影不拥有库存、版本或 Reservation；版本值由 World 提供。
/// </summary>
internal static class WorldResourceSnapshotProjector
{
    public static WorldResourceSnapshot Capture(
        IReadOnlyList<Zone> zones,
        int worldVersion,
        Func<Zone, int> zoneVersion)
    {
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(zoneVersion);

        var snapshots = new ZoneResourceSnapshot[zones.Count];
        for (var index = 0; index < zones.Count; index++)
        {
            var zone = zones[index];
            var jars = new JarResourceSnapshot[zone.Jars.Count];
            for (var position = 0; position < zone.Jars.Count; position++)
            {
                var jar = zone.Jars[position];
                jars[position] = new JarResourceSnapshot(
                    jar.Id,
                    index,
                    position,
                    jar.Type.Shape,
                    jar.Type.Liquid,
                    jar.ExecutionId);
            }

            var reservations = zone.LiquidReservationSnapshot()
                .OrderBy(pair => pair.Key)
                .Select(pair => new LiquidReservationSnapshot(pair.Key, pair.Value))
                .ToArray();
            var liquidStocks = zone.LiquidStocks
                .OrderBy(pair => pair.Key)
                .Select(pair => new LiquidStockSnapshot(
                    pair.Key,
                    pair.Value,
                    zone.ReservedLiquidCountForType(pair.Key),
                    zone.AvailableLiquidCountFor(pair.Key)))
                .ToArray();
            var reservationDetails = zone.LiquidReservationDetailsSnapshot()
                .OrderBy(pair => pair.Key.ExecutionId)
                .ThenBy(pair => pair.Key.Type)
                .Select(pair => new LiquidReservationDetailSnapshot(
                    pair.Key.ExecutionId, pair.Key.Type, pair.Value))
                .ToArray();

            WorkbenchResourceSnapshot? workbench = null;
            if (zone.Workbench is { } source)
            {
                var queue = source.OperationQueue.Entries
                    .Select(entry => new WorkbenchQueueEntrySnapshot(
                        entry.ExecutionId,
                        entry.Operation.ToString(),
                        entry.Jar.Type.Shape,
                        entry.Jar.Type.Liquid,
                        entry.Jar.ExecutionId))
                    .ToArray();

                workbench = new WorkbenchResourceSnapshot(
                    source.Id,
                    source.JarCapacity,
                    source.LiquidCapacity,
                    Array.AsReadOnly(source.MainShapes.ToArray()),
                    Array.AsReadOnly(source.ExtraShapes.ToArray()),
                    Array.AsReadOnly(source.AcceptedLiquids.OrderBy(value => value).ToArray()),
                    source.StoredLiquidType,
                    source.StoredLiquidCount,
                    Array.AsReadOnly(queue),
                    source.OperationQueue.PendingResultCount,
                    source.OperationQueue.Version);
            }

            snapshots[index] = new ZoneResourceSnapshot(
                index,
                zone.Name,
                zone.JarCapacity,
                zone.LiquidCapacity,
                Array.AsReadOnly(zone.AcceptedLiquids.OrderBy(value => value).ToArray()),
                zone.StoredLiquidType,
                zone.StoredLiquidCount,
                zone.ReservedLiquidCount,
                zone.AvailableLiquidCount,
                Array.AsReadOnly(reservations),
                Array.AsReadOnly(jars),
                workbench,
                zoneVersion(zone),
                Array.AsReadOnly(liquidStocks),
                Array.AsReadOnly(reservationDetails));
        }

        return new WorldResourceSnapshot(worldVersion, Array.AsReadOnly(snapshots));
    }
}

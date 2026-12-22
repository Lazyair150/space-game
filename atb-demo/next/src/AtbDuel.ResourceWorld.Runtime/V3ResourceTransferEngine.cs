using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// Pure planner for the cross-world resource-transfer macro event (ADR-0029). The plan is
/// computed from both immutable V3 snapshots and then applied as two independent replayable
/// world scripts. No live session is changed while planning.
/// </summary>
internal static class V3ResourceTransferEngine
{
    internal static V3ResourceTransferPlan? TryPrepare(
        V3WorldSession source,
        V3WorldSession target,
        string targetResourceShape)
    {
        var xs = source.CaptureSnapshot();
        var ys = target.CaptureSnapshot();
        if (xs.IsFaulted || ys.IsFaulted || !IsQuiescent(xs) || !IsQuiescent(ys))
        {
            return null;
        }

        var xRes = ZoneOf(xs, V3Zone.Resource);
        var xMain = ZoneOf(xs, V3Zone.Main);
        var yMain = ZoneOf(ys, V3Zone.Main);
        var yRes = ZoneOf(ys, V3Zone.Resource);
        if (xMain.WorkbenchId is not { } xMainId || yMain.WorkbenchId is not { } yMainId)
        {
            return null;
        }

        var xWb = xs.Workbenches.SingleOrDefault(w => w.Id == xMainId);
        var yWb = ys.Workbenches.SingleOrDefault(w => w.Id == yMainId);
        if (xWb is null || yWb is null || xWb.InstalledAt != V3Zone.Main || yWb.InstalledAt != V3Zone.Main)
        {
            return null;
        }

        var xResJars = xRes.Jars.Select(CloneJar).ToList();
        var xMainJars = xMain.Jars.Select(CloneJar).ToList();
        var yMainJars = yMain.Jars.Select(CloneJar).ToList();
        var originalTypes = xResJars.Concat(xMainJars).ToDictionary(jar => jar.Id, jar => jar.Type);
        var originalYMainIds = yMainJars.Select(jar => jar.Id).ToHashSet();

        // 1. X.Resource -> X.Main, FIFO. Existing workbench jars retain their indices.
        var resourceToMain = new List<V3Domain.JarId>();
        while (xResJars.Count > 0 && xMainJars.Count < xWb.JarCapacity)
        {
            var jar = xResJars[0];
            xResJars.RemoveAt(0);
            xMainJars.Add(jar);
            resourceToMain.Add(ToCoreId(jar.Id));
        }

        // Loose liquid enters only through the same liquid kind/capacity/acceptance gate as a
        // normal workbench arrival. Only the amount actually transferred is removed from X.
        var movedLiquid = 0;
        var xStoredType = xWb.StoredLiquidType;
        var xStoredCount = xWb.StoredLiquidCount;
        if (xStoredType != V3Liquid.Empty && xWb.AcceptedLiquids.Contains(xStoredType))
        {
            var stock = xRes.LiquidStocks?.FirstOrDefault(s => s.Type == xStoredType);
            var available = stock?.AvailableCount ?? 0;
            movedLiquid = Math.Max(0, Math.Min(available, xWb.LiquidCapacity - xStoredCount));
            xStoredCount += movedLiquid;
        }

        // 2. X main workbench processing. Same stored liquid: Fill all eligible main-shape
        // empty jars. Different stored liquid: temporarily add Y main shapes as X extra reshape
        // targets and turn eligible X main jars into empty Y-shape jars.
        var xMains = xWb.MainShapes.ToHashSet(StringComparer.Ordinal);
        var yMains = yWb.MainShapes.ToHashSet(StringComparer.Ordinal);
        var filled = 0;
        var reshaped = 0;
        if (xStoredType == yWb.StoredLiquidType)
        {
            foreach (var jar in xMainJars)
            {
                if (jar.Type.Liquid == V3Liquid.Empty
                    && xMains.Contains(jar.Type.Shape)
                    && xStoredCount > 0
                    && xStoredType != V3Liquid.Empty)
                {
                    jar.Type = new V3JarType(jar.Type.Shape, xStoredType);
                    xStoredCount--;
                    filled++;
                }
            }
        }
        else
        {
            // The eventual target is the unique Y main shape that is also Y's role resource
            // shape. If Y has no such main shape, no jar is reshaped in this event.
            var targetShape = yMains.Contains(targetResourceShape) ? targetResourceShape : null;
            if (targetShape is not null)
            {
                foreach (var jar in xMainJars)
                {
                    if (!xMains.Contains(jar.Type.Shape) || jar.Type.Shape == targetShape)
                    {
                        continue;
                    }

                    if (jar.Type.Liquid == V3Liquid.Empty)
                    {
                        if (xStoredCount <= 0)
                        {
                            continue;
                        }

                        xStoredCount--;
                    }
                    else if (jar.Type.Liquid != xStoredType || xStoredType == V3Liquid.Empty)
                    {
                        continue;
                    }

                    jar.Type = new V3JarType(targetShape, V3Liquid.Empty);
                    reshaped++;
                }
            }
        }

        // 3. X.Main -> Y.Main: jars only, in the actual final X.Main holder order.
        var freeYMain = Math.Max(0, yWb.JarCapacity - yMainJars.Count);
        var leaves = xMainJars.Take(freeYMain).Select(jar => new TransferJar(jar.Id, jar.Type)).ToList();
        var leafIds = leaves.Select(jar => jar.Id).ToHashSet();
        xMainJars.RemoveRange(0, leaves.Count);
        yMainJars.AddRange(leaves);

        // 4. Y.Main -> Y.Resource, FIFO over both pre-existing Y jars and incoming X jars.
        var freeYResource = Math.Max(0, yRes.JarCapacity - yRes.Jars.Count);
        var movedFromYMain = yMainJars.Take(freeYResource).ToList();
        var movedIds = movedFromYMain.Select(jar => jar.Id).ToHashSet();
        var mainToResource = movedFromYMain.Where(jar => originalYMainIds.Contains(jar.Id))
            .Select(jar => ToCoreId(jar.Id)).ToArray();
        var incomingToResource = movedFromYMain.Where(jar => !originalYMainIds.Contains(jar.Id))
            .Select(jar => new V3Domain.ResourceTransferIncomingJar(ToCoreId(jar.Id), source.ToCoreJarType(jar.Type))).ToArray();
        var incomingToMain = leaves.Where(jar => !movedIds.Contains(jar.Id))
            .Select(jar => new V3Domain.ResourceTransferIncomingJar(ToCoreId(jar.Id), source.ToCoreJarType(jar.Type))).ToArray();

        // Source-side rewrites only concern jars that remain in X after this event. A jar
        // leaving X is materialized with its final type directly in the incoming sequence.
        var finalSourceTypes = new Dictionary<V3JarId, V3JarType>();
        foreach (var jar in xResJars.Concat(xMainJars))
        {
            finalSourceTypes[jar.Id] = jar.Type;
        }

        var changes = finalSourceTypes
            .Where(pair => originalTypes[pair.Key] != pair.Value)
            .OrderBy(pair => pair.Key.Value)
            .Select(pair => new V3Domain.ResourceTransferJarChange(ToCoreId(pair.Key), source.ToCoreJarType(pair.Value)))
            .ToArray();
        var sourceScript = new V3Domain.ResourceTransferSourceScript(
            changes,
            resourceToMain,
            leaves.Select(jar => ToCoreId(jar.Id)).ToArray(),
            ToCore(xStoredType),
            movedLiquid,
            xStoredCount,
            filled,
            reshaped);

        var targetScript = new V3Domain.ResourceTransferTargetScript(
            mainToResource,
            incomingToMain,
            incomingToResource);

        return new V3ResourceTransferPlan(
            sourceScript,
            targetScript,
            resourceToMain.Count,
            filled,
            reshaped,
            leaves.Count,
            movedFromYMain.Count,
            leaves.Count);
    }

    private static V3ZoneSnapshot ZoneOf(V3WorldSnapshot snapshot, V3Zone zone) =>
        snapshot.Zones.Single(z => z.Zone == zone);

    private static bool IsQuiescent(V3WorldSnapshot snapshot)
    {
        if (snapshot.IsFaulted)
        {
            return false;
        }

        if (snapshot.Workbenches.Any(w => w.QueueCount != 0 || w.PendingResultCount != 0))
        {
            return false;
        }

        if (snapshot.Zones.Any(z => z.Jars.Any(j => j.IsLocked || j.LockedExecutionId is not null)
            || z.ReservedLiquidCount != 0))
        {
            return false;
        }

        return snapshot.Executions.All(e => e.State is
            V3ExecutionState.Delivered or V3ExecutionState.Aborted or V3ExecutionState.Failed or V3ExecutionState.Faulted);
    }

    private static TransferJar CloneJar(V3JarSnapshot jar) => new(jar.Id, jar.Type);

    private static V3Domain.JarId ToCoreId(V3JarId id) => new(id.Value);

    private static V3Domain.LiquidMark ToCore(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Empty => V3Domain.LiquidMark.Empty,
        V3Liquid.Yin => V3Domain.LiquidMark.Yin,
        V3Liquid.Yang => V3Domain.LiquidMark.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private sealed class TransferJar(V3JarId id, V3JarType type)
    {
        public V3JarId Id { get; } = id;
        public V3JarType Type { get; set; } = type;
    }
}

internal sealed record V3ResourceTransferPlan(
    V3Domain.ResourceTransferSourceScript Source,
    V3Domain.ResourceTransferTargetScript Target,
    int ResourceToMain,
    int Filled,
    int Reshaped,
    int ToTargetMain,
    int ToTargetResource,
    int IncomingJars);

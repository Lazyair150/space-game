using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>Projects workbench queue outcomes into immutable execution event details.</summary>
internal static class ExecutionWorkbenchEventProjector
{
    public static QueueResultProduction? ToQueueResultProduction(WorkbenchHeadResult? result)
    {
        if (result?.Entry is not { } entry) return null;
        return new QueueResultProduction(
            entry.ExecutionId, entry.Jar.Id, entry.Operation,
            result.Executed, result.FailureReason, result.Before, result.After,
            result.ReservedLiquidConsumed,
            result.ProducedCommitId);
    }

    public static QueueResultConsumption? ToQueueResultConsumption(WorkbenchHeadResult? result, long? commitId = null)
    {
        if (result?.Entry is not { } entry) return null;
        return new QueueResultConsumption(entry.ExecutionId, entry.Jar.Id, entry.Operation, commitId);
    }

    public static IReadOnlyList<JarChange>? BuildWorkbenchJarChanges(
        Zone zone,
        WorkbenchHeadResult? result)
    {
        if (result is null || !result.Executed || result.Entry is null ||
            result.Before is null || result.After is null)
        {
            return null;
        }

        return
        [
            new JarChange(
                result.Entry.Jar,
                zone.Name,
                zone.Jars.ToList().IndexOf(result.Entry.Jar),
                result.Before.Value,
                result.After.Value),
        ];
    }

    public static IReadOnlyList<LiquidReservationChange>? BuildWorkbenchReservationChanges(
        Zone zone,
        WorkbenchHeadResult? result)
    {
        if (result is null || !result.Executed || result.Entry is null ||
            result.ReservedLiquidConsumed <= 0)
        {
            return null;
        }

        // Workbench inventory may become empty after the operation; derive the consumed
        // liquid identity from the resulting Jar rather than the post-Apply stock.
        var liquidType = result.After!.Value.Liquid;
        return
        [
            new LiquidReservationChange(
                zone,
                liquidType,
                0,
                result.ReservedLiquidConsumed,
                0,
                zone.ReservedLiquidCountFor(result.Entry.ExecutionId, liquidType)),
        ];
    }


}

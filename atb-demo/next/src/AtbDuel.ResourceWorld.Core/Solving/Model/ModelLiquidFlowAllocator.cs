using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// Resolves cross-workbench liquid transfers and per-zone operation order.
/// This is a stateless planning service; it does not reserve or move live resources.
/// </summary>
internal static class ModelLiquidFlowAllocator
{
    internal static bool TryResolve(
        World world,
        int lastWorkbenchZone,
        IReadOnlyList<ModelJarLineage> operations,
        out Dictionary<int, (LiquidMark Type, int Count)> gateTransfers,
        out Dictionary<int, IReadOnlyList<ModelJarLineage>> scheduledOperations)
    {
        gateTransfers = new Dictionary<int, (LiquidMark Type, int Count)>();
        scheduledOperations = new Dictionary<int, IReadOnlyList<ModelJarLineage>>();

        var main = world.Main.Workbench;
        if (main is null) return false;
        var mainOps = operations.Where(item => item.OperationZone == ModelState.Main).ToArray();
        var mainNet = mainOps.Sum(item => item.LiquidDelta);
        var mainLocal = world.Main.AvailableLiquidCountFor(main.StoredLiquidType);
        var mainTransfer = 0;
        var secondaryTransfer = 0;

        if (lastWorkbenchZone == ModelState.Secondary)
        {
            var secondary = world.Secondary.Workbench;
            if (secondary is null) return false;
            var secondaryOps = operations.Where(item => item.OperationZone == ModelState.Secondary).ToArray();
            var secondaryNet = secondaryOps.Sum(item => item.LiquidDelta);
            var secondaryLocal = world.Secondary.AvailableLiquidCountFor(secondary.StoredLiquidType);
            secondaryTransfer = Math.Max(0, secondaryNet - secondaryLocal);

            if (secondaryTransfer > 0 &&
                (main.StoredLiquidType != secondary.StoredLiquidType ||
                 !secondary.AcceptedLiquids.Contains(main.StoredLiquidType)))
                return false;
            if (world.Secondary.StoredLiquidCount + secondaryTransfer > secondary.LiquidCapacity)
                return false;

            mainTransfer = Math.Max(0, mainNet + secondaryTransfer - mainLocal);
            if (!ModelWorkbenchLiquidScheduler.TrySchedule(
                    mainOps,
                    mainLocal + mainTransfer,
                    world.Main.StoredLiquidCount + mainTransfer,
                    main.LiquidCapacity,
                    out var orderedMain,
                    out var mainLiquidAfterOperations))
                return false;
            if (mainLiquidAfterOperations < secondaryTransfer)
                return false;
            if (!ModelWorkbenchLiquidScheduler.TrySchedule(
                    secondaryOps,
                    secondaryLocal + secondaryTransfer,
                    world.Secondary.StoredLiquidCount + secondaryTransfer,
                    secondary.LiquidCapacity,
                    out var orderedSecondary,
                    out _))
                return false;

            scheduledOperations[ModelState.Main] = orderedMain;
            scheduledOperations[ModelState.Secondary] = orderedSecondary;
        }
        else
        {
            mainTransfer = Math.Max(0, mainNet - mainLocal);
            if (!ModelWorkbenchLiquidScheduler.TrySchedule(
                    mainOps,
                    mainLocal + mainTransfer,
                    world.Main.StoredLiquidCount + mainTransfer,
                    main.LiquidCapacity,
                    out var orderedMain,
                    out _))
                return false;
            scheduledOperations[ModelState.Main] = orderedMain;
        }

        if (world.Main.StoredLiquidCount + mainTransfer > main.LiquidCapacity)
            return false;
        if (mainTransfer > 0)
        {
            if (!main.AcceptedLiquids.Contains(main.StoredLiquidType) ||
                world.Resource.AvailableLiquidCountFor(main.StoredLiquidType) < mainTransfer)
                return false;
            gateTransfers[0] = (main.StoredLiquidType, mainTransfer);
        }

        if (secondaryTransfer > 0)
            gateTransfers[1] = (main.StoredLiquidType, secondaryTransfer);

        return true;
    }


}

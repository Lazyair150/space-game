using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 工作台散装液的有限状态。Occupancy 包含当前执行可用液与其它执行预留液；
/// Available 只包含当前规划可消耗的液体。两者差值在一次计划内保持不变。
/// </summary>
internal readonly record struct ModelWorkbenchLiquidState(
    int Available,
    int Occupancy,
    int Capacity)
{
    public bool TryApply(ModelJarLineage operation, out ModelWorkbenchLiquidState next)
    {
        next = this;
        switch (operation.LiquidDelta)
        {
            // Fill / 空 Jar Reshape：消耗一份散装液。
            case 1 when Available > 0 && Occupancy > 0:
                next = this with { Available = Available - 1, Occupancy = Occupancy - 1 };
                return true;

            // Drain：把 Jar 内液体倒入工作台。
            case -1 when Occupancy < Capacity:
                next = this with { Available = Available + 1, Occupancy = Occupancy + 1 };
                return true;

            // 不改变散装液的 Reshape。
            case 0:
                return true;

            default:
                return false;
        }
    }
}

/// <summary>
/// 按真实工作台液体状态逐步调度操作。
/// 每一步只执行当前可执行的操作：先消耗已有液体，再在有容量时 Drain，
/// 最后执行不改变液体的操作。操作顺序因此是状态转移结果，而不是总量推算。
/// </summary>
internal static class ModelWorkbenchLiquidScheduler
{
    public static bool TrySchedule(
        IEnumerable<ModelJarLineage> source,
        int initialAvailable,
        int initialOccupancy,
        int capacity,
        out IReadOnlyList<ModelJarLineage> ordered,
        out int finalAvailable)
    {
        ArgumentNullException.ThrowIfNull(source);
        var pending = source.ToList();
        var result = new List<ModelJarLineage>(pending.Count);
        var state = new ModelWorkbenchLiquidState(initialAvailable, initialOccupancy, capacity);

        if (state.Available < 0 ||
            state.Occupancy < state.Available ||
            state.Occupancy > state.Capacity)
        {
            ordered = Array.Empty<ModelJarLineage>();
            finalAvailable = state.Available;
            return false;
        }

        while (pending.Count > 0)
        {
            var selectedIndex = FindNext(pending, state, preferredDelta: 1);
            if (selectedIndex < 0)
                selectedIndex = FindNext(pending, state, preferredDelta: -1);
            if (selectedIndex < 0)
                selectedIndex = FindNext(pending, state, preferredDelta: 0);

            if (selectedIndex < 0 ||
                !state.TryApply(pending[selectedIndex], out var nextState))
            {
                ordered = Array.Empty<ModelJarLineage>();
                finalAvailable = state.Available;
                return false;
            }

            result.Add(pending[selectedIndex]);
            pending.RemoveAt(selectedIndex);
            state = nextState;
        }

        ordered = Array.AsReadOnly(result.ToArray());
        finalAvailable = state.Available;
        return true;
    }

    private static int FindNext(
        IReadOnlyList<ModelJarLineage> pending,
        ModelWorkbenchLiquidState state,
        int preferredDelta)
    {
        for (var index = 0; index < pending.Count; index++)
        {
            if (pending[index].LiquidDelta != preferredDelta)
                continue;

            if (state.TryApply(pending[index], out _))
                return index;
        }

        return -1;
    }
}

namespace JarSystem.V3.Web;

/// <summary>
/// Web 宿主批量入口的单次上限。超过上限的请求会长时间独占 Session owner 线程，
/// 阻塞同一会话上的读请求；控制台按同一组上限提示并在监视器批量预览时分块。
/// </summary>
internal static class V3HostLimits
{
    internal const int MaxSimulationCycles = 1000;
    internal const int MaxSchedulerTicks = 10000;
    internal const int MaxRunUntilIdleTicks = 10000;
    internal const int MaxPreviewBatchOrders = 100;

    internal static bool IsValidSimulationCycleCount(int count) =>
        count is >= 1 and <= MaxSimulationCycles;

    internal static bool IsValidSchedulerTickCount(int count) =>
        count is >= 1 and <= MaxSchedulerTicks;

    internal static bool IsValidRunUntilIdleMaxTicks(int maxTicks) =>
        maxTicks is >= 1 and <= MaxRunUntilIdleTicks;

    internal static bool IsValidPreviewBatchOrderCount(int count) =>
        count is >= 1 and <= MaxPreviewBatchOrders;

    internal static V3HostLimitSnapshot Snapshot() => new(
        MaxSimulationCycles,
        MaxSchedulerTicks,
        MaxRunUntilIdleTicks,
        MaxPreviewBatchOrders);
}

internal sealed record V3HostLimitSnapshot(
    int MaxSimulationCycles,
    int MaxSchedulerTicks,
    int MaxRunUntilIdleTicks,
    int MaxPreviewBatchOrders);

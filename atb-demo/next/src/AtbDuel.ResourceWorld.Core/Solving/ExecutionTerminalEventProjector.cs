using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 终态诊断的事件投影：把故障/跳过的结构化事实与执行过程中累积的清理变化
/// 投影成只读的 Faulted / ActionSkipped 事件。它不修改世界、不改变执行状态，
/// 与 <see cref="ExecutionGateEventProjector"/>、<see cref="ExecutionWorkbenchEventProjector"/> 对称。
/// </summary>
internal static class ExecutionTerminalEventProjector
{
    /// <summary>执行期清理变化的聚合快照，来自资源绑定与终态清理器。</summary>
    internal sealed record TerminalChanges(
        IReadOnlyList<LiquidReservationChange> ReservationChanges,
        IReadOnlyList<JarLockChange> JarLockChanges,
        IReadOnlyList<QueueCancellationChange> QueueChanges);

    public static ExecutionEvent BuildFaulted(
        string reason,
        TerminalChanges terminal,
        IReadOnlyList<JarChange>? jarChanges,
        IReadOnlyList<LiquidReservationChange>? liquidReservationChanges,
        QueueResultProduction? queueResultProduced,
        QueueResultConsumption? queueResultConsumed,
        IReadOnlyList<ExecutionStepCheck>? stepChecks,
        long? faultCommitId)
    {
        var reservationChanges = new List<LiquidReservationChange>();
        if (liquidReservationChanges is not null)
        {
            reservationChanges.AddRange(liquidReservationChanges);
        }

        if (terminal.ReservationChanges.Count > 0)
        {
            reservationChanges.AddRange(terminal.ReservationChanges);
        }

        return new ExecutionEvent(
            ExecutionEventKind.Faulted,
            reason,
            0,
            0,
            JarChanges: jarChanges,
            Cost: 0,
            StepStatus: "Faulted",
            CanRetry: false,
            LiquidReservationChanges: reservationChanges.Count == 0 ? null : reservationChanges.ToArray(),
            JarLockChanges: terminal.JarLockChanges.Count == 0 ? null : terminal.JarLockChanges.ToArray(),
            QueueCancellationChanges: terminal.QueueChanges.Count == 0 ? null : terminal.QueueChanges.ToArray(),
            QueueResultConsumed: queueResultConsumed,
            QueueResultProduced: queueResultProduced,
            StepChecks: stepChecks,
            CommitId: faultCommitId);
    }

    public static ExecutionEvent BuildSkipped(
        string reason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks,
        QueueResultConsumption? queueResultConsumed,
        QueueResultProduction? queueResultProduced) =>
        new(
            ExecutionEventKind.ActionSkipped,
            reason,
            0,
            0,
            Cost: 0,
            StepStatus: "Skipped",
            CanRetry: false,
            StepChecks: stepChecks,
            QueueResultConsumed: queueResultConsumed,
            QueueResultProduced: queueResultProduced,
            CommitId: queueResultConsumed?.CommitId);
}

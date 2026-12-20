using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 把一次放闸的实际结果投影成只读的 GateOpened 执行事件。
/// 与 <see cref="ExecutionWorkbenchEventProjector"/> 对称：只构造事件数据，不修改世界、不裁决执行。
/// 预留余量按液性从真实 Zone 读取，因此需要通过 executionId 查询本执行的预留。
/// </summary>
internal static class ExecutionGateEventProjector
{
    public static ExecutionEvent Build(
        GateAction gate,
        Zone source,
        Zone target,
        int? executionId,
        int sourceReservedConsumed,
        int requestedJarCount,
        int acceptedJarCount,
        IReadOnlyList<JarMove> moves,
        int liquidMoved,
        bool partial,
        string? stopReason,
        IReadOnlyList<ExecutionStepCheck>? stepChecks = null,
        string? stepStatus = "Succeeded",
        long? commitId = null)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(moves);

        var prefix = partial ? "部分放闸" : "闸门";
        var remainingLiquid = Math.Max(0, gate.LiquidCount - liquidMoved);
        var reservationChanges = new List<LiquidReservationChange>();
        if (sourceReservedConsumed > 0)
        {
            reservationChanges.Add(new LiquidReservationChange(source, gate.LiquidType, 0,
                sourceReservedConsumed, 0, source.ReservedLiquidCountFor(executionId!.Value, gate.LiquidType)));
        }

        if (liquidMoved > 0)
        {
            reservationChanges.Add(new LiquidReservationChange(target, gate.LiquidType, liquidMoved,
                0, 0, target.ReservedLiquidCountFor(executionId!.Value, gate.LiquidType)));
        }

        var remainingJars = requestedJarCount - moves.Count;
        return new ExecutionEvent(
            ExecutionEventKind.GateOpened,
            $"{prefix} {gate.From}→{gate.To}：请求 {requestedJarCount} 只 jar，" +
            $"接受 {acceptedJarCount} 只、移动 {moves.Count} 只；" +
            $"{liquidMoved} 份散装液（代价 {moves.Count + liquidMoved}）" +
            (partial ? $"；停止原因：{stopReason ?? "capacity"}" : ""),
            moves.Count,
            liquidMoved,
            gate.From,
            gate.To,
            JarMoves: moves,
            Liquid: new LiquidMove(gate.LiquidType, liquidMoved, remainingLiquid),
            Cost: moves.Count + liquidMoved,
            JarTransfer: new JarTransferSummary(requestedJarCount, moves.Count, remainingJars),
            LiquidReservationChanges: reservationChanges.Count == 0 ? null : reservationChanges,
            StepStatus: stepStatus,
            CanRetry: false,
            StepChecks: stepChecks,
            CommitId: commitId);
    }
}

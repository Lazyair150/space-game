using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Core.Solving;

internal enum GateActionOutcome
{
    Skipped,
    CommitFaulted,
    Committed,
}

internal sealed record GateActionExecutionResult(
    GateActionOutcome Outcome,
    string? Reason,
    Zone? Source,
    Zone? Target,
    int SourceReservedConsumed,
    int RequestedJarCount,
    int AcceptedJarCount,
    List<JarMove> Moves,
    int LiquidMoved,
    bool Partial,
    string? StopReason,
    IReadOnlyList<ExecutionStepCheck> StepChecks,
    string? StepStatus,
    long? CommitId);

/// <summary>
/// 一个 GateAction 的领域处理器：解析路线边界、验证本执行载荷、请求 World 原子转移，
/// 并核对已提交的物理后置条件。它不推进 Execution 游标、不发布 ExecutionEvent，
/// 也不拥有库存或执行生命周期。
/// </summary>
internal static class ExecutionGateActionProcessor
{
    public static GateActionExecutionResult Execute(
        World world,
        ModelWorld model,
        GateAction gate,
        int executionId,
        ExecutionResourceBindings resources,
        IReadOnlyList<ExecutionStepCheck> stageChecks)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(stageChecks);

        var boundary = model.Route[gate.GateIndex];
        var checks = new List<ExecutionStepCheck>(stageChecks);
        if (!TryResolveBoundaryZone(world, boundary.FromWorkbenchId, boundary.FromZone, out var source, out var sourceFailure))
        {
            checks.Add(new ExecutionStepCheck("Precondition", "SourceBoundaryResolved", false,
                boundary.FromZone.ToString(), sourceFailure ?? "来源区域无法解析", sourceFailure));
            return Skipped(sourceFailure!, checks);
        }

        checks.Add(new ExecutionStepCheck("Precondition", "SourceBoundaryResolved", true,
            boundary.FromZone.ToString(), source.Name));

        if (!TryResolveBoundaryZone(world, boundary.ToWorkbenchId, boundary.ToZone, out var target, out var targetFailure))
        {
            checks.Add(new ExecutionStepCheck("Precondition", "TargetBoundaryResolved", false,
                boundary.ToZone.ToString(), targetFailure ?? "目标区域无法解析", targetFailure));
            return Skipped(targetFailure!, checks, source);
        }

        checks.Add(new ExecutionStepCheck("Precondition", "TargetBoundaryResolved", true,
            boundary.ToZone.ToString(), target.Name));

        var requested = new List<Jar>();
        foreach (var (modelJar, count) in gate.Jars)
        {
            if (!resources.TryGetMappedJars(modelJar, out var realJars))
            {
                var reason = $"闸门 {gate.From}→{gate.To} 找不到计划载荷 {modelJar}。";
                checks.Add(new ExecutionStepCheck("Precondition", "PlannedJarMapped", false,
                    modelJar.ToString(), "未映射真实 Jar", reason));
                return Skipped(reason, checks, source, target);
            }

            var inZone = realJars
                .Where(jar => source.Jars.Contains(jar) && !requested.Contains(jar))
                .Take(count)
                .ToList();
            var enoughJars = inZone.Count == count;
            checks.Add(new ExecutionStepCheck("Precondition", "SourceJarCount", enoughJars,
                count.ToString(), inZone.Count.ToString(), enoughJars ? null : "源区缺少计划要求的 Jar"));
            if (!enoughJars)
            {
                return Skipped(
                    $"闸门 {gate.From}→{gate.To} 需要 {count} 只 {modelJar}，源区只有 {inZone.Count} 只；本次放闸未发生。",
                    checks, source, target);
            }

            requested.AddRange(inZone);
        }

        var liquidType = gate.LiquidType;
        var liquidCount = gate.LiquidCount;
        var sourceLiquidBefore = source.LiquidCount(liquidType);
        var targetLiquidBefore = target.LiquidCount(liquidType);
        var sourceReservationBefore = source.ReservedLiquidCountFor(executionId, liquidType);
        var targetReservationBefore = target.ReservedLiquidCountFor(executionId, liquidType);
        var availableLiquid = sourceReservationBefore + source.AvailableLiquidCountFor(liquidType);
        var enoughLiquid = availableLiquid >= liquidCount;
        checks.Add(new ExecutionStepCheck("Precondition", "SourceLiquidAvailable", enoughLiquid,
            liquidCount.ToString(), availableLiquid.ToString(), enoughLiquid ? null : "来源区可用液体不足"));
        if (!enoughLiquid)
        {
            return Skipped(
                $"闸门 {gate.From}→{gate.To} 需要 {liquidCount} 份 {liquidType}，实际可用 {availableLiquid}；本次放闸未发生。",
                checks, source, target);
        }

        var commit = ExecutionGateTransferCommitter.Execute(
            world,
            gate,
            source,
            target,
            requested,
            liquidType,
            liquidCount,
            executionId,
            availableLiquid,
            boundary.JarCapacity,
            boundary.LiquidCapacity,
            boundary.AcceptedLiquids,
            checks);

        if (commit.Result.Rejection == WorldCommandRejection.CommitFaulted || world.IsCommitFaulted)
        {
            checks.Add(new ExecutionStepCheck("Commit", "GateCommit", false,
                "提交成功", commit.Result.Message ?? "提交故障", commit.Result.Message));
            return new GateActionExecutionResult(
                GateActionOutcome.CommitFaulted,
                commit.Result.Message ?? $"闸门 {gate.From}→{gate.To} 提交故障。",
                source, target, commit.SourceReservedConsumed, requested.Count, commit.Moves.Count,
                commit.Moves, commit.LiquidMoved, commit.Partial, "fault", checks, "Failed",
                LatestFaultCommitId(world, executionId));
        }

        if (!commit.Result.Accepted)
        {
            checks.Add(new ExecutionStepCheck("Commit", "GateCommit", false,
                "提交成功", commit.Result.Message ?? "转移被拒绝", commit.Result.Message));
            return Skipped(commit.Result.Message ?? $"闸门 {gate.From}→{gate.To} 未发生转移。",
                checks, source, target);
        }

        // 已提交移动的前缀必须守恒；容量导致的部分接收是正常物理结果。
        var movedJarsArrived = commit.Moves.All(move =>
            target.Jars.Contains(move.Jar) && !source.Jars.Contains(move.Jar));
        var allRequestedJarsArrived = !commit.Partial &&
                                      commit.Moves.Count == requested.Count &&
                                      movedJarsArrived;
        var liquidInventoryConserved =
            source.LiquidCount(liquidType) == sourceLiquidBefore - commit.LiquidMoved &&
            target.LiquidCount(liquidType) == targetLiquidBefore + commit.LiquidMoved;
        var reservationsFollowed = source.ReservedLiquidCountFor(executionId, liquidType) ==
                                       sourceReservationBefore - commit.SourceReservedConsumed &&
                                   target.ReservedLiquidCountFor(executionId, liquidType) ==
                                       targetReservationBefore + commit.LiquidMoved;

        checks.Add(new ExecutionStepCheck("Postcondition", "MovedJarsArrived", movedJarsArrived,
            commit.Moves.Count.ToString(),
            commit.Moves.Count(move => target.Jars.Contains(move.Jar) && !source.Jars.Contains(move.Jar)).ToString(),
            movedJarsArrived ? null : "已提交移动的 Jar 未全部位于目标区"));
        checks.Add(new ExecutionStepCheck("Observation", "AllRequestedJarsArrived", allRequestedJarsArrived,
            requested.Count.ToString(), commit.Moves.Count.ToString(),
            allRequestedJarsArrived ? null : commit.Partial ? "目标区容量导致部分放行" : "计划请求未全量到达"));
        checks.Add(new ExecutionStepCheck("Postcondition", "LiquidInventoryConserved", liquidInventoryConserved,
            $"{sourceLiquidBefore - commit.LiquidMoved}/{targetLiquidBefore + commit.LiquidMoved}",
            $"{source.LiquidCount(liquidType)}/{target.LiquidCount(liquidType)}",
            liquidInventoryConserved ? null : "液体源/目标库存与实际移动量不符"));
        checks.Add(new ExecutionStepCheck("Postcondition", "LiquidReservationsFollowed", reservationsFollowed,
            $"{sourceReservationBefore - commit.SourceReservedConsumed}/{targetReservationBefore + commit.LiquidMoved}",
            $"{source.ReservedLiquidCountFor(executionId, liquidType)}/{target.ReservedLiquidCountFor(executionId, liquidType)}",
            reservationsFollowed ? null : "执行专属预留账本与转移量不符"));

        var postconditionsSatisfied = movedJarsArrived && liquidInventoryConserved && reservationsFollowed;
        var stepStatus = commit.Partial ? "Partial" : postconditionsSatisfied ? "Succeeded" : "ObservedMismatch";
        var committedId = RequireCommittedId(world, executionId, gate.GateIndex);

        return new GateActionExecutionResult(
            GateActionOutcome.Committed,
            null,
            source,
            target,
            commit.SourceReservedConsumed,
            requested.Count,
            commit.Moves.Count,
            commit.Moves,
            commit.LiquidMoved,
            commit.Partial,
            commit.Partial ? "capacity" : null,
            checks,
            stepStatus,
            committedId);
    }

    private static GateActionExecutionResult Skipped(
        string reason,
        IReadOnlyList<ExecutionStepCheck> checks,
        Zone? source = null,
        Zone? target = null) =>
        new(GateActionOutcome.Skipped, reason, source, target, 0, 0, 0, [], 0,
            false, null, checks, "Skipped", null);

    private static bool TryResolveBoundaryZone(
        World world,
        WorkbenchId? workbenchId,
        int modelZone,
        out Zone zone,
        out string? failure)
    {
        zone = ZoneByIndex(world, modelZone);
        failure = null;
        if (workbenchId is not { } id)
        {
            return true;
        }

        if (world.TryGetWorkbenchZone(id, out var installed) && ReferenceEquals(installed, zone))
        {
            return true;
        }

        failure = $"工作台 {id} 已不再装配在模型路线期望的位置，闸门无法推进。";
        return false;
    }

    private static Zone ZoneByIndex(World world, int index) => index switch
    {
        ModelState.Resource => world.Resource,
        ModelState.Main => world.Main,
        ModelState.Secondary => world.Secondary,
        ModelState.Order => world.Order,
        _ => throw new InvalidOperationException($"未知的区索引 {index}。"),
    };

    private static long RequireCommittedId(World world, int executionId, int gateIndex)
    {
        var commit = world.LastCommit;
        if (commit is null || commit.Kind != TransitionKind.GateOpened ||
            commit.ExecutionId != executionId ||
            !commit.Facts.Any(fact => fact is GateOpenedFact opened &&
                                      opened.ExecutionId == executionId &&
                                      opened.GateIndex == gateIndex))
        {
            throw new InvalidOperationException(
                $"执行 #{executionId} 的 GateOpened 观察事件缺少对应的已提交事实身份。");
        }

        return commit.Identity.CommitId.Value;
    }

    private static long? LatestFaultCommitId(World world, int executionId) =>
        world.CommitFaults.LastOrDefault(item => item.ExecutionId == executionId)?.CommitId?.Value;
}

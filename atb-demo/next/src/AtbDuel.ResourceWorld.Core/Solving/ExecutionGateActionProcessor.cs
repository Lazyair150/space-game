using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal enum GateActionOutcome
{
    /// <summary>登记级前置条件不成立（边界不可解析等）：本次放闸没有发生，也没有登记。</summary>
    Skipped,

    /// <summary>登记或取回过程中世界进入提交故障态。</summary>
    CommitFaulted,

    /// <summary>已登记进边界通道，等待世界按登记顺序处理。</summary>
    Registered,

    /// <summary>登记仍在排队或结果尚未产生：本次调用不推进游标。</summary>
    Waiting,

    /// <summary>结果已取回，本次放闸事件可以发布。</summary>
    Committed,
}

/// <summary>一次放闸登记的领域结果；Execution 据此决定等待还是跳过。</summary>
internal sealed record GateRegistrationResult(
    GateActionOutcome Outcome,
    string? Reason,
    Zone? Source,
    Zone? Target,
    MovementBoundary Boundary,
    long RegistrationId,
    int RequestedJarCount,
    IReadOnlyList<ExecutionStepCheck> StepChecks,
    long? CommitId);

/// <summary>执行持有的待完成放闸：登记已提交，结果尚未取回。</summary>
internal sealed record PendingGate(
    GateAction Gate,
    MovementBoundary Boundary,
    long RegistrationId,
    Zone Source,
    Zone Target,
    int RequestedJarCount,
    IReadOnlyList<ExecutionStepCheck> RegistrationChecks);

/// <summary>一次放闸结果取回的领域结果；Execution 据此发布事件并推进游标。</summary>
internal sealed record GateConsumptionResult(
    GateActionOutcome Outcome,
    string? Reason,
    MovementResult? Result,
    IReadOnlyList<ExecutionStepCheck> StepChecks,
    string? StepStatus);

/// <summary>
/// 一个 GateAction 的领域处理器（ADR-0016 H3）。
/// <para>
/// 放闸不再是"执行内联提交一次转移"，而是三步：**登记**（执行申请区边界移动能力位）→
/// **处理**（世界按登记顺序逐个体移动，由调度器或单执行自泵推进）→ **取回**（执行读结果、
/// 核对后置条件、发布放闸事件）。执行不直接调用 Zone 的 Check/Apply 族。
/// </para>
/// <para>
/// 登记级前置条件只有一条：**这条路线边界当前是否还成立**（区可解析、工作台仍装配在模型
/// 期望的位置、源目构成世界的一条有向边界）。载荷是否齐备、液体是否够用不再是登记的门槛，
/// 它们由世界在处理时逐个体判定（D5：事件不因个体未移动而失败）。
/// </para>
/// </summary>
internal static class ExecutionGateActionProcessor
{
    public static GateRegistrationResult Register(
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

        if (!world.TryResolveMovementBoundary(source, target, out var movementBoundary))
        {
            var reason = $"闸门 {gate.From}→{gate.To} 的源区与目标区不构成世界的一条有向边界，本次放闸未登记。";
            checks.Add(new ExecutionStepCheck("Precondition", "MovementBoundaryResolved", false,
                $"{source.Name}→{target.Name}", "不是世界边界", reason));
            return Skipped(reason, checks, source, target);
        }

        checks.Add(new ExecutionStepCheck("Precondition", "MovementBoundaryResolved", true,
            $"{source.Name}→{target.Name}", movementBoundary.ToString()));

        // 载荷解析只读世界：能解析出多少就登记多少，缺口由世界在处理时如实记录。
        // 计划要求的数量与实际可登记的数量之差是一条可观察读数，不是登记门槛。
        var requested = new List<Jar>();
        foreach (var (modelJar, count) in gate.Jars)
        {
            if (!resources.TryGetMappedJars(modelJar, out var realJars))
            {
                var reason = $"闸门 {gate.From}→{gate.To} 找不到计划载荷 {modelJar}；该部分本次不移动。";
                checks.Add(new ExecutionStepCheck("Observation", "PlannedJarMapped", false,
                    modelJar.ToString(), "未映射真实 Jar", reason));
                continue;
            }

            var inZone = realJars
                .Where(jar => source.Jars.Contains(jar) && !requested.Contains(jar))
                .Take(count)
                .ToList();
            var enoughJars = inZone.Count == count;
            checks.Add(new ExecutionStepCheck("Observation", "SourceJarCount", enoughJars,
                count.ToString(), inZone.Count.ToString(),
                enoughJars ? null : "源区缺少计划要求的 Jar；缺口部分本次不移动"));
            requested.AddRange(inZone);
        }

        var liquidType = gate.LiquidType;
        var liquidCount = gate.LiquidCount;
        var availableLiquid = source.ReservedLiquidCountFor(executionId, liquidType) +
                              source.AvailableLiquidCountFor(liquidType);
        var enoughLiquid = availableLiquid >= liquidCount;
        checks.Add(new ExecutionStepCheck("Observation", "SourceLiquidAvailable", enoughLiquid,
            liquidCount.ToString(), availableLiquid.ToString(),
            enoughLiquid ? null : "来源区可用液体不足；散装液整批本次不移动"));

        var outcome = world.RegisterMovement(
            movementBoundary,
            MovementOrigin.ExecutionGate,
            executionId,
            gate.GateIndex,
            $"execution:{executionId}:gate:{gate.GateIndex}",
            requested,
            liquidType,
            liquidCount,
            boundary.JarCapacity,
            boundary.LiquidCapacity,
            boundary.AcceptedLiquids);

        if (outcome.Result.Rejection == WorldCommandRejection.CommitFaulted || world.IsCommitFaulted)
        {
            checks.Add(new ExecutionStepCheck("Commit", "MovementRegistered", false,
                "登记成功", outcome.Result.Message ?? "提交故障", outcome.Result.Message));
            return new GateRegistrationResult(
                GateActionOutcome.CommitFaulted,
                outcome.Result.Message ?? $"闸门 {gate.From}→{gate.To} 登记提交故障。",
                source, target, movementBoundary, 0, requested.Count, checks, null);
        }

        if (!outcome.Accepted || outcome.Registration is null)
        {
            checks.Add(new ExecutionStepCheck("Commit", "MovementRegistered", false,
                "登记成功", outcome.Result.Message ?? "登记被拒绝", outcome.Result.Message));
            return Skipped(outcome.Result.Message ?? $"闸门 {gate.From}→{gate.To} 未登记。", checks, source, target);
        }

        checks.Add(new ExecutionStepCheck("Commit", "MovementRegistered", true,
            "登记成功", $"登记号 {outcome.Registration.RegistrationId}，通道位次 {outcome.Position}"));

        return new GateRegistrationResult(
            GateActionOutcome.Registered,
            null,
            source,
            target,
            movementBoundary,
            outcome.Registration.RegistrationId,
            requested.Count,
            checks,
            outcome.CommitId);
    }

    /// <summary>
    /// 取回一次放闸登记的处理结果并核对后置条件。结果尚未产生时返回 <see cref="GateActionOutcome.Waiting"/>，
    /// 执行保持 Gate 状态等待下一轮；世界已故障时仍读出已发生的移动证据，用于发布放闸事件与故障诊断。
    /// </summary>
    public static GateConsumptionResult Consume(
        World world,
        PendingGate pending,
        int executionId)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(pending);

        var gate = pending.Gate;
        var worldFaulted = false;
        if (!world.TryTakeMovementResult(pending.Boundary, pending.RegistrationId, out var result, executionId))
        {
            if (!world.IsCommitFaulted)
            {
                // 登记仍在排队，或结果尚未产生：没有事件发生，游标不推进。
                return new GateConsumptionResult(
                    GateActionOutcome.Waiting,
                    null,
                    null,
                    pending.RegistrationChecks,
                    null);
            }

            // 世界已故障：取回提交必然被拒绝，但已发生的移动必须仍然可读。
            worldFaulted = true;
            if (!world.TryPeekMovementResult(pending.Boundary, pending.RegistrationId, out var peeked) ||
                peeked is null)
            {
                return new GateConsumptionResult(
                    GateActionOutcome.CommitFaulted,
                    $"闸门 {gate.From}→{gate.To} 的移动登记在处理时提交故障，且没有留下可读结果。",
                    null,
                    pending.RegistrationChecks,
                    "Failed");
            }

            result = peeked;
        }

        if (result is null)
        {
            // 取回提交被接受却没有结果：世界状态与账本不一致，按提交故障处理而不是静默等待。
            return new GateConsumptionResult(
                GateActionOutcome.CommitFaulted,
                $"闸门 {gate.From}→{gate.To} 的移动结果取回成功却没有结果。",
                null,
                pending.RegistrationChecks,
                "Failed");
        }

        if (result.CommitFaulted)
        {
            // 转移体中途故障：实际移动以提交故障记录为准，这里没有可靠的逐个体结果可发布。
            return new GateConsumptionResult(
                GateActionOutcome.CommitFaulted,
                result.FaultReason ?? $"闸门 {gate.From}→{gate.To} 的移动处理提交故障。",
                null,
                pending.RegistrationChecks,
                "Failed");
        }

        var checks = new List<ExecutionStepCheck>(pending.RegistrationChecks);
        foreach (var outcome in result.Outcomes)
        {
            checks.Add(new ExecutionStepCheck(
                "Precondition",
                outcome.Code,
                outcome.Moved,
                outcome.JarId?.ToString() ?? "散装液整批",
                outcome.Moved ? "已移动" : "未移动",
                outcome.Moved ? null : outcome.Reason));
        }

        var source = pending.Source;
        var target = pending.Target;
        var movedJarsArrived = result.Moves.All(move =>
            target.Jars.Contains(move.Jar) && !source.Jars.Contains(move.Jar));
        var allRequestedJarsArrived = !result.Partial &&
                                      result.MovedJarCount == result.RequestedJarCount &&
                                      movedJarsArrived;

        // 守恒只能由处理提交自己记录：登记与取回之间世界还可能发生别的转移。
        var evidence = result.LiquidEvidence;
        var liquidInventoryConserved = evidence is null || (
            evidence.SourceBefore - result.LiquidMoved == evidence.SourceAfter &&
            evidence.TargetBefore + result.LiquidMoved == evidence.TargetAfter);
        var reservationsFollowed = evidence is null || (
            evidence.SourceReservedBefore - result.SourceReservedConsumed == evidence.SourceReservedAfter &&
            evidence.TargetReservedBefore + result.LiquidMoved == evidence.TargetReservedAfter);

        checks.Add(new ExecutionStepCheck("Postcondition", "MovedJarsArrived", movedJarsArrived,
            result.MovedJarCount.ToString(),
            result.Moves.Count(move => target.Jars.Contains(move.Jar) && !source.Jars.Contains(move.Jar)).ToString(),
            movedJarsArrived ? null : "已提交移动的 Jar 未全部位于目标区"));
        checks.Add(new ExecutionStepCheck("Observation", "AllRequestedJarsArrived", allRequestedJarsArrived,
            result.RequestedJarCount.ToString(), result.MovedJarCount.ToString(),
            allRequestedJarsArrived ? null : result.Partial ? "部分个体未移动" : "计划请求未全量到达"));
        checks.Add(new ExecutionStepCheck("Postcondition", "LiquidInventoryConserved", liquidInventoryConserved,
            evidence is null
                ? "无散装液载荷"
                : $"{evidence.SourceBefore - result.LiquidMoved}/{evidence.TargetBefore + result.LiquidMoved}",
            evidence is null
                ? "无散装液载荷"
                : $"{evidence.SourceAfter}/{evidence.TargetAfter}",
            liquidInventoryConserved ? null : "液体源/目标库存与实际移动量不符"));
        checks.Add(new ExecutionStepCheck("Postcondition", "LiquidReservationsFollowed", reservationsFollowed,
            evidence is null
                ? "无散装液载荷"
                : $"{evidence.SourceReservedBefore - result.SourceReservedConsumed}/{evidence.TargetReservedBefore + result.LiquidMoved}",
            evidence is null
                ? "无散装液载荷"
                : $"{evidence.SourceReservedAfter}/{evidence.TargetReservedAfter}",
            reservationsFollowed ? null : "执行专属预留账本与转移量不符"));

        var postconditionsSatisfied = movedJarsArrived && liquidInventoryConserved && reservationsFollowed;
        var stepStatus = result.Partial ? "Partial" : postconditionsSatisfied ? "Succeeded" : "ObservedMismatch";

        // 世界在处理提交上故障时，事件仍然如实发布（移动确实发生了），但执行必须进入故障终态：
        // 这次提交没有发布，账本与状态已经分叉。
        return new GateConsumptionResult(
            worldFaulted ? GateActionOutcome.CommitFaulted : GateActionOutcome.Committed,
            worldFaulted ? $"闸门 {gate.From}→{gate.To} 的移动处理提交故障。" : null,
            result,
            checks,
            stepStatus);
    }

    private static GateRegistrationResult Skipped(
        string reason,
        IReadOnlyList<ExecutionStepCheck> checks,
        Zone? source = null,
        Zone? target = null) =>
        new(GateActionOutcome.Skipped, reason, source, target, default, 0, 0, checks, null);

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
}

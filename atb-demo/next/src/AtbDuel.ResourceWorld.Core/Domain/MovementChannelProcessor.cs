namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 处理一条边界通道的队首登记项（ADR-0016 A2 / A3 / A4）。
/// <para>
/// 宏观上它是一个事件：登记项**总是被消耗**，即使一个个体都移不动，事件仍然发生并
/// 如实记录 Requested / Moved（Q1）。微观上它是载荷内逐个体、按稳定顺序的移动序列，
/// 每个个体移动独立判定前置条件（D2 / D5）；前置条件不满足的个体不移动、记录原因，
/// 登记项不因此失败。
/// </para>
/// <para>
/// 处理本身是一次独立提交：区状态、通道消耗与领域事实在同一个转移内完成。
/// 订单放闸登记额外把结果缓存给执行取回；宿主登记不缓存，实际移动由事实与快照表达。
/// 提交被世界普通拒绝（例如世界已处于提交故障态）时**不消耗登记项**——
/// 没有事件发生，队首留给后续 tick；提交进入故障终态时消耗登记项，并只为订单登记
/// 缓存一条故障结果，不在通道里留下永远不会被处理的孤儿登记项。
/// </para>
/// <para>
/// 转移种类跟随登记来源：订单放闸登记走 <see cref="TransitionKind.GateOpened"/>，
/// 宿主登记走 <see cref="TransitionKind.MovementProcessed"/>（H3）。两者共用同一段处理逻辑，
/// 放闸来源额外落下 <see cref="GateOpenedFact"/>，使世界账本仍能按"订单放闸"检索。
/// </para>
/// </summary>
internal static class MovementChannelProcessor
{
    public static MovementResult? Process(World world, MovementBoundary boundary)
    {
        ArgumentNullException.ThrowIfNull(world);

        var channel = world.MovementChannelFor(boundary);
        var head = channel.Head;
        if (head is null)
        {
            return null;
        }

        var source = world.BoundarySource(boundary);
        var target = world.BoundaryTarget(boundary);

        // 转移种类跟随登记来源：订单放闸登记占用 GateOpened 能力位，宿主登记占用
        // MovementProcessed 能力位。两者共用同一条通道与同一段处理逻辑，但世界账本必须
        // 能区分"这是一次订单放闸"与"这是一次宿主转移"（ADR-0016 H3）。
        var gate = head.Origin == MovementOrigin.ExecutionGate;
        var kind = gate ? TransitionKind.GateOpened : TransitionKind.MovementProcessed;

        MovementResult? processed = null;
        var transition = world.RunTransition(
            kind,
            head.ExecutionId,
            scope =>
            {
                var ledger = scope.Ledger;
                ledger.Register(WorldCapabilityCatalog.For(kind)
                    .ToIntent($"{(gate ? "GateOpened" : "MovementProcessed")} {boundary} #{head.RegistrationId}"));
                ledger.Freeze();

                // 展开登记的是**计划尝试**的 primitive 与读取依赖，不是冻结的移动结果。
                // 个体前置条件不能在此一次性预检：前一个体的移动会改变后一个体的前置条件
                // （目标区容量、源区是否仍含该 jar），因此每个个体在 Applying 阶段内紧贴自己的
                // Apply 之前做只读判定——与 Zone.TryTransferJarTo 的 Check→Apply 同构。
                ledger.AddExpansion(new ExpansionResult(
                    PlannedOps(source, target, head),
                    [new FactCandidate(gate ? "GateOpened" : "MovementProcessed", null)],
                    Partial: true,
                    StopReason.None,
                    ReadDependencies(source, target, head)));
                ledger.MarkChecked();
                ledger.MarkApplying();

                var liquidBefore = SnapshotLiquid(source, target, head);
                var moves = new List<MovementJarMove>();
                var outcomes = new List<MovementIndividualOutcome>();
                var stopReason = StopReason.None;

                foreach (var jar in StableOrder(head.Jars, source))
                {
                    var outcome = CheckJar(source, target, jar, head);
                    if (!outcome.Moved)
                    {
                        outcomes.Add(outcome);
                        stopReason = Merge(stopReason, ClassifyJarFailure(outcome.Code));
                        continue;
                    }

                    var before = IndexOf(source, jar);
                    source.ApplyTransferJarTo(target, jar, scope);
                    var after = IndexOf(target, jar);
                    moves.Add(new MovementJarMove(jar, jar.Type, before, after));
                    outcomes.Add(outcome);
                    ledger.MarkPrimitiveApplied();
                }

                var liquidMoved = 0;
                var sourceReservedConsumed = 0;
                if (head.LiquidCount > 0)
                {
                    var liquid = TryMoveLiquidBatch(source, target, head, scope, out var consumed);
                    outcomes.Add(liquid);
                    if (liquid.Moved)
                    {
                        liquidMoved = head.LiquidCount;
                        sourceReservedConsumed = consumed;
                        ledger.MarkPrimitiveApplied();
                    }
                    else
                    {
                        stopReason = Merge(stopReason, StopReason.LiquidPreconditionFailed);
                    }
                }

                var partial = moves.Count < head.Jars.Count || liquidMoved < head.LiquidCount;
                var liquidAfter = SnapshotLiquid(source, target, head);
                var result = new MovementResult(
                    head.RegistrationId,
                    boundary,
                    head.Origin,
                    head.ExecutionId,
                    head.GateIndex,
                    head.Jars.Count,
                    moves.Count,
                    head.LiquidCount,
                    liquidMoved,
                    sourceReservedConsumed,
                    partial,
                    stopReason == StopReason.None ? null : stopReason.ToString(),
                    Array.AsReadOnly(moves.ToArray()),
                    Array.AsReadOnly(outcomes.ToArray()),
                    scope.CandidateCommitId,
                    LiquidEvidence: new MovementLiquidEvidence(
                        head.LiquidType,
                        liquidBefore.Source,
                        liquidAfter.Source,
                        liquidBefore.Target,
                        liquidAfter.Target,
                        liquidBefore.SourceReserved,
                        liquidAfter.SourceReserved,
                        liquidBefore.TargetReserved,
                        liquidAfter.TargetReserved));

                var fact = new MovementProcessedFact(
                    head.RegistrationId,
                    boundary,
                    head.Origin,
                    head.ExecutionId,
                    head.Jars.Count,
                    moves.Count,
                    head.LiquidCount,
                    liquidMoved,
                    partial,
                    result.StopReason);

                channel.Dequeue();
                // 订单放闸的结果要交回执行推进游标；宿主命令不缓存结果，实际移动只由
                // 本次处理提交的事实与后续快照表达（ADR-0016 H4）。
                if (gate) channel.StoreResult(result);
                scope.AddFact(fact);
                ledger.AddFactDraft(new FactDraft(fact));

                if (gate && head.ExecutionId is { } gateExecutionId && head.GateIndex is { } gateIndex)
                {
                    var gateFact = new GateOpenedFact(
                        gateExecutionId,
                        gateIndex,
                        moves.Count,
                        head.Jars.Count,
                        partial,
                        result.StopReason ?? nameof(StopReason.None));
                    scope.AddFact(gateFact);
                    ledger.AddFactDraft(new FactDraft(gateFact));
                }
                else if (!gate &&
                         head is { Origin: MovementOrigin.HostCommand, ExecutionId: null })
                {
                    // 宿主转移沿用原来的领域事实名，让 GetCommits 的消费者不需要
                    // 理解通道内部；事实只描述**实际**移动，未移动的个体没有事实。
                    foreach (var move in moves)
                    {
                        var jarFact = new JarTransferredFact(source.Name, target.Name, move.Jar.Id);
                        scope.AddFact(jarFact);
                        ledger.AddFactDraft(new FactDraft(jarFact));
                    }

                    if (liquidMoved > 0)
                    {
                        var liquidFact = new LiquidTransferredFact(
                            source.Name, target.Name, head.LiquidType, liquidMoved);
                        scope.AddFact(liquidFact);
                        ledger.AddFactDraft(new FactDraft(liquidFact));
                    }
                }

                ledger.MarkApplied();
                processed = result;
                return WorldCommandResult.Success();
            },
            logicalActionId: $"movement:{head.RegistrationId}:process");

        if (transition.Accepted)
        {
            return processed;
        }

        if (transition.Rejection != WorldCommandRejection.CommitFaulted)
        {
            // 世界没有处理这条登记项（重入、已处于故障态等）：没有事件发生，队首保持不变。
            return null;
        }

        if (processed is not null)
        {
            // 转移体已完成（登记项已消耗、结果已入缓存），只是提交在后续阶段故障。
            return processed;
        }

        // 转移体中途故障：世界已进入故障终态，不会再有 tick 处理这条登记项。
        // 消耗它，避免通道里留下孤儿登记项；订单登记还要缓存一条故障结果供执行读取，
        // 宿主登记不缓存（事实与快照已经记录了世界故障前后的可观察状态）。
        var faulted = new MovementResult(
            head.RegistrationId,
            boundary,
            head.Origin,
            head.ExecutionId,
            head.GateIndex,
            head.Jars.Count,
            0,
            head.LiquidCount,
            0,
            0,
            Partial: true,
            null,
            Array.Empty<MovementJarMove>(),
            Array.Empty<MovementIndividualOutcome>(),
            CommitId: null,
            CommitFaulted: true,
            FaultReason: transition.Message);
        channel.Dequeue();
        if (gate) channel.StoreResult(faulted);
        return faulted;
    }

    /// <summary>
    /// 展开登记的**计划尝试** primitive：载荷里的每一只 jar 与整批散装液各算一个。
    /// 它们不是冻结的移动结果——是否真的移动由 Applying 阶段逐个体判定；
    /// 登记它们是为了让账本的 PlannedPrimitives / AppliedPrimitives 在故障诊断里可比。
    /// </summary>
    internal static IReadOnlyList<PrimitiveOp> PlannedOps(
        Zone source,
        Zone target,
        MovementRegistration registration)
    {
        var ops = new List<PrimitiveOp>(registration.Jars.Count + 1);
        foreach (var jar in registration.Jars)
        {
            ops.Add(new JarTransferOp(source, target, jar, registration.ExecutionId));
        }

        if (registration.LiquidCount > 0)
        {
            ops.Add(registration.ExecutionId is { } owner
                ? new ReservedLiquidTransferOp(source, target, registration.LiquidType, owner, registration.LiquidCount)
                : new LiquidTransferOp(source, target, registration.LiquidType, registration.LiquidCount));
        }

        return ops;
    }

    /// <summary>本次处理读取过的区约束；登记在展开里，供诊断与 Apply 前断言使用。</summary>
    internal static IReadOnlyList<ReadDependency> ReadDependencies(
        Zone source,
        Zone target,
        MovementRegistration registration) =>
        [
            new ReadDependency(DependencyKind.ZoneJarCount, source.Name, source.Jars.Count),
            new ReadDependency(DependencyKind.ZoneJarCount, target.Name, target.Jars.Count),
            new ReadDependency(DependencyKind.ZoneLiquidCount, source.Name, source.LiquidCount(registration.LiquidType)),
            new ReadDependency(DependencyKind.ZoneLiquidCount, target.Name, target.LiquidCount(registration.LiquidType)),
        ];

    private static LiquidSnapshot SnapshotLiquid(
        Zone source,
        Zone target,
        MovementRegistration registration)
    {
        var type = registration.LiquidType;
        return new LiquidSnapshot(
            source.LiquidCount(type),
            target.LiquidCount(type),
            registration.ExecutionId is { } owner ? source.ReservedLiquidCountFor(owner, type) : 0,
            registration.ExecutionId is { } targetOwner ? target.ReservedLiquidCountFor(targetOwner, type) : 0);
    }

    /// <summary>处理提交某一时刻的散装液库存与本执行预留；只用于构造守恒证据。</summary>
    private readonly record struct LiquidSnapshot(
        int Source,
        int Target,
        int SourceReserved,
        int TargetReserved);

    /// <summary>
    /// 载荷内个体的稳定处理顺序：类型编号 → 液性 → 处理开始时的源区槽位序 → Jar 身份 → 登记顺序。
    /// 源区槽位序在处理开始时一次性取快照，移动过程中不再重算，保证重放得到同一顺序。
    /// </summary>
    private static IReadOnlyList<Jar> StableOrder(IReadOnlyList<Jar> jars, Zone source)
    {
        var keyed = new List<(Jar Jar, int SourceIndex, int PayloadIndex)>(jars.Count);
        for (var index = 0; index < jars.Count; index++)
        {
            var jar = jars[index] ?? throw new InvalidOperationException("移动登记的载荷不能包含空 jar。");
            keyed.Add((jar, IndexOf(source, jar), index));
        }

        return keyed
            .OrderBy(item => item.Jar.Type.TypeId.Value)
            .ThenBy(item => (int)item.Jar.Type.Liquid)
            .ThenBy(item => item.SourceIndex)
            .ThenBy(item => item.Jar.Id.Value)
            .ThenBy(item => item.PayloadIndex)
            .Select(item => item.Jar)
            .ToArray();
    }

    private static MovementIndividualOutcome CheckJar(
        Zone source,
        Zone target,
        Jar jar,
        MovementRegistration registration) =>
        PhysicalRules.CheckJarMove(
            source,
            target,
            jar,
            registration.ExecutionId,
            registration.BoundaryJarCapacity) switch
        {
            JarMoveCheck.None => new MovementIndividualOutcome(MovementOutcomeCodes.Moved, true, null, jar.Id),
            JarMoveCheck.SourceSlotClosed => Fail(
                MovementOutcomeCodes.SourceSlotClosed, $"源区 {source.Name} 是空槽位，不能移出 jar。", jar.Id),
            JarMoveCheck.TargetSlotClosed => Fail(
                MovementOutcomeCodes.TargetSlotClosed, $"目标区 {target.Name} 是空槽位，不能接收 jar。", jar.Id),
            JarMoveCheck.SourceMissing => Fail(
                MovementOutcomeCodes.SourceMissing, $"源区 {source.Name} 不含该 jar。", jar.Id),
            JarMoveCheck.JarOccupiedByOtherExecution => Fail(
                MovementOutcomeCodes.NotOwned,
                $"jar 正被执行 {jar.ExecutionId} 占用，登记方不是属主。",
                jar.Id),
            JarMoveCheck.DeclaredJarCapacityReached => Fail(
                MovementOutcomeCodes.DeclaredJarCapacityReached,
                $"边界声明的 jar 容量 {registration.BoundaryJarCapacity} 已用尽。",
                jar.Id),
            JarMoveCheck.TargetCapacityReached => Fail(
                MovementOutcomeCodes.TargetCannotAcceptJar,
                $"目标区 {target.Name} 当前放不下该 jar。",
                jar.Id),
            var other => throw new InvalidOperationException($"未预期的 jar 移动规则结果：{other}。"),
        };

    /// <summary>
    /// 散装液保持整批语义：整批前置条件全部成立才移动，否则一份都不移动。
    /// 订单登记优先消费本执行自有的预留，不足部分走公共可用量；宿主登记只能动公共可用量。
    /// </summary>
    private static MovementIndividualOutcome TryMoveLiquidBatch(
        Zone source,
        Zone target,
        MovementRegistration registration,
        WorldTransitionScope scope,
        out int sourceReservedConsumed)
    {
        sourceReservedConsumed = 0;
        var count = registration.LiquidCount;
        var type = registration.LiquidType;

        if (type == LiquidMark.Empty)
        {
            return Fail(MovementOutcomeCodes.LiquidTypeInvalid, "散装液载荷的液性为空。", null);
        }

        if (source.IsWorkbenchSlot && source.Workbench is null)
        {
            return Fail(MovementOutcomeCodes.SourceSlotClosed, $"源区 {source.Name} 是空槽位，不能移出散装液。", null);
        }

        if (target.IsWorkbenchSlot && target.Workbench is null)
        {
            return Fail(MovementOutcomeCodes.TargetSlotClosed, $"目标区 {target.Name} 是空槽位，不能接收散装液。", null);
        }

        if (!registration.BoundaryAcceptedLiquids.Contains(type))
        {
            return Fail(
                MovementOutcomeCodes.DeclaredLiquidNotAccepted,
                $"边界声明的可接受液性集不含 {type}。",
                null);
        }

        if (!PhysicalRules.HasLiquidCapacity(target, count, registration.BoundaryLiquidCapacity))
        {
            return Fail(
                MovementOutcomeCodes.DeclaredLiquidCapacityReached,
                $"边界声明的散装液容量 {registration.BoundaryLiquidCapacity} 放不下 {count} 份。",
                null);
        }

        if (source.LiquidCount(type) < count)
        {
            return Fail(
                MovementOutcomeCodes.SourceLiquidShort,
                $"源区 {source.Name} 的 {type} 存量不足 {count} 份。",
                null);
        }

        var ownedReservation = registration.ExecutionId is { } owner
            ? source.ReservedLiquidCountFor(owner, type)
            : 0;
        if (ownedReservation + source.AvailableLiquidCountFor(type) < count)
        {
            return Fail(
                MovementOutcomeCodes.SourceLiquidUnavailable,
                $"源区 {source.Name} 的 {type} 可用量不足 {count} 份。",
                null);
        }

        if (!PhysicalRules.CanAcceptLiquid(target, type, count, target.LiquidCapacity, target.AcceptedLiquids))
        {
            return Fail(
                MovementOutcomeCodes.TargetCannotAcceptLiquid,
                $"目标区 {target.Name} 当前不接受 {type} 或放不下 {count} 份。",
                null);
        }

        for (var index = 0; index < count; index++)
        {
            if (registration.ExecutionId is { } executionId)
            {
                // 逐份判定"这一份是否消费本执行的自有预留"，而不是对同一未修改状态重复求值
                // `ownedReservation > 0`——后者在 0 < 自有预留 < count 时会高估消费数。
                var consumesReservation = index < ownedReservation;
                source.ApplyTransferReservedLiquidTo(target, type, executionId, consumesReservation, scope);
                if (consumesReservation)
                {
                    sourceReservedConsumed++;
                }
            }
            else
            {
                source.ApplyTransferLiquidTo(target, type, scope);
            }
        }

        return new MovementIndividualOutcome(MovementOutcomeCodes.LiquidMoved, true, null, null);
    }

    private static StopReason ClassifyJarFailure(string code) => code switch
    {
        MovementOutcomeCodes.DeclaredJarCapacityReached => StopReason.TargetJarCapacityReached,
        MovementOutcomeCodes.TargetCannotAcceptJar => StopReason.TargetJarCapacityReached,
        _ => StopReason.IndividualPreconditionFailed,
    };

    /// <summary>多种停止原因并存时按固定优先级取一个，保证重放得到同一个上报值。</summary>
    private static StopReason Merge(StopReason current, StopReason candidate) =>
        Priority(candidate) > Priority(current) ? candidate : current;

    private static int Priority(StopReason reason) => reason switch
    {
        StopReason.IndividualPreconditionFailed => 3,
        StopReason.TargetJarCapacityReached => 2,
        StopReason.LiquidPreconditionFailed => 1,
        _ => 0,
    };

    private static MovementIndividualOutcome Fail(string code, string reason, JarId? jarId) =>
        new(code, false, reason, jarId);

    private static int IndexOf(Zone zone, Jar jar)
    {
        var jars = zone.Jars;
        for (var index = 0; index < jars.Count; index++)
        {
            if (ReferenceEquals(jars[index], jar))
            {
                return index;
            }
        }

        return int.MaxValue;
    }
}

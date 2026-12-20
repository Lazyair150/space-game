namespace AtbDuel.ResourceWorld.Core.Domain;

internal sealed partial class World
{
    // ---- 区域间移动通道（ADR-0016 A2）----

    /// <summary>世界的全部区边界移动通道；顺序按 <see cref="MovementBoundary"/> 声明顺序固定。</summary>
    internal IReadOnlyList<MovementChannel> MovementChannels => _movementChannels;

    internal MovementChannel MovementChannelFor(MovementBoundary boundary) => _movementChannels[(int)boundary];

    /// <summary>边界源区。通道与世界四区一一对应，边界身份由区身份决定，不由调用方指定。</summary>
    internal Zone BoundarySource(MovementBoundary boundary) => boundary switch
    {
        MovementBoundary.ResourceToMain or MovementBoundary.ResourceToSecondary or MovementBoundary.ResourceToOrder => Resource,
        MovementBoundary.MainToSecondary or MovementBoundary.MainToOrder or MovementBoundary.MainToResource => Main,
        MovementBoundary.SecondaryToOrder or MovementBoundary.SecondaryToResource or MovementBoundary.SecondaryToMain => Secondary,
        MovementBoundary.OrderToResource or MovementBoundary.OrderToMain or MovementBoundary.OrderToSecondary => Order,
        _ => throw new ArgumentOutOfRangeException(nameof(boundary)),
    };

    /// <summary>边界目标区。</summary>
    internal Zone BoundaryTarget(MovementBoundary boundary) => boundary switch
    {
        MovementBoundary.ResourceToMain or MovementBoundary.SecondaryToMain or MovementBoundary.OrderToMain => Main,
        MovementBoundary.ResourceToSecondary or MovementBoundary.MainToSecondary or MovementBoundary.OrderToSecondary => Secondary,
        MovementBoundary.ResourceToOrder or MovementBoundary.MainToOrder or MovementBoundary.SecondaryToOrder => Order,
        MovementBoundary.MainToResource or MovementBoundary.SecondaryToResource or MovementBoundary.OrderToResource => Resource,
        _ => throw new ArgumentOutOfRangeException(nameof(boundary)),
    };

    /// <summary>
    /// 把一对区解析成有向边界。世界只有这 12 条跨区移动能力位；
    /// 同一区、未知区或不属于本世界的区都不构成边界。
    /// </summary>
    internal bool TryResolveMovementBoundary(Zone source, Zone target, out MovementBoundary boundary)
    {
        if (Owns(source) && Owns(target) && !ReferenceEquals(source, target))
        {
            var from = _topology.ZoneIndexOf(source);
            var to = _topology.ZoneIndexOf(target);
            boundary = (from, to) switch
            {
                (0, 1) => MovementBoundary.ResourceToMain,
                (1, 2) => MovementBoundary.MainToSecondary,
                (1, 3) => MovementBoundary.MainToOrder,
                (2, 3) => MovementBoundary.SecondaryToOrder,
                (0, 2) => MovementBoundary.ResourceToSecondary,
                (0, 3) => MovementBoundary.ResourceToOrder,
                (1, 0) => MovementBoundary.MainToResource,
                (2, 0) => MovementBoundary.SecondaryToResource,
                (2, 1) => MovementBoundary.SecondaryToMain,
                (3, 0) => MovementBoundary.OrderToResource,
                (3, 1) => MovementBoundary.OrderToMain,
                (3, 2) => MovementBoundary.OrderToSecondary,
                _ => (MovementBoundary)(-1),
            };

            if ((int)boundary >= 0)
            {
                return true;
            }
        }

        boundary = default;
        return false;
    }

    /// <summary>
    /// 登记一次区域间移动。登记本身是一次独立提交：它只把载荷放进边界通道并返回稳定位次，
    /// 实际移动由后续 tick 的 <see cref="ProcessMovementChannelHead"/> 按登记顺序执行。
    /// </summary>
    internal MovementRegistrationOutcome RegisterMovement(
        MovementBoundary boundary,
        MovementOrigin origin,
        int? executionId,
        int? gateIndex,
        string logicalActionId,
        IReadOnlyList<Jar> jars,
        LiquidMark liquidType,
        int liquidCount,
        int boundaryJarCapacity,
        int boundaryLiquidCapacity,
        IReadOnlySet<LiquidMark> boundaryAcceptedLiquids)
    {
        ArgumentNullException.ThrowIfNull(jars);
        ArgumentNullException.ThrowIfNull(boundaryAcceptedLiquids);
        if (string.IsNullOrWhiteSpace(logicalActionId))
        {
            throw new ArgumentException("逻辑动作 id 不能为空。", nameof(logicalActionId));
        }

        var channel = MovementChannelFor(boundary);
        MovementRegistration? registration = null;
        var position = -1;
        long? commitId = null;
        var result = RunTransition(
            TransitionKind.MovementRegistered,
            executionId,
            scope =>
            {
                scope.Ledger.Register(
                    WorldCapabilityCatalog.For(TransitionKind.MovementRegistered).ToIntent());
                var registrationId = _nextMovementRegistrationId;
                registration = new MovementRegistration(
                    registrationId,
                    boundary,
                    origin,
                    executionId,
                    gateIndex,
                    logicalActionId,
                    Array.AsReadOnly(jars.ToArray()),
                    liquidType,
                    liquidCount,
                    boundaryJarCapacity,
                    boundaryLiquidCapacity,
                    boundaryAcceptedLiquids);
                position = channel.Enqueue(registration);
                commitId = scope.CandidateCommitId;
                scope.MarkChannelChanged(channel);
                scope.AddFact(new MovementRegisteredFact(
                    registrationId, boundary, origin, executionId, position,
                    jars.Count, liquidType, liquidCount));
                return WorldCommandResult.Success();
            },
            logicalActionId: logicalActionId);

        if (!result.Accepted)
        {
            return new MovementRegistrationOutcome(result, null, -1, null);
        }

        // 登记号只在提交成功后推进，保证重放时同一命令序列得到同一组登记号。
        _nextMovementRegistrationId++;
        return new MovementRegistrationOutcome(result, registration, position, commitId);
    }

    /// <summary>
    /// 处理一条边界的队首登记项。登记项**总是被消耗**：即使一个个体都移不动，
    /// 事件仍然发生并如实记录 Requested / Moved（ADR-0016 Q1）。
    /// </summary>
    internal MovementResult? ProcessMovementChannelHead(MovementBoundary boundary) =>
        MovementChannelProcessor.Process(this, boundary);

    /// <summary>取回一次已处理的登记结果；取回是一次独立提交。</summary>
    internal bool TryTakeMovementResult(
        MovementBoundary boundary,
        long registrationId,
        out MovementResult? result,
        int? executionId = null)
    {
        var channel = MovementChannelFor(boundary);
        MovementResult? taken = null;
        var transition = RunTransition(
            TransitionKind.MovementResultConsume,
            executionId: executionId,
            scope =>
            {
                if (!channel.TryTakeResult(registrationId, out var value))
                {
                    return WorldCommandResult.Reject(
                        WorldCommandRejection.InvalidState, "移动登记结果尚未就绪。");
                }

                scope.Ledger.Register(
                    WorldCapabilityCatalog.For(TransitionKind.MovementResultConsume).ToIntent());
                taken = value;
                scope.MarkChannelChanged(channel);
                scope.AddFact(new MovementResultConsumedFact(
                    registrationId, boundary, value!.ExecutionId));
                return WorldCommandResult.Success();
            },
            logicalActionId: $"movement:{registrationId}:take-result");

        result = taken;
        return transition.Accepted;
    }

    /// <summary>
    /// 只读地查看一条已处理但尚未取回的结果；不消耗结果，也不产生提交。
    /// 世界已进入提交故障态时，取回提交必然被拒绝，调用方仍需要读到已发生的移动证据。
    /// </summary>
    internal bool TryPeekMovementResult(
        MovementBoundary boundary,
        long registrationId,
        out MovementResult? result) =>
        MovementChannelFor(boundary).TryPeekResult(registrationId, out result);

    /// <summary>
    /// 取消某个执行在所有边界通道里的登记项与未取回结果；必须在调用方建立的转移内执行。
    /// 中止/失败必须走这里，否则会留下永远不会被处理的孤儿登记项。
    /// </summary>
    internal int CancelMovementRegistrations(int executionId, WorldTransitionScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var removed = 0;
        foreach (var channel in _movementChannels)
        {
            var cancelled = channel.CancelForExecution(executionId);
            if (cancelled == 0)
            {
                continue;
            }

            removed += cancelled;
            scope.MarkChannelChanged(channel);
        }

        return removed;
    }

    /// <summary>某个执行在所有边界通道里尚未处理的登记项数量。</summary>
    internal int PendingMovementCountForExecution(int executionId) =>
        _movementChannels.Sum(channel => channel.PendingCountForExecution(executionId));



}

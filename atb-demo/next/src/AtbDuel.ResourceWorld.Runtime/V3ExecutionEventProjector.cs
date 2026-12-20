using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;
using V3Solving = global::AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// Projects immutable execution history into public Contracts.
/// It reads one Execution event stream and owns no lifecycle or world state.
/// </summary>
internal sealed class V3ExecutionEventProjector
{
    private readonly V3Domain.World _world;
    private readonly V3ContractMapper _mapper;

    public V3ExecutionEventProjector(V3Domain.World world, V3ContractMapper mapper)
    {
        _world = world;
        _mapper = mapper;
    }

    public IReadOnlyList<V3ExecutionEvent> Project(V3ExecutionHandle handle, V3Solving.Execution execution, V3WorldId sessionId)
    {
        V3ExecutionJar ProjectJar(V3Domain.Jar jar) =>
            new(V3SessionIdentityRegistry.GetJarId(jar), _mapper.ToApi(jar.Type).Shape, V3ContractMapper.ToApi(jar.Type.Liquid));

        var events = new List<V3ExecutionEvent>(execution.Events.Count);
        foreach (var item in execution.Events)
        {
            IReadOnlyList<V3DeliveredJar>? delivered = null;
            if (item.Kind == V3Solving.ExecutionEventKind.Delivered && item.Jars is { Count: > 0 } deliveredJars)
            {
                delivered = Array.AsReadOnly(deliveredJars
                    .Select(jar => new V3DeliveredJar(V3SessionIdentityRegistry.GetJarId(jar), _mapper.ToApi(jar.Type).Shape, V3ContractMapper.ToApi(jar.Type.Liquid)))
                    .ToArray());
            }

            IReadOnlyList<V3ExecutionJar>? jars = item.Jars is { Count: > 0 } participants
                ? Array.AsReadOnly(participants.Select(jar => ProjectJar(jar)).ToArray())
                : null;
            IReadOnlyList<V3ExecutionJarMove>? moves = item.JarMoves is { Count: > 0 } jarMoves
                ? Array.AsReadOnly(jarMoves.Select(move => new V3ExecutionJarMove(
                    V3SessionIdentityRegistry.GetJarId(move.Jar),
                    _mapper.ToApi(move.Type).Shape,
                    V3ContractMapper.ToApi(move.Type.Liquid),
                    item.FromZone ?? string.Empty,
                    item.ToZone ?? string.Empty,
                    move.SourceIndex,
                    move.TargetIndex)).ToArray())
                : null;
            IReadOnlyList<V3ExecutionJarChange>? changes = item.JarChanges is { Count: > 0 } jarChanges
                ? Array.AsReadOnly(jarChanges.Select(change => new V3ExecutionJarChange(
                    V3SessionIdentityRegistry.GetJarId(change.Jar),
                    _mapper.ToApi(change.Before).Shape,
                    V3ContractMapper.ToApi(change.Before.Liquid),
                    _mapper.ToApi(change.After).Shape,
                    V3ContractMapper.ToApi(change.After.Liquid),
                    change.Zone,
                    change.SlotIndex)).ToArray())
                : null;
            var liquidMove = item.Liquid is { } liquid
                ? new V3ExecutionLiquidMove(V3ContractMapper.ToApi(liquid.Type), liquid.Moved, liquid.Remaining)
                : null;
            var jarTransfer = item.JarTransfer is { } transfer
                ? new V3ExecutionJarTransfer(transfer.Requested, transfer.Moved, transfer.Remaining)
                : null;
            IReadOnlyList<V3ExecutionLiquidReservationChange>? reservationChanges =
                item.LiquidReservationChanges is { Count: > 0 } reservationItems
                    ? Array.AsReadOnly(reservationItems.Select(reservation => new V3ExecutionLiquidReservationChange(
                        _mapper.ToApi(reservation.Zone, _world),
                        V3ContractMapper.ToApi(reservation.Type),
                        reservation.Reserved,
                        reservation.Consumed,
                        reservation.Released,
                        reservation.Remaining)).ToArray())
                    : null;
            IReadOnlyList<V3ExecutionJarLockChange>? lockChanges =
                item.JarLockChanges is { Count: > 0 } lockItems
                    ? Array.AsReadOnly(lockItems.Select(change => new V3ExecutionJarLockChange(
                        V3SessionIdentityRegistry.GetJarId(change.Jar),
                        change.Zone,
                        change.PreviousExecutionId,
                        change.ExecutionId)).ToArray())
                    : null;
            IReadOnlyList<V3ExecutionQueueCancellationChange>? queueCancellationChanges =
                item.QueueCancellationChanges is { Count: > 0 } queueItems
                    ? Array.AsReadOnly(queueItems.Select(change => new V3ExecutionQueueCancellationChange(
                        change.Zone,
                        change.CancelledEntries,
                        change.DiscardedResults,
                        change.CancelledItems is { Count: > 0 } cancelledItems
                            ? Array.AsReadOnly(cancelledItems.Select(entry => new V3ExecutionQueueEntryCancellation(
                                entry.ExecutionId, new V3JarId(entry.JarId.Value), entry.Operation.ToString())).ToArray())
                            : null,
                        change.DiscardedResultItems is { Count: > 0 } discardedItems
                            ? Array.AsReadOnly(discardedItems.Select(result => new V3ExecutionPendingResultDiscard(
                                result.ExecutionId, new V3JarId(result.JarId.Value), result.Operation.ToString(),
                                result.Executed, result.FailureReason, result.ProducedCommitId)).ToArray())
                            : null)).ToArray())
                    : null;
            var queueResultConsumed = item.QueueResultConsumed is { } consumed
                ? new V3ExecutionQueueResultConsumption(
                    consumed.ExecutionId, new V3JarId(consumed.JarId.Value), consumed.Operation.ToString(), consumed.CommitId)
                : null;
            var queueResultProduced = item.QueueResultProduced is { } produced
                ? new V3ExecutionQueueResultProduction(
                    produced.ExecutionId,
                    new V3JarId(produced.JarId.Value),
                    produced.Operation.ToString(),
                    produced.Executed,
                    produced.FailureReason,
                    DescribeType(produced.Before),
                    DescribeType(produced.After),
                    produced.ReservedLiquidConsumed,
                    produced.CommitId)
                : null;

            events.Add(new V3ExecutionEvent(
                handle,
                execution.ExecutionId,
                item.Sequence,
                item.Kind.ToString(),
                item.Description,
                item.Cost,
                item.JarCount,
                item.LiquidCount,
                item.StageIndex,
                item.FromZone,
                item.ToZone,
                delivered,
                jars,
                moves,
                changes,
                liquidMove,
                jarTransfer,
                reservationChanges,
                item.ActionIndex,
                item.ActionCount,
                item.ActionDescription,
                item.StepStatus,
                item.CanRetry,
                item.StepChecks is { Count: > 0 } checks
                    ? Array.AsReadOnly(checks.Select(check => new V3ExecutionStepCheck(
                        check.Phase, check.Code, check.Passed, check.Expected, check.Actual, check.FailureReason)).ToArray())
                    : null,
                lockChanges,
                queueCancellationChanges,
                queueResultConsumed,
                queueResultProduced,
                item.QueueEntryEnqueued is { } enqueued
                    ? new V3ExecutionQueueEntryEnqueue(
                        enqueued.ExecutionId, new V3JarId(enqueued.JarId.Value), enqueued.Operation.ToString(), enqueued.Position)
                    : null,
                item.CommitId,
                sessionId));
        }

        return Array.AsReadOnly(events.ToArray());
    }

    /// <summary>
    /// 把 Core 的 JarType 显式映射为公开契约的类型文本。
    /// 契约字段不依赖 Core 的 <c>JarType.ToString()</c>——那是调试输出，
    /// 其格式（内部 TypeId 编号）不属于任何契约。
    /// </summary>
    private string? DescribeType(V3Domain.JarType? type)
    {
        if (type is not { } value) return null;
        var api = _mapper.ToApi(value);
        return $"{api.Shape}/{api.Liquid}";
    }
}

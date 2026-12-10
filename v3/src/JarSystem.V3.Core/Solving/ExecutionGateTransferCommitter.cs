using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Core.Solving;

/// <summary>Result of one gate's World commit attempt; contains only per-call facts.</summary>
internal sealed record GateTransferCommitOutcome(
    WorldCommandResult Result,
    List<JarMove> Moves,
    int LiquidMoved,
    bool Partial,
    int SourceReservedConsumed);

/// <summary>
/// Executes the atomic Check/Apply portion of a gate transfer.
/// It owns no Execution lifecycle state; all inputs and per-call output are explicit.
/// </summary>
internal static class ExecutionGateTransferCommitter
{
    public static GateTransferCommitOutcome Execute(
        World world,
        GateAction gate,
        Zone source,
        Zone target,
        IReadOnlyList<Jar> requested,
        LiquidMark liquidType,
        int liquidCount,
        int executionId,
        int availableLiquid,
        int jarCapacity,
        int liquidCapacity,
        IReadOnlySet<LiquidMark> acceptedLiquids,
        List<ExecutionStepCheck> stepChecks)
    {
        var moves = new List<JarMove>();
        var liquidMoved = 0;
        var partial = false;

        var sourceReservedConsumed = 0;
        var result = world.RunTransition(
            TransitionKind.GateOpened,
            executionId,
            scope =>
            {
                var ledger = scope.Ledger;
                ledger.Register(new BusinessIntent(
                    BusinessIntentKind.GateTransfer,
                    $"GateOpened {gate.From}→{gate.To}",
                    ["GateOpened"]));
                ledger.Freeze();

                var outcome = CommitExpanders.ExpandGate(
                    gate.From,
                    gate.To,
                    source,
                    target,
                    jarCapacity,
                    liquidCapacity,
                    acceptedLiquids,
                    requested,
                    liquidType,
                    liquidCount,
                    executionId,
                    availableLiquid);

                if (outcome.Rejection is { } rejection)
                {
                    ledger.Reject(rejection);
                    return rejection;
                }

                var expansion = outcome.Result!;
                ledger.AddExpansion(expansion);
                ledger.MarkChecked();

                // Check：逐项只读复核真实转移条件；任何一项不成立都在此拒绝，零世界写入。
                var reservedDecisions = new List<bool>();
                foreach (var op in expansion.Ops)
                {
                    switch (op)
                    {
                        case JarTransferOp transfer:
                        {
                            var check = transfer.Source.CheckTransferJarTo(
                                transfer.Target, transfer.Jar, executionId);
                            stepChecks.Add(new ExecutionStepCheck("Precondition", "JarTransferAccepted", check.Accepted,
                                transfer.Jar.Id.ToString(), check.Accepted ? "可转移" : check.Reason ?? "不可转移", check.Reason));
                            if (!check.Accepted)
                            {
                                var loadRejection = WorldCommandResult.Reject(
                                    WorldCommandRejection.Capacity,
                                    check.Reason ?? $"闸门 {gate.From}→{gate.To} 载荷不可转移。");
                                ledger.Reject(loadRejection);
                                return loadRejection;
                            }

                            break;
                        }

                        case ReservedLiquidTransferOp liquid:
                        {
                            for (var index = 0; index < liquid.Count; index++)
                            {
                                var check = liquid.Source.CheckTransferReservedLiquidTo(
                                    liquid.Target, liquid.Type, liquid.ExecutionId);
                                stepChecks.Add(new ExecutionStepCheck("Precondition", "ReservedLiquidTransferAccepted", check.Accepted,
                                    liquid.Type.ToString(), check.Accepted ? "可转移" : check.Reason ?? "不可转移", check.Reason));
                                if (!check.Accepted)
                                {
                                    var liquidRejection = WorldCommandResult.Reject(
                                        WorldCommandRejection.InvalidState,
                                        check.Reason ?? $"闸门 {gate.From}→{gate.To} 散装液不可转移。");
                                    ledger.Reject(liquidRejection);
                                    return liquidRejection;
                                }

                                reservedDecisions.Add(check.ConsumesReservation);
                            }

                            break;
                        }

                        default:
                            throw new InvalidOperationException(
                                $"闸门转移包含未知的 PrimitiveOp：{op.Kind}。");
                    }
                }

                sourceReservedConsumed = reservedDecisions.Count(value => value);
                ledger.MarkApplying();
                var reservedIndex = 0;
                foreach (var op in expansion.Ops)
                {
                    switch (op)
                    {
                        case JarTransferOp transfer:
                        {
                            var before = transfer.Source.Jars.ToList().IndexOf(transfer.Jar);
                            transfer.Source.ApplyTransferJarTo(transfer.Target, transfer.Jar, scope);
                            var after = transfer.Target.Jars.ToList().IndexOf(transfer.Jar);
                            moves.Add(new JarMove(transfer.Jar, transfer.Jar.Type, before, after));
                            break;
                        }

                        case ReservedLiquidTransferOp liquid:
                        {
                            for (var index = 0; index < liquid.Count; index++)
                            {
                                liquid.Source.ApplyTransferReservedLiquidTo(
                                    liquid.Target,
                                    liquid.Type,
                                    liquid.ExecutionId,
                                    reservedDecisions[reservedIndex++],
                                    scope);
                                liquidMoved++;
                            }

                            break;
                        }

                        default:
                            throw new InvalidOperationException(
                                $"闸门转移包含未知的 PrimitiveOp：{op.Kind}。");
                    }

                    ledger.MarkPrimitiveApplied();
                }

                partial = expansion.Partial;
                var fact = new GateOpenedFact(
                    executionId,
                    gate.GateIndex,
                    moves.Count,
                    requested.Count,
                    partial,
                    expansion.StopReason.ToString());
                scope.AddFact(fact);
                ledger.AddFactDraft(new FactDraft(nameof(GateOpenedFact), fact));
                ledger.MarkApplied();
                return WorldCommandResult.Success();
            },
            logicalActionId: $"execution:{executionId}:gate:{gate.GateIndex}");

        return new GateTransferCommitOutcome(result, moves, liquidMoved, partial, sourceReservedConsumed);
    }
}

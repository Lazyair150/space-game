using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Authority-facing adapter for the Kernel order/swap ports. It delegates preview-fork
/// ownership to <see cref="AuthorityPreviewForks"/> and executes real order actions on the
/// transaction's active domains, resolving skill metadata from the single content catalog.
/// </summary>
internal sealed class AuthorityOrderPort(
    AuthorityPreviewForks forks,
    int maxSchedulerTicks,
    IReadOnlyDictionary<string, SkillDefinition> skills,
    IReadOnlyDictionary<SkillInstanceId, SkillInstance> skillInstances)
    : IOrderActionPort, IPrepSwapEffectPort, IPrepSwapPreviewPort
{
    /// <summary>
    /// The domain set that preview/candidate reads must use: private post-transfer forks when
    /// a preview simulation is in progress, otherwise the confirmed active domains.
    /// </summary>
    public IReadOnlyDictionary<UnitId, CharacterDomain> ActiveDomains => forks.ActiveDomains;

    public int MaxSchedulerTicks { get; } = maxSchedulerTicks;

    public void BeginPreviewSimulation() => forks.BeginSimulation();

    public void EndPreviewSimulation() => forks.EndSimulation();

    public bool OnPrepSwapPreview(UnitId actor, UnitId target)
        => forks.OnPrepSwapPreview(actor, target);

    public bool OnPrepSwapResolved(UnitId actor, UnitId target, int causeEventId)
        => forks.OnPrepSwapResolved(actor, target, causeEventId);

    public OrderActionPreview PreviewOrder(OrderActionRequest request)
        => forks.PreviewOrder(request);

    public OrderActionExecution ExecuteOrder(OrderActionRequest request)
    {
        var domains = forks.ActiveDomains;
        if (!domains.TryGetValue(request.Actor, out var domain))
        {
            return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0)
            {
                FailureReason = "CharacterDomainUnavailable",
            };
        }

        var skill = AuthoritySkillCatalog.ResolveOrderSkill(
            skills, skillInstances, domain, request.OrderId, request.SkillInstanceId, request.SkillOrderInstanceId);
        var result = domain.ExecuteOrderAction(
            new ModuleInstanceId(request.OrderId),
            request.ReadoutVersion,
            Math.Max(1, MaxSchedulerTicks),
            request.CauseEventId);
        if (result.Execution is not { } execution)
        {
            return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0)
            {
                FailureReason = result.Readiness.ToString(),
            };
        }

        return new OrderActionExecution(
            MapOutcome(execution.Outcome),
            execution.DeliveredJars,
            execution.TotalJars,
            execution.EventCount,
            execution.ActualCost)
        {
            Skill = skill,
            Stages = execution.Stages.Select(MapStage).ToArray(),
            FailureReason = execution.Outcome == OrderMacroOutcome.Delivered
                ? null
                : execution.ErrorCode ?? execution.Outcome.ToString(),
        };
    }

    private static OrderStageTransition MapStage(OrderStageObservation stage) => new(
        stage.SchedulerTick,
        MapStageState(stage.State),
        stage.StageIndex,
        stage.StageName,
        stage.StageOk,
        stage.StepCount,
        stage.EventCount,
        stage.DeliveredJars,
        stage.TotalJars,
        stage.ActualCost);

    private static Kernel.OrderStageState MapStageState(Characters.OrderExecutionStageState state) => state switch
    {
        Characters.OrderExecutionStageState.Created => Kernel.OrderStageState.Created,
        Characters.OrderExecutionStageState.Locked => Kernel.OrderStageState.Locked,
        Characters.OrderExecutionStageState.Ready => Kernel.OrderStageState.Ready,
        Characters.OrderExecutionStageState.WaitingBench => Kernel.OrderStageState.WaitingBench,
        Characters.OrderExecutionStageState.Operating => Kernel.OrderStageState.Operating,
        Characters.OrderExecutionStageState.Gate => Kernel.OrderStageState.Gate,
        Characters.OrderExecutionStageState.Delivered => Kernel.OrderStageState.Delivered,
        Characters.OrderExecutionStageState.Aborted => Kernel.OrderStageState.Aborted,
        Characters.OrderExecutionStageState.Failed => Kernel.OrderStageState.Failed,
        Characters.OrderExecutionStageState.Faulted => Kernel.OrderStageState.Faulted,
        _ => Kernel.OrderStageState.Faulted,
    };

    private static OrderActionOutcome MapOutcome(OrderMacroOutcome outcome) => outcome switch
    {
        OrderMacroOutcome.Delivered => OrderActionOutcome.Delivered,
        OrderMacroOutcome.Failed => OrderActionOutcome.Failed,
        OrderMacroOutcome.Aborted => OrderActionOutcome.Aborted,
        OrderMacroOutcome.Faulted => OrderActionOutcome.Faulted,
        OrderMacroOutcome.NotStarted => OrderActionOutcome.NotStarted,
        OrderMacroOutcome.Blocked => OrderActionOutcome.Blocked,
        OrderMacroOutcome.LimitReached => OrderActionOutcome.LimitReached,
        OrderMacroOutcome.Cancelled => OrderActionOutcome.Cancelled,
        _ => OrderActionOutcome.Faulted,
    };
}

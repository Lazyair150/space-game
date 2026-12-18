namespace AtbDuel.Kernel;

/// <summary>Neutral readiness result of an order-action preview/revalidation.</summary>
internal enum OrderActionReadiness
{
    Feasible = 0,
    SelectionRequired = 1,
    NotFound = 2,
    Unavailable = 3,
    Infeasible = 4,
    ReadoutRequired = 5,
    ReadoutStale = 6,
}

/// <summary>Terminal semantics of one order macro (success/fail/abort/fault/cancel/block/limit distinct).</summary>
internal enum OrderActionOutcome
{
    Delivered = 0,
    Failed = 1,
    Aborted = 2,
    Faulted = 3,
    NotStarted = 4,
    Blocked = 5,
    LimitReached = 6,
    Cancelled = 7,
}

internal sealed record OrderActionRequest(UnitId Actor, int OrderId, string ReadoutVersion);

internal sealed record OrderActionPreview(OrderActionReadiness Readiness, int TotalJars, int PlannerCost);

internal sealed record OrderActionExecution(
    OrderActionOutcome Outcome,
    int DeliveredJars,
    int TotalJars,
    int EventCount,
    int ActualCost);

/// <summary>
/// Port from the action pipeline to the authority/character-domain order macro executor.
/// Preview must be pure (no world mutation); Execute runs the macro inside the embedded
/// domain world and reports its terminal outcome. No kernel state is mutated by this port.
/// </summary>
internal interface IOrderActionPort
{
    OrderActionPreview PreviewOrder(OrderActionRequest request);

    OrderActionExecution ExecuteOrder(OrderActionRequest request);
}

/// <summary>
/// Reserved trigger-source categories for assembly/config changes (ADR-0003). The concrete
/// rule list is intentionally undecided (Q4/DG3); this only records provenance on commits.
/// </summary>
internal enum AssemblyChangeTrigger
{
    ExternalCommand = 0,
    ActionEffect = 1,
    PhaseEvent = 2,
}

/// <summary>
/// Optional end-of-tick observer invoked after a successful global tick commit (including
/// during replay). It lets an authority layer drive character-domain production/refresh on
/// the same global tick without the kernel knowing Characters. Observer side effects are
/// outside kernel state/digests and must be deterministic for the fixed command sequence.
/// </summary>
internal interface ITickEndObserver
{
    void OnTickEnded(MatchState state, int worldTick);
}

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

internal sealed record OrderActionRequest(UnitId Actor, int OrderId, string ReadoutVersion)
{
    /// <summary>
    /// Global id of the kernel event that triggered this call (the action step event during
    /// execution). Domain events emitted by the order macro carry it as their causal anchor.
    /// </summary>
    public int? CauseEventId { get; init; }
    public string? SkillInstanceId { get; init; }
    public string? SkillOrderInstanceId { get; init; }
}

/// <summary>
/// Neutral, content-resolved description of the skill bound to one order definition.
/// The port supplies it from the acting unit's own installed order module; the Kernel never
/// resolves content ids and never borrows another unit's skill.
/// </summary>
internal sealed record OrderSkillSpec(
    string SkillId,
    EffectKind EffectKind,
    TargetSide TargetSide,
    TargetMode TargetMode,
    int Range,
    int Value,
    int MaxTargets,
    bool AllowSelf,
    string? SkillInstanceId = null,
    string? SkillOrderInstanceId = null)
{
    public string? DisplayName { get; init; }
    /// <summary>Resolved skill effect level (1..3) selected from the delivered order's total Jar demand.</summary>
    public int Level { get; init; }
    /// <summary>Unified signed effect list for this resolved level (null falls back to legacy single value).</summary>
    public IReadOnlyList<SkillEffectSpec>? Effects { get; init; }
    public AttackDamageProfile? AttackDamageProfile { get; init; }
    public int HitCount { get; init; } = 1;
    public IReadOnlyList<int>? SegmentMultipliersBasisPoints { get; init; }
    public bool CanSelectTargetsBehindUnits { get; init; } = true;
    public TargetingPattern? Pattern { get; init; }
    public string? AttributeGrade { get; init; }

    /// <summary>统一目标选取原型；缺省由旧字段推导。</summary>
    public TargetingPattern Targeting => Pattern
        ?? TargetingPattern.FromLegacy(TargetSide, Range, AllowSelf, CanSelectTargetsBehindUnits);
}

internal sealed record OrderActionPreview(OrderActionReadiness Readiness, int TotalJars, int PlannerCost)
{
    public OrderSkillSpec? Skill { get; init; }
}

/// <summary>Neutral scheduler state reported by one order-macro stage observation.</summary>
internal enum OrderStageState
{
    Created = 0,
    Locked = 1,
    Ready = 2,
    WaitingBench = 3,
    Operating = 4,
    Gate = 5,
    Delivered = 6,
    Aborted = 7,
    Failed = 8,
    Faulted = 9,
}

/// <summary>
/// One stage transition observed at the order-macro boundary and carried back through the
/// order port. The kernel records it as state facts/registry + a fact-owned owner event.
/// </summary>
internal sealed record OrderStageTransition(
    int SchedulerTick,
    OrderStageState State,
    int StageIndex,
    string StageName,
    bool StageOk,
    int StepCount,
    int EventCount,
    int DeliveredJars,
    int TotalJars,
    int ActualCost);

internal sealed record OrderActionExecution(
    OrderActionOutcome Outcome,
    int DeliveredJars,
    int TotalJars,
    int EventCount,
    int ActualCost)
{
    public OrderSkillSpec? Skill { get; init; }

    /// <summary>Owner-visible reason when the macro did not deliver; null for successful delivery.</summary>
    public string? FailureReason { get; init; }

    /// <summary>Ordered stage transitions observed while the macro ran; empty if not reported.</summary>
    public IReadOnlyList<OrderStageTransition>? Stages { get; init; }
}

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
/// Optional synchronous side-effect hook invoked after a real prep.swap has exchanged the two
/// cells. Returning false means the attached event faulted: the already completed swap remains,
/// but no later step in the same plan may execute (ADR-0029).
/// </summary>
internal interface IPrepSwapEffectPort
{
    /// <param name="causeEventId">Global id of the UnitsSwapped event emitted by this step.</param>
    bool OnPrepSwapResolved(UnitId actor, UnitId target, int causeEventId);
}

/// <summary>
/// Optional preview-side probe for the same attached swap event. Preview runs on the kernel's
/// cloned state; the implementation must keep its own backing state isolated and return false
/// only when the event would fault and stop later steps.
/// </summary>
internal interface IPrepSwapPreviewPort
{
    bool OnPrepSwapPreview(UnitId actor, UnitId target);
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
    /// <summary>
    /// Called after a committed tick command; <paramref name="causeEventId"/> is the global id
    /// of that command's TickAdvanced event so domain tick effects can cite their cause.
    /// </summary>
    void OnTickEnded(MatchState state, int worldTick, int? causeEventId);
}

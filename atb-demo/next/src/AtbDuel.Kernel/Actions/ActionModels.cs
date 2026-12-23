namespace AtbDuel.Kernel;

internal enum ActionLockSlot
{
    Prep = 0,
    Combat = 1,
}

internal enum ActionRejectCode
{
    InvalidPhase = 0,
    NotActorsTurn = 1,
    UnknownAction = 2,
    LockAlreadyUsed = 3,
    TargetRequired = 4,
    TargetNotAllowed = 5,
    TargetNotFound = 6,
    TargetDead = 7,
    TargetMustBeAlly = 8,
    TargetMustBeEnemy = 9,
    TargetSelfNotAllowed = 10,
    TargetNotAdjacent = 11,
    TargetOutOfRange = 12,
    ReserveMissing = 13,
    NoCurrentWeapon = 14,
    NoSkillAvailable = 15,
    NoLegalTarget = 16,
    ActorDead = 17,
    CapabilityUnavailable = 18,
    ModuleUnavailable = 19,
    OrderSelectionRequired = 20,
    OrderNotFound = 21,
    OrderUnavailable = 22,
    OrderInfeasible = 23,
    OrderReadoutRequired = 24,
    OrderReadoutStale = 25,
    ActorFrozen = 26,
    TargetFrozen = 27,
}

internal enum PreviewEffectKind
{
    Damage = 0,
    Heal = 1,
    Swap = 2,
    SwitchWeapon = 3,
    WeaponConsumed = 4,
    RandomChoice = 5,
    OrderAction = 6,
    Move = 7,
}

internal sealed record PreviewEffect(
    PreviewEffectKind Kind,
    UnitId? Unit = null,
    UnitId? OtherUnit = null,
    int? Value = null,
    int? CandidateCount = null);

internal sealed record ActionReject(ActionRejectCode Code, int StepIndex = -1, UnitId? Target = null);

internal readonly record struct PlanStep(
    string ActionId,
    UnitId? TargetUnitId = null,
    int? OptionId = null,
    string? OptionVersion = null,
    string? SkillInstanceId = null,
    string? SkillOrderPlanId = null,
    string? TargetPositionId = null);

internal sealed class KernelPlan
{
    public KernelPlan(IReadOnlyList<PlanStep>? steps = null)
    {
        Steps = steps is null ? [] : steps.ToArray();
    }

    public IReadOnlyList<PlanStep> Steps { get; }

    public static KernelPlan Empty => new();
}

internal sealed record ActionStepPreview(
    int StepIndex,
    string ActionId,
    ActionLockSlot? LockSlot,
    ActionReject? Reject,
    IReadOnlyList<PreviewEffect> Effects);

internal sealed record PlanPreview(
    bool Accepted,
    ActionReject? Reject,
    IReadOnlyList<ActionStepPreview> Steps);

internal readonly record struct PlanSubmission(bool Accepted, ActionReject? Reject);

internal sealed record ActionStepOutcome(
    int StepIndex,
    string ActionId,
    ActionLockSlot LockSlot,
    bool Executed,
    ActionRejectCode? SkipReason);

internal interface IActionDefinition
{
    string ActionId { get; }
    ActionLockSlot LockSlot { get; }

    /// <summary>Optional capability gate; unavailable capability rejects/skips the step before legality.</summary>
    string? RequiredCapability => null;

    /// <summary>Optional module-kind gate; unavailable module rejects/skips the step before legality.</summary>
    string? RequiredModuleKind => null;

    /// <summary>Pure legality check on the current state; shared by preview and resolution.</summary>
    ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step);

    /// <summary>
    /// Applies the action. In preview mode (<see cref="ActionContext.IsPreview"/>) it must not
    /// emit kernel events or access RNG; it records effects through the context helpers instead.
    /// </summary>
    void Resolve(ActionContext ctx, UnitState actor, PlanStep step);
}

internal sealed class ActionRegistry
{
    private readonly Dictionary<string, IActionDefinition> _definitions;

    public ActionRegistry(IEnumerable<IActionDefinition> definitions)
    {
        _definitions = new Dictionary<string, IActionDefinition>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (!_definitions.TryAdd(definition.ActionId, definition))
            {
                throw new ArgumentException("Duplicate action id: " + definition.ActionId);
            }
        }
    }

    public static ActionRegistry Default { get; } = new(BaselineActions.CreateAll());

    public IReadOnlyCollection<IActionDefinition> Definitions => _definitions.Values;

    public bool TryGet(string actionId, out IActionDefinition definition)
    {
        // The former raw order action is an input alias only. Both legacy and current clients
        // enter the same resource-backed skill action implementation.
        if (string.Equals(actionId, BaselineActions.CombatOrder, StringComparison.Ordinal))
            actionId = BaselineActions.CombatUseSkill;
        return _definitions.TryGetValue(actionId, out definition!);
    }

    public ActionRegistry With(IActionDefinition definition)
        => new(_definitions.Values.Append(definition));
}

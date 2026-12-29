namespace AtbDuel.Contracts;

public enum ActionLockSlot
{
    Prep = 0,
    Combat = 1,
}

public enum ActionRejectCode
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
    PatternOutOfReach = 28,
    PatternOutOfBounds = 29,
}

public enum PreviewEffectKind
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

/// <summary>One selected operation inside an action plan; the list order is execution order.</summary>
public sealed record ActionPlanStep
{
    public required string ActionId { get; init; }
    public int? TargetUnitId { get; init; }
    /// <summary>Stable battlefield position targeted by a position exchange or move.</summary>
    public string? TargetPositionId { get; init; }

    /// <summary>Opaque action-specific selection (for example an order instance id).</summary>
    public int? OptionId { get; init; }

    /// <summary>Stable identity of the owned skill instance selected by combat.use_skill.</summary>
    public string? SkillInstanceId { get; init; }

    /// <summary>Stable identity of the order instance owned by that skill instance.</summary>
    public string? SkillOrderInstanceId { get; init; }

    /// <summary>Opaque authority/readout token required by resource-backed skill actions.</summary>
    public string? OptionVersion { get; init; }
}

/// <summary>Pure action intent submitted for the pending actor.</summary>
public sealed record ActionPlan
{
    public required IReadOnlyList<ActionPlanStep> Steps { get; init; }
}

public sealed record ActionReject
{
    public required ActionRejectCode Code { get; init; }
    public int StepIndex { get; init; } = -1;
    public int? TargetUnitId { get; init; }
}

public sealed record PreviewEffect
{
    public required PreviewEffectKind Kind { get; init; }
    public int? UnitId { get; init; }
    public int? OtherUnitId { get; init; }
    public int? Value { get; init; }
    public int? CandidateCount { get; init; }
}

public sealed record ActionStepPreview
{
    public required int StepIndex { get; init; }
    public required string ActionId { get; init; }
    public ActionLockSlot? LockSlot { get; init; }
    public ActionReject? Reject { get; init; }
    public required IReadOnlyList<PreviewEffect> Effects { get; init; }
}

public sealed record PlanPreview
{
    public required bool Accepted { get; init; }
    public ActionReject? Reject { get; init; }
    public required IReadOnlyList<ActionStepPreview> Steps { get; init; }
}

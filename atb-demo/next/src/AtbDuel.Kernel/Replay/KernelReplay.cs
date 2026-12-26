namespace AtbDuel.Kernel;

/// <summary>
/// Code-backed ruleset identity supplied by the caller. Replays record only the id;
/// the same policies and action registry must be provided when rebuilding.
/// </summary>
internal sealed record KernelRuleset(
    string Id,
    TimingPolicySet Policies,
    ActionRegistry Actions,
    CapabilityRegistry? Capabilities = null,
    ModuleKindRegistry? Modules = null,
    IOrderActionPort? OrderActions = null,
    ITickEndObserver? TickEndObserver = null,
    BattlefieldLayout? Battlefield = null,
    PhaseGraphLayout? PhaseGraph = null,
    VisibilityLayout? Visibility = null,
    RuleSetLayout? Rules = null)
{
    public const string BaselineId = "atb-duel.kernel.r1";

    public static KernelRuleset Baseline { get; } = new(BaselineId, TimingPolicySet.Default, ActionRegistry.Default);

    public CapabilityRegistry EffectiveCapabilities => Capabilities ?? CapabilityRegistry.Baseline;

    public ModuleKindRegistry EffectiveModules => Modules ?? ModuleKindRegistry.Empty;

    /// <summary>Ruleset battlefield the rebuilt match must run on; null means the default arena.</summary>
    public BattlefieldLayout EffectiveBattlefield => Battlefield ?? BattlefieldLayout.Default;

    /// <summary>Ruleset phase graph the rebuilt match must run on; null means the standard graph.</summary>
    public PhaseGraphLayout EffectivePhaseGraph => PhaseGraph ?? PhaseGraphLayout.Default;

    /// <summary>Ruleset visibility concept the rebuilt match must run on; null means the standard disclosure rules.</summary>
    public VisibilityLayout EffectiveVisibility => Visibility ?? VisibilityLayout.Default;

    /// <summary>Ruleset strategies the rebuilt match must run on; null means the standard rule set.</summary>
    public RuleSetLayout EffectiveRuleSet => Rules ?? RuleSetLayout.Default;
}

/// <summary>Stable, match-local identity of one accepted kernel operation.</summary>
internal readonly record struct OperationId
{
    public OperationId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Operation id is required.", nameof(value));
        Value = value;
    }

    public string Value { get; }
}

/// <summary>Stable command identifiers stored in the authoritative command log.</summary>
internal static class KernelCommandIds
{
    public const string BeginBattle = "beginBattle";
    public const string AdvanceTick = "advanceTick";
    public const string SubmitPlan = "submitPlan";
    public const string Kill = "kill";
    public const string RescheduleTarget = "rescheduleTarget";
    public const string CommitAssemblyChange = "commitAssemblyChange";
    public const string RegisterOrderAbility = "registerOrderAbility";
    public const string SetFrozen = "setFrozen";
}

/// <summary>One accepted kernel command. Rejected commands never enter the log.</summary>
internal sealed record KernelCommandRecord(
    string CommandId,
    KernelPlan? Plan = null,
    UnitId? UnitId = null,
    int? NewTarget = null,
    AssemblyChangeTrigger? AssemblyTrigger = null,
    int? OrderId = null,
    bool? Frozen = null,
    OperationId? RootOperationId = null);

/// <summary>
/// Self-contained authoritative replay log: initial configuration, accepted commands,
/// and digests that make version/config/result drift fail structurally.
/// Contains hidden facts (for example reserve weapons); it is not a public projection.
/// </summary>
internal sealed record ReplayLog
{
    public const int CurrentFormatVersion = 1;

    public required int FormatVersion { get; init; }
    public required string RulesetId { get; init; }
    public required ulong Seed { get; init; }
    public required IReadOnlyList<UnitSeed> Units { get; init; }
    public required IReadOnlyDictionary<string, SkillProfile> Skills { get; init; }
    public required IReadOnlyList<KernelCommandRecord> Commands { get; init; }
    public required string ConfigurationDigest { get; init; }
    public required long FinalRevision { get; init; }
    public required string FinalDigest { get; init; }
    /// <summary>Battlefield environment concept the match ran on; replay rebuilds the same layout.</summary>
    public BattlefieldLayout Battlefield { get; init; } = BattlefieldLayout.Default;
    /// <summary>Phase graph environment concept the match ran on; replay rebuilds the same stage structure.</summary>
    public PhaseGraphLayout PhaseGraph { get; init; } = PhaseGraphLayout.Default;
    /// <summary>Visibility environment concept the match ran on; replay rebuilds the same disclosure rules.</summary>
    public VisibilityLayout Visibility { get; init; } = VisibilityLayout.Default;
    /// <summary>Rule strategies the match ran on; replay rebuilds the same outcome/settlement/movement rules.</summary>
    public RuleSetLayout Rules { get; init; } = RuleSetLayout.Default;
}

internal enum ReplayFailureCode
{
    UnsupportedFormat = 0,
    RulesetMismatch = 1,
    ConfigurationMismatch = 2,
    UnsupportedCommand = 3,
    MalformedCommand = 4,
    CommandRejected = 5,
    FinalRevisionMismatch = 6,
    FinalDigestMismatch = 7,
    MalformedLog = 8,
}

internal sealed record ReplayFailure(ReplayFailureCode Code, int CommandIndex = -1, string? Detail = null);

internal sealed record ReplayResult(bool Ok, KernelMatch? Match, ReplayFailure? Failure)
{
    public static ReplayResult Success(KernelMatch match) => new(true, match, null);

    public static ReplayResult Fail(ReplayFailureCode code, int commandIndex = -1, string? detail = null)
        => new(false, null, new ReplayFailure(code, commandIndex, detail));
}

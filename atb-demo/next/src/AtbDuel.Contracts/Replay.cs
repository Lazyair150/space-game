namespace AtbDuel.Contracts;

/// <summary>Stable command identifiers stored in replay command logs.</summary>
public static class ReplayCommandIds
{
    public const string BeginBattle = "beginBattle";
    public const string AdvanceTick = "advanceTick";
    public const string SubmitPlan = "submitPlan";
    public const string Kill = "kill";
    public const string RescheduleTarget = "rescheduleTarget";
    public const string CommitAssemblyChange = "commitAssemblyChange";
}

/// <summary>Structured reasons an authoritative replay log may be rejected.</summary>
public enum ReplayFailureCode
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

/// <summary>
/// Authoritative replay metadata. Contains digests and identity, not hidden payloads;
/// any client-facing replay projection must still pass information classification.
/// </summary>
public sealed record ReplayHeader
{
    public required string ApiVersion { get; init; }
    public required int FormatVersion { get; init; }
    public required string RulesetId { get; init; }
    public required string ConfigurationDigest { get; init; }
    public required long FinalRevision { get; init; }
    public required string FinalDigest { get; init; }
    public required int CommandCount { get; init; }
}

/// <summary>One accepted command in a replay log. Rejected commands are never logged.</summary>
public sealed record ReplayCommand
{
    public required string CommandId { get; init; }
    public ActionPlan? Plan { get; init; }
    public int? UnitId { get; init; }
    public int? NewTarget { get; init; }
    public int? AssemblyTrigger { get; init; }
}

public sealed record ReplayFailure
{
    public required ReplayFailureCode Code { get; init; }
    public int CommandIndex { get; init; } = -1;
    public string? Detail { get; init; }
}

public sealed record ReplayValidation
{
    public required bool Accepted { get; init; }
    public ReplayFailure? Failure { get; init; }
}

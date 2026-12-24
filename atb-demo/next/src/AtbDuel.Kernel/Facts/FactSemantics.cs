namespace AtbDuel.Kernel;

/// <summary>
/// G1 fact-owned projection semantics (ADR 18). A fact declares WHO may see it; the
/// authority projector is a generic distributor that reads this declaration. Kernel-only
/// types and primitives only — no Contracts reference (Kernel.csproj has zero references).
/// </summary>
internal enum FactAudience
{
    /// <summary>Default: only the owning player's stream receives the fact.</summary>
    Owner = 0,

    /// <summary>All viewer streams receive the fact (public battlefield change).</summary>
    Public = 1,

    /// <summary>No viewer stream receives the fact (raw RNG / kernel-only); never a sequence gap.</summary>
    AuthorityOnly = 2,
}

/// <summary>
/// Neutral event kind. Values map one-to-one onto Contracts.ProjectedEventKind (0..20);
/// Unknown produces no viewer event. Kept in Kernel so facts never reference Contracts.
/// </summary>
internal enum FactKind
{
    Unknown = -1,
    RoundStarted = 0,
    TickAdvanced = 1,
    ReadySelected = 2,
    PendingCancelled = 3,
    ActionConsumed = 4,
    ActionStepExecuted = 5,
    ActionSkipped = 6,
    DamageDealt = 7,
    Healed = 8,
    UnitDied = 9,
    UnitsSwapped = 10,
    WeaponSwitched = 11,
    WeaponConsumed = 12,
    OrderActionResolved = 13,
    AssemblyChanged = 14,
    RoundEnded = 15,
    UnitRemoved = 16,
    UnitAdvanced = 17,
    GameEnded = 18,
    OrderStageReached = 19,
    UnitMoved = 20,
}

/// <summary>
/// Neutral field bundle for one projected fact: Kernel-native ids and primitives only.
/// The authority projector mechanically maps these onto Contracts.ProjectedEvent, translating
/// WeaponInstanceId to its string id via session context. Keeping ids as Kernel types means
/// the fact declares semantics without depending on the projection layer.
/// </summary>
internal readonly record struct FactFields(
    int? UnitId = null,
    int? TargetUnitId = null,
    int? Amount = null,
    int? BeforeHp = null,
    int? AfterHp = null,
    int? FromCell = null,
    int? ToCell = null,
    int? Round = null,
    int? WorldTick = null,
    int? FromVersion = null,
    int? ToVersion = null,
    string? ActionId = null,
    int? RejectCode = null,
    string? Outcome = null,
    WeaponInstanceId? Weapon = null,
    WeaponInstanceId? OtherWeapon = null,
    string? Detail = null,
    int? OrderId = null,
    int? DeliveredJars = null,
    int? TotalJars = null,
    int? EventCount = null,
    int? ActualCost = null,
    int? SchedulerTick = null,
    int? StageIndex = null,
    string? StageName = null,
    bool? StageOk = null,
    string? SkillInstanceId = null,
    string? SkillOrderInstanceId = null);

/// <summary>
/// The projection semantics a kernel fact declares about itself: its kind, audience, the
/// owner unit (for owner-scoped visibility), the public field set and the extra fields that
/// only the owner may see. The projector never branches on the concrete event type.
/// </summary>
internal readonly record struct FactDescription(
    FactKind Kind,
    FactAudience Audience,
    UnitId? Owner,
    FactFields Public,
    FactFields OwnerExtra);

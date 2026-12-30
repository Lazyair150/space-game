using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>Transport-agnostic request from the local page: only the intent payload, never a revision or slot.</summary>
public sealed class HostIntentRequest
{
    public IntentKind Kind { get; init; }
    public ActionPlan? Plan { get; init; }
    public int? UnitId { get; init; }
    public int? NewTarget { get; init; }

    /// <summary>Client-supplied idempotency key for the accepted intent command.</summary>
    public string? CommandId { get; init; }
}

/// <summary>Host-side receipt binding an accepted intent command to its authoritative acknowledgement.</summary>
internal sealed record HostIntentReceipt(PlayerSide Seat, string Fingerprint, IntentAck Ack)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    public static string Of(PlayerSide seat, HostIntentRequest request)
        => JsonSerializer.Serialize(
            new { seat, request.Kind, request.Plan, request.UnitId, request.NewTarget },
            Options);
}

public sealed class HostNewGameRequest
{
    public ulong? Seed { get; init; }
}

/// <summary>The local page's draft commands. Identity and authority-specific values stay on the Host.</summary>
public enum HostDraftOperation
{
    Open = 0,
    AppendStep = 1,
    Rollback = 2,
    Cancel = 3,
    Confirm = 4,
    View = 5,
}

/// <summary>
/// Host-local draft rejection labels. Authority rule rejections keep their names; malformed
/// local requests and an empty confirmation are rejected before calling the Authority.
/// </summary>
public enum HostDraftRejectCode
{
    SessionNotActive = 0,
    NoPendingActor = 1,
    NotYourTurn = 2,
    DraftNotOpen = 3,
    DraftNotOwned = 4,
    InvalidDepth = 5,
    MalformedStep = 6,
    SeatNotBound = 7,
    MalformedRequest = 8,
    EmptyDraft = 9,
}

/// <summary>
/// Owner-shaped request for the local draft surface. The host supplies the bound seat and the
/// confirmation intent id / public expected revision; the browser never supplies authority
/// identity or a revision.
/// </summary>
public sealed class HostDraftRequest
{
    public HostDraftOperation? Operation { get; init; }
    public string? DraftId { get; init; }
    public ActionPlanStep? Step { get; init; }
    public int? Depth { get; init; }
}

/// <summary>The local preparation surface's commands. The browser never names a seat or viewer.</summary>
public enum HostPreparationOperation
{
    SetSlot = 0,
    ClearSlot = 1,
    Lock = 2,
    BeginBattle = 3,
    SetPosition = 4,
    ConfigureSkillOrders = 5,
}

/// <summary>Viewer-scoped read-only replay export. There is deliberately no import/restore API.</summary>
public sealed record HostReplayExportDto(
    string Format,
    bool ReadOnly,
    string ApiVersion,
    string ContentVersion,
    ProjectedReplay Replay,
    HostReplayContextDto Context);

/// <summary>Viewer-safe concept signatures and graph declarations that explain a projected replay.</summary>
public sealed record HostReplayContextDto(
    HostConceptStateDto Concepts,
    string ConfigurationDigest,
    IReadOnlyList<string> PhaseTrace,
    IReadOnlyList<string> PreparationTrace,
    IReadOnlyList<HostConceptDescriptor> ConceptCatalog,
    string PhaseGraphId,
    IReadOnlyList<HostReplayPhaseNodeDto> PhaseNodes,
    IReadOnlyList<HostReplayPhaseTransitionDto> PhaseTransitions,
    string PreparationProtocolId,
    IReadOnlyList<HostReplayProtocolNodeDto> PreparationNodes,
    IReadOnlyList<HostReplayProtocolTransitionDto> PreparationTransitions);

public sealed record HostReplayPhaseNodeDto(string Id, string Name, IReadOnlyList<string> Capabilities);
public sealed record HostReplayPhaseTransitionDto(string FromPhaseId, string ToPhaseId, string Trigger);
public sealed record HostReplayProtocolNodeDto(string Id, IReadOnlyList<string> Capabilities);
public sealed record HostReplayProtocolTransitionDto(string From, string To, string Trigger);

/// <summary>
/// Host-owned accepted-command transcript for replay import/export. It carries no projection
/// state, only the seed plus the accepted preparation commands, handoffs and intents; import
/// replays them through the same public Authority pipeline and verifies the final kernel digest.
/// The read-only projected replay stays on GET /api/replay.
/// </summary>
public sealed record HostTranscriptDto(
    string Format,
    string ApiVersion,
    string ContentVersion,
    string ContentHash,
    ulong Seed,
    bool HotSeat,
    IReadOnlyList<HostTranscriptOperation> Operations,
    string Digest);

public sealed record HostTranscriptOperation(
    string Op,
    int? SlotIndex = null,
    PreparationSlotSelection? Selection = null,
    int? Cell = null,
    PlayerSide? Seat = null,
    IntentKind? Kind = null,
    ActionPlan? Plan = null,
    int? UnitId = null,
    int? NewTarget = null,
    string? SkillInstanceId = null,
    IReadOnlyList<SkillOrderInstance>? SkillOrders = null,
    IReadOnlyDictionary<string, string>? Concepts = null,
    string? CharacterInstanceId = null,
    string? CharacterRoleId = null,
    string? CharacterName = null,
    PlayerSide? FromSeat = null,
    PlayerSide? ToSeat = null,
    string? SourceCharacterInstanceId = null,
    string? TargetCharacterInstanceId = null,
    SkillInstance? SkillInstance = null,
    CharacterInstanceProfile? CharacterProfile = null,
    CharacterInstanceProfile? PreviousCharacterProfile = null,
    string? WeaponInstanceId = null,
    string? WeaponDefinitionId = null,
    IReadOnlyList<string?>? WeaponSkillSlotInstanceIds = null,
    WeaponInstanceProfile? WeaponProfile = null,
    WeaponInstanceProfile? PreviousWeaponProfile = null,
    string? ArmorInstanceId = null,
    string? ArmorDefinitionId = null,
    ArmorInstanceProfile? ArmorProfile = null,
    ArmorInstanceProfile? PreviousArmorProfile = null);

public sealed class HostCharacterCreateRequest
{
    public long? Revision { get; init; }
    public string RoleId { get; init; } = "";
    public string? Name { get; init; }
}

public sealed class HostCharacterTransferRequest
{
    public long? Revision { get; init; }
    public string CharacterInstanceId { get; init; } = "";
}

public sealed class HostCharacterProfileUpdateRequest
{
    public long? Revision { get; init; }
    public string CharacterInstanceId { get; init; } = "";
    public CharacterInstanceProfile? Profile { get; init; }
}

public sealed class HostWeaponInstanceCreateRequest
{
    public long? Revision { get; init; }
    public string DefinitionId { get; init; } = "";
}

public sealed class HostWeaponInstanceDeleteRequest
{
    public long? Revision { get; init; }
    public string WeaponInstanceId { get; init; } = "";
}

public sealed class HostWeaponProfileUpdateRequest
{
    public long? Revision { get; init; }
    public string WeaponInstanceId { get; init; } = "";
    public WeaponInstanceProfile? Profile { get; init; }
}

public sealed record HostOwnedWeaponDto(
    string InstanceId,
    string DefinitionId,
    string Name,
    string Category,
    int SkillSlotCapacity,
    IReadOnlyList<string> SkillInstanceIds,
    WeaponInstanceProfile? Profile = null);

public sealed class HostArmorInstanceCreateRequest
{
    public long? Revision { get; init; }
    public string DefinitionId { get; init; } = "";
}

public sealed class HostArmorInstanceDeleteRequest
{
    public long? Revision { get; init; }
    public string ArmorInstanceId { get; init; } = "";
}

public sealed class HostArmorProfileUpdateRequest
{
    public long? Revision { get; init; }
    public string ArmorInstanceId { get; init; } = "";
    public ArmorInstanceProfile? Profile { get; init; }
}

public sealed record HostOwnedArmorDto(
    string InstanceId,
    string DefinitionId,
    string Name,
    ArmorInstanceProfile? Profile = null);

public sealed class HostSkillInstanceCreateRequest
{
    public long? Revision { get; init; }
    // Skill creation is seat-scoped. Kept optional for older clients; never used as an owner key.
    public string? CharacterInstanceId { get; init; }
    public string DefinitionId { get; init; } = "";
}

public sealed class HostSkillInstanceDeleteRequest
{
    public long? Revision { get; init; }
    // Skill deletion is seat-scoped. Kept optional for older clients.
    public string? CharacterInstanceId { get; init; }
    public string SkillInstanceId { get; init; } = "";
}

/// <summary>
/// 统一写命令响应。修订过期是「输掉版本竞争」而不是请求错误，因此它不是异常：
/// 命令以 HTTP 200 返回明确的拒绝码和最新状态投影，让客户端保留未保存的编辑内容
/// 并用当前修订号重试。真正的错误按性质分层：请求契约 400、业务冲突 409、
/// 未知异常 500。
/// </summary>
public sealed record HostWriteResponse(
    bool Accepted,
    string? Reject,
    HostStateDto State)
{
    /// <summary>修订过期的拒绝码；与 HTTP 错误码分离。</summary>
    public const string StaleRevision = "StaleRevision";
}

public sealed record HostCharacterTransferResponse(
    bool Accepted,
    string? Reject,
    HostStateDto State);

public sealed record HostOwnedCharacterDto(
    string CharacterInstanceId,
    string Name,
    string RoleId,
    string RoleName,
    PreparationSlotSelection? Loadout,
    CharacterInstanceProfile? Profile = null);

public sealed record HostCharacterCollectionDto(
    PlayerSide Owner,
    IReadOnlyList<HostOwnedCharacterDto> Characters,
    IReadOnlyList<HostOwnedWeaponDto>? Weapons = null,
    string? ArchiveWarning = null,
    IReadOnlyList<HostOwnedArmorDto>? Armors = null);

public sealed class HostPreparationRequest
{
    public HostPreparationOperation? Operation { get; init; }
    public long? Revision { get; init; }
    public int? SlotIndex { get; init; }
    public int? Cell { get; init; }
    public PreparationSlotSelection? Selection { get; init; }
    public string? SkillInstanceId { get; init; }
    public IReadOnlyList<SkillOrderInstance>? SkillOrders { get; init; }
}

public sealed record HostPreparationDto(
    PreparationView View,
    IReadOnlyList<RoleCoreDefinition> Roles,
    IReadOnlyList<WeaponDefinition> Weapons,
    IReadOnlyList<WeaponCategoryDefinition> WeaponCategories,
    IReadOnlyList<SkillDefinition> Skills,
    IReadOnlyList<ProducerModuleDefinition> Producers,
    IReadOnlyList<WorkbenchModuleDefinition> Workbenches,
    IReadOnlyList<OrderModuleDefinition> Orders,
    IReadOnlyList<HostShapeDto> Shapes,
    IReadOnlyList<ArmorDefinition>? Armors = null);

public sealed record HostShapeDto(string Id, string Name);

public sealed record HostPreparationResponse(
    HostPreparationOperation Operation,
    bool Accepted,
    PreparationRejectCode Reject,
    IntentAck? Ack,
    HostStateDto State);

public sealed record HostStateDto(
    PlayerView? View,
    IReadOnlyList<ProjectedEvent> Events,
    bool AwaitingHuman,
    ulong Seed,
    string? AiNote,
    string? ReplayDigest,
    ActionDraftProjection? Draft = null,
    HostPreparationDto? Preparation = null,
    IReadOnlyList<AuthorityActionCandidate>? AvailableActions = null,
    PlanPreview? PlanPreview = null,
    bool HotSeat = false,
    PlayerSide? ActiveSeat = null,
    PlayerSide? PendingSeat = null,
    HostTelemetryDto? Telemetry = null,
    HostCharacterCollectionDto? CharacterCollection = null,
    HostConceptStateDto? Concepts = null,
    AuthorityTargetingExplanation? TargetingExplanation = null);

public sealed record HostTelemetryDto(ViewerScope Viewer, long PublicRevision, int EventCount, int RoundCount, int TickCount, int ReadySelections, int ActionStepsExecuted, int ActionStepsSkipped, int DamageEvents, int HealingEvents, int Deaths, int Swaps, int WeaponSwitches, int WeaponConsumptions, int OrderActions, int OrderActionsDelivered, int AssemblyChanges, IReadOnlyDictionary<string, int> EventsByKind, IReadOnlyDictionary<string, int> ActionsByKind, IReadOnlyDictionary<string, int> OrderOutcomes);

public sealed record HostIntentResponse(IntentAck Ack, HostStateDto State);

public sealed record HostDraftResponse(
    HostDraftOperation Operation,
    bool Accepted,
    HostDraftRejectCode? Reject,
    ActionReject? ActionReject,
    IntentAck? Ack,
    HostStateDto State);

public sealed record HostMetaDto(
    string ApiVersion,
    string Title,
    string Scenario,
    string Note,
    HostContentMetaDto Content,
    bool HotSeat = false,
    HostCatalogDto? Catalog = null,
    IReadOnlyList<HostConceptDescriptor>? Concepts = null);

public sealed record HostCatalogDto(
    IReadOnlyList<HostCatalogWeaponDto> Weapons,
    IReadOnlyList<HostCatalogSkillDto> Skills,
    IReadOnlyList<HostCatalogRoleDto> Roles);

public sealed record HostCatalogWeaponDto(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int DamagePerHit,
    int Range,
    string TargetMode,
    int TickModifier,
    int SkillSlotCapacity,
    string AttackKind = "Physical",
    IReadOnlyList<HostCatalogDamageComponentDto>? DamagePanel = null,
    int PhysicalCoefficientBasisPoints = 0,
    int MagicCoefficientBasisPoints = 0,
    string? AttributeGrade = null,
    int AttributeCoefficientBasisPoints = 0,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null,
    bool HitCountInheritedFromCategory = false,
    bool SegmentMultipliersInheritedFromCategory = false,
    bool CanSelectTargetsBehindUnits = true,
    int PatternWidth = 1,
    string Affected = "Enemy",
    bool RequiresOccupant = true,
    string Blocker = "None",
    bool CenterAnchored = false);

public sealed record HostCatalogDamageComponentDto(string Channel, int Amount);

public sealed record HostCatalogSkillEffectDto(string? Channel, int Amount);

public sealed record HostCatalogSkillLevelDto(
    int Level,
    int MinimumTotalJars,
    int Value,
    int MaxTargets,
    int Range,
    string Effect,
    string TargetSide,
    string TargetMode,
    bool AllowSelf,
    IReadOnlyList<HostCatalogSkillEffectDto>? Effects = null,
    string? AttackKind = null,
    string? AttributeGrade = null,
    int AttributeCoefficientBasisPoints = 0,
    int HitCount = 1,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null,
    bool CanSelectTargetsBehindUnits = true,
    int PatternWidth = 1,
    string Affected = "Enemy",
    bool RequiresOccupant = true,
    string Blocker = "None",
    bool CenterAnchored = false);

public sealed record HostCatalogSkillDto(
    string Id,
    string Name,
    string Category,
    string Kind,
    string? Note,
    IReadOnlyList<HostCatalogSkillLevelDto> PowerTiers,
    IReadOnlyList<string>? ExclusiveRoleIds = null);

public sealed record HostCatalogRoleDto(string Id, string Name);

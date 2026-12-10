namespace FpsWorld;

public sealed record SkillTargetDto(double X, double Y, double OriginX, double OriginY);

public sealed record StartSkillResult(bool Started, string Message, GameStateDto State);

/// <summary>一条订单需求：形状 × 液性 × 件数。液性用「空/阴/阳」，不是元素标签。</summary>
public sealed record SkillDemandDto(string Shape, string Liquid, int Count);

/// <summary>
/// 战斗 HUD 的一张技能订单投影。<see cref="PredictedCost"/> 是预览给出的逻辑代价（预测，界面标「预计」）；
/// <see cref="ActualCost"/> 是执行已发生事件的代价合计（事实，界面标「实际」）。两者是两套口径，
/// 不得互相冒充（ADR-0008 V8）。
/// </summary>
public sealed record SkillStateDto(
    string Id,
    string Name,
    string Description,
    bool Feasible,
    bool Running,
    string? ExecutionState,
    int StepCount,
    int EventCount,
    IReadOnlyList<string> Missing,
    int Radius,
    int Width,
    int Length,
    int Damage,
    bool Unlocked = true,
    string Tier = "Low",
    string Polarity = "Neutral",
    string PrimaryShape = "",
    int TotalJars = 0,
    int PredictedCost = 0,
    int ActualCost = 0,
    IReadOnlyList<SkillDemandDto>? Demand = null,
    string EffectKind = "Circle",
    int FanCount = 0,
    int SlowPercent = 0,
    int DurationTicks = 0);

public sealed record FlowFrameDto(
    long Id,
    int Tick,
    string Kind,
    string SkillId,
    string Label,
    int WorldVersion,
    int ResourceJarCount,
    string ResourceLiquidType,
    int ResourceLiquidCount,
    int AvailableResourceLiquid,
    int MainJarCount,
    int MainOccupiedJarCount,
    int MainStoredLiquid,
    int MainAvailableLiquid,
    int MainReservedLiquid,
    int MainQueueCount,
    int SecondaryJarCount,
    int SecondaryStoredLiquid,
    string? ExecutionState,
    bool? MonitorFeasible,
    long? CommitId = null,
    string? Transition = null,
    int? ExecutionId = null,
    IReadOnlyList<string>? Facts = null,
    IReadOnlyList<FlowZoneSnapshotDto>? Zones = null,
    bool SnapshotCaptureFailed = false,
    IReadOnlyList<FlowJarSnapshotDto>? DeliveredJars = null,
    IReadOnlyList<ResourceLiquidStateDto>? ResourceLiquids = null,
    bool IsLaunched = false,
    string CharacterId = "ranger-01",
    string ActiveLiquidType = "Yang",
    IReadOnlyList<string>? SkillSlotAssignments = null,
    string? LoadoutFingerprint = null);

public sealed record FlowZoneSnapshotDto(
    string Id,
    string Name,
    int JarCapacity,
    int LiquidCapacity,
    string LiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    int JarCount,
    IReadOnlyList<FlowJarSnapshotDto> Jars,
    IReadOnlyList<FlowReservationSnapshotDto> LiquidReservations,
    FlowWorkbenchSnapshotDto? Workbench,
    int ZoneVersion,
    IReadOnlyList<ResourceLiquidStateDto>? LiquidStocks = null);

public sealed record FlowJarSnapshotDto(string JarId, int Position, string Shape, string Liquid, int? ExecutionId, string Element);
public sealed record FlowReservationSnapshotDto(int ExecutionId, int Count);
public sealed record FlowQueueEntrySnapshotDto(int ExecutionId, string Operation, string JarShape, string JarLiquid, int? JarExecutionId);
public sealed record FlowWorkbenchSnapshotDto(
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<string> AcceptedLiquids,
    IReadOnlyList<FlowQueueEntrySnapshotDto> Queue,
    int PendingResultCount,
    long QueueVersion);

public sealed record GameEventDto(
    long Id,
    int Tick,
    string Kind,
    string SkillId,
    string Label,
    double X,
    double Y,
    int Radius,
    int Width,
    int Length,
    int Damage,
    double OriginX,
    double OriginY,
    int DurationTicks = 0,
    string? Element = null);

public sealed record ActiveSkillEffectDto(
    long Id,
    long ReleaseEventId,
    string SkillId,
    int RemainingTicks,
    int DurationTicks,
    double X,
    double Y,
    int Radius,
    int Width,
    int Length,
    int Damage,
    double OriginX,
    double OriginY,
    string Element);

public sealed record SchedulerStateDto(
    int Events,
    int Waiting,
    int Pumped,
    bool Blocked,
    IReadOnlyList<string> BlockReasons);

public sealed record WorkbenchChangeResult(bool Accepted, string Message, GameStateDto State);

public sealed record ResourceTransferResult(bool Accepted, string Message, GameStateDto State);

public sealed record ResourceJarStateDto(int Index, string JarId, string Type, bool Occupied, string Element, string Shape = "", string Liquid = "Empty");
public sealed record ResourceLiquidStateDto(string Type, int Count, int ReservedCount, int AvailableCount);

public sealed record WorkbenchSlotStateDto(
    string Id,
    string Name,
    string State,
    int Generation,
    string? WorkbenchId);

public sealed record WorkbenchStateDto(
    string Id,
    string CatalogId,
    string Name,
    string Description,
    string? SlotId,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<string> AcceptedLiquids,
    int JarCapacity,
    int LiquidCapacity,
    string StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int JarCount,
    int QueueCount);

public sealed record GameStateDto(
    int Tick,
    IReadOnlyList<string> InnateAttributes,
    int WorldVersion,
    int FreeJars,
    int ReservedJars,
    int StoredLiquid,
    int AvailableLiquid,
    string ResourceLiquidType,
    int ResourceLiquidCount,
    int AvailableResourceLiquid,
    IReadOnlyList<ResourceJarStateDto> ResourceJars,
    IReadOnlyList<SkillStateDto> Skills,
    IReadOnlyList<GameEventDto> Events,
    IReadOnlyList<FlowFrameDto> FlowFrames,
    IReadOnlyList<string> Log,
    SchedulerStateDto? Scheduler,
    IReadOnlyList<WorkbenchSlotStateDto> WorkbenchSlots,
    IReadOnlyList<WorkbenchStateDto> Workbenches,
    IReadOnlyList<ActiveSkillEffectDto> ActiveEffects,
    MissionStateDto Mission,
    IReadOnlyList<ResourceLiquidStateDto>? ResourceLiquids = null,
    bool IsLaunched = false,
    string CharacterId = "ranger-01",
    string ActiveLiquidType = "Yang",
    IReadOnlyList<string>? SkillSlotAssignments = null,
    string? LoadoutFingerprint = null);

public sealed record MissionStateDto(
    string Id,
    string Title,
    string Description,
    int Kills,
    int KillGoal,
    int PulseDeliveries,
    int PulseGoal,
    bool Completed,
    int UnlockedSkillSlots,
    string Reward,
    bool RewardClaimed,
    int Wave,
    int WaveCount,
    int WaveKills,
    int WaveKillGoal);
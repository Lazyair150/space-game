namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 一次成功 World 提交的公开只读观察。它是向前追加的提交记录，不提供恢复或回滚能力。
/// CommitId 只在同一 WorldId 内单调递增；WorldVersion 是提交后世界版本，不是时间刻度。
/// </summary>
internal sealed record WorldCommitRecord(
    string WorldId,
    long CommitId,
    string LogicalActionId,
    string Transition,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<WorldChangedZone> ChangedZones,
    IReadOnlyList<string> Facts,
    bool SnapshotCaptureFailed,
    WorldResourceSnapshot? Snapshot,
    IReadOnlyList<WorldMovementRegistration> MovementRegistrations);

/// <summary>本次提交后发生变化的区域及其已发布版本。</summary>
internal sealed record WorldChangedZone(int ZoneIndex, string Name, int Version);

/// <summary>
/// 提交观察流中的一次移动登记。位次是登记进入边界通道时的稳定队列下标；
/// 它与登记号一起让宿主能把命令结果与后续处理提交关联起来（ADR-0016 H5）。
/// </summary>
internal sealed record WorldMovementRegistration(
    long RegistrationId,
    string Boundary,
    string Origin,
    int? ExecutionId,
    int Position,
    int JarCount,
    LiquidMark LiquidType,
    int LiquidCount);

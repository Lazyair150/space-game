namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 一次成功 World 提交的公开只读观察。它是向前追加的提交记录，不提供恢复或回滚能力。
/// CommitId 只在同一 WorldId 内单调递增；WorldVersion 是提交后世界版本，不是时间刻度。
/// </summary>
public sealed record WorldCommitRecord(
    string WorldId,
    long CommitId,
    string LogicalActionId,
    string Transition,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<WorldChangedZone> ChangedZones,
    IReadOnlyList<string> Facts,
    bool SnapshotCaptureFailed,
    WorldResourceSnapshot? Snapshot);

/// <summary>本次提交后发生变化的区域及其已发布版本。</summary>
public sealed record WorldChangedZone(int ZoneIndex, string Name, int Version);

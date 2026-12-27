namespace AtbDuel.Characters;

/// <summary>多个单位在同一 Tick 达到读条目标时的行动排序规则。</summary>
public enum TempoTieBreak
{
    /// <summary>使用确定性随机数打破平局（基线对局节奏）。</summary>
    Random = 0,

    /// <summary>单位 ID 最小者先行动；不消耗随机数。</summary>
    LowestUnitId = 1,

    /// <summary>单位 ID 最大者先行动；不消耗随机数。</summary>
    HighestUnitId = 2,
}

/// <summary>
/// 环境概念：节奏。描述对局如何推进读条时间：单位每个 Tick 获得多少进度、
/// 同时就绪时如何排序，以及是否允许在回合中途
/// 重新安排单位的 Tick 目标。内核流程查询已编译策略集；替换该概念
/// 即可改变节奏，而无需修改命令、行动或结算流程。
/// </summary>
public sealed class TempoDefinition
{
    public TempoDefinition(
        string id,
        int progressPerTick = 1,
        TempoTieBreak tieBreak = TempoTieBreak.Random,
        bool allowReschedule = false)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Tempo id is required.", nameof(id));
        if (progressPerTick < 1)
            throw new ArgumentOutOfRangeException(nameof(progressPerTick), "Progress per tick must be at least 1.");
        if (!Enum.IsDefined(tieBreak))
            throw new ArgumentOutOfRangeException(nameof(tieBreak), $"Unknown tempo tie-break '{tieBreak}'.");

        Id = id;
        ProgressPerTick = progressPerTick;
        TieBreak = tieBreak;
        AllowReschedule = allowReschedule;
    }

    public string Id { get; }

    /// <summary>符合条件的单位每个世界 Tick 获得的读条进度（默认 1）。</summary>
    public int ProgressPerTick { get; }

    /// <summary>同时就绪的单位之间的排序规则。</summary>
    public TempoTieBreak TieBreak { get; }

    /// <summary>是否允许通过重新安排意图在回合中途改写单位的 Tick 目标。</summary>
    public bool AllowReschedule { get; }

    /// <summary>基线节奏：每 Tick 增加 1 点进度、随机打破平局、锁定目标值。</summary>
    public static TempoDefinition Standard { get; } = new("standard");
}

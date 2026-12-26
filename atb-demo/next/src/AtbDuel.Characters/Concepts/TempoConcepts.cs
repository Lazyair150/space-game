namespace AtbDuel.Characters;

/// <summary>How ready units are ordered when several reach their tick target on the same tick.</summary>
public enum TempoTieBreak
{
    /// <summary>Deterministic RNG tie-break (the baseline encounter pace).</summary>
    Random = 0,

    /// <summary>Lowest unit id acts first; no RNG is consumed.</summary>
    LowestUnitId = 1,

    /// <summary>Highest unit id acts first; no RNG is consumed.</summary>
    HighestUnitId = 2,
}

/// <summary>
/// Environment concept: tempo. Describes how an encounter paces charge time: how much progress
/// a unit gains per tick, how simultaneous readiness is ordered, and whether a unit's tick target
/// can be rescheduled mid-round. Kernel flow asks the compiled policy set; replacing this concept
/// changes pacing without touching command, action or settlement flow.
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

    /// <summary>Charge progress gained by an eligible unit per world tick (default 1).</summary>
    public int ProgressPerTick { get; }

    /// <summary>Ordering rule for units that become ready together.</summary>
    public TempoTieBreak TieBreak { get; }

    /// <summary>Whether a reschedule intent may rewrite a unit's tick target mid-round.</summary>
    public bool AllowReschedule { get; }

    /// <summary>Baseline pace: one progress per tick, random tie-break, locked targets.</summary>
    public static TempoDefinition Standard { get; } = new("standard");
}

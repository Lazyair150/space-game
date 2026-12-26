using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Environment concept: tempo. Charge progress per tick, tie-break order and reschedule
/// permission are declared on the concept; changing them never requires a kernel edit.
/// </summary>
public sealed class TempoConceptTests
{
    [Fact]
    public void Standard_tempo_charges_one_progress_per_tick_with_random_ties_and_locked_targets()
    {
        var tempo = TempoDefinition.Standard;

        Assert.Equal("standard", tempo.Id);
        Assert.Equal(1, tempo.ProgressPerTick);
        Assert.Equal(TempoTieBreak.Random, tempo.TieBreak);
        Assert.False(tempo.AllowReschedule);
    }

    [Fact]
    public void Custom_tempo_keeps_declared_pace_and_rejects_invalid_definitions()
    {
        var tempo = new TempoDefinition(
            "quick-lowest",
            progressPerTick: 2,
            tieBreak: TempoTieBreak.LowestUnitId,
            allowReschedule: true);

        Assert.Equal("quick-lowest", tempo.Id);
        Assert.Equal(2, tempo.ProgressPerTick);
        Assert.Equal(TempoTieBreak.LowestUnitId, tempo.TieBreak);
        Assert.True(tempo.AllowReschedule);

        Assert.Throws<ArgumentException>(() => new TempoDefinition(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TempoDefinition("bad", progressPerTick: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TempoDefinition("bad", tieBreak: (TempoTieBreak)99));
    }
}

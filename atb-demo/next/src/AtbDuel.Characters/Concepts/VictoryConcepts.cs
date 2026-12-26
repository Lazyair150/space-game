namespace AtbDuel.Characters;

/// <summary>How an encounter decides its winner at the round settlement point.</summary>
public enum VictoryCriterion
{
    /// <summary>Standard elimination: both sides alive continues, mutual wipe draws, one side standing wins.</summary>
    Elimination = 0,

    /// <summary>First fall: the first side to suffer a casualty loses; a round with no single fallen side continues.</summary>
    FirstFall = 1,
}

/// <summary>
/// Rule strategy concept: victory criterion. The kernel asks the compiled policy at the
/// VictoryResolution stage instead of encoding an outcome rule in its settlement flow.
/// </summary>
public sealed class VictoryDefinition
{
    public VictoryDefinition(string id, VictoryCriterion criterion)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Victory criterion id is required.", nameof(id));
        if (!Enum.IsDefined(criterion))
            throw new ArgumentOutOfRangeException(nameof(criterion), $"Unknown victory criterion '{criterion}'.");

        Id = id;
        Criterion = criterion;
    }

    public string Id { get; }
    public VictoryCriterion Criterion { get; }

    public static VictoryDefinition Standard { get; } = new("elimination", VictoryCriterion.Elimination);

    public static VictoryDefinition FirstFall { get; } = new("first-fall", VictoryCriterion.FirstFall);
}

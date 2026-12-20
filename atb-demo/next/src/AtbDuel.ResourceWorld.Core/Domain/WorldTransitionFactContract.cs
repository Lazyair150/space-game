namespace AtbDuel.ResourceWorld.Core.Domain;

internal sealed record ExpectedFactMismatch(string Kind, int Expected, int Actual);

/// <summary>
/// 验证一次 Transition 声明的 BusinessIntent 与实际事实集合是否一致。
/// 这是纯提交契约校验：不修改 World，也不决定 CommitFaulted 的记录方式。
/// </summary>
internal static class WorldTransitionFactContract
{
    public static IReadOnlyList<ExpectedFactMismatch> FindMissingExpectedFacts(
        IEnumerable<BusinessIntent> intents,
        IReadOnlyList<ICommitFact> facts)
    {
        ArgumentNullException.ThrowIfNull(intents);
        ArgumentNullException.ThrowIfNull(facts);

        return intents
            .SelectMany(intent => intent.ExpectedFactKinds)
            .GroupBy(factKind => factKind, StringComparer.Ordinal)
            .Select(group => new ExpectedFactMismatch(
                group.Key,
                group.Count(),
                facts.Count(fact => string.Equals(fact.Kind, group.Key, StringComparison.Ordinal))))
            .Where(item => item.Actual < item.Expected)
            .ToArray();
    }
}

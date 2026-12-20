namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// CommitParticipant 注册表：保证事实种类唯一归属，并按本次提交事实选择参与者。
/// 它不执行 Validate/Apply；阶段顺序由 WorldTransitionPipeline 和 World 控制。
/// </summary>
internal sealed class WorldCommitParticipantRegistry
{
    private readonly List<ICommitParticipant> _participants = [];
    private readonly Dictionary<ICommitParticipant, HashSet<string>> _participantFactKinds =
        new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<ICommitParticipant> Participants => _participants.ToArray();

    public void Register(ICommitParticipant participant, bool hasCommitted)
    {
        ArgumentNullException.ThrowIfNull(participant);
        if (hasCommitted)
        {
            throw new InvalidOperationException("提交参与者必须在世界产生第一次提交之前注册。");
        }

        var declaredKinds = participant.FactKinds?.ToArray()
            ?? throw new ArgumentException("提交参与者必须声明事实种类。", nameof(participant));
        if (declaredKinds.Length == 0 || declaredKinds.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("提交参与者必须声明至少一个非空事实种类。", nameof(participant));
        }

        var ownedKinds = new HashSet<string>(declaredKinds, StringComparer.Ordinal);
        if (ownedKinds.Count != declaredKinds.Length)
        {
            throw new ArgumentException("同一提交参与者不能重复声明事实种类。", nameof(participant));
        }

        foreach (var existingKinds in _participantFactKinds.Values)
        {
            var duplicate = existingKinds.FirstOrDefault(ownedKinds.Contains);
            if (duplicate is not null)
            {
                throw new InvalidOperationException($"事实种类 {duplicate} 已经由另一个参与者应用。");
            }
        }

        _participants.Add(participant);
        _participantFactKinds.Add(participant, ownedKinds);
    }

    public IReadOnlyList<ICommitParticipant> SelectForFacts(IReadOnlyList<ICommitFact> facts) =>
        _participants
            .Where(participant => _participantFactKinds[participant]
                .Any(kind => facts.Any(fact => string.Equals(fact.Kind, kind, StringComparison.Ordinal))))
            .ToArray();
}

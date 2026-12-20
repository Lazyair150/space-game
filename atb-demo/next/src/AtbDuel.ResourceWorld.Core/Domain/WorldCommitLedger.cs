namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 世界提交账本：拥有提交编号序列、最近成功信封、有界的信封历史与故障记录。
/// 它只保管「已经发生什么」的账目，不决定转移的验证/应用时序；
/// 何时申请候选号、何时正式消耗编号、何时落账，仍由 World 的转移协调决定。
/// </summary>
internal sealed class WorldCommitLedger
{
    private const int MaxEnvelopes = 256;

    private long _counter;
    private CommitEnvelope? _last;
    private readonly List<CommitEnvelope> _envelopes = [];
    private readonly List<CommitFaultRecord> _faults = [];

    /// <summary>下一个候选提交编号；普通拒绝不消耗它，只有成功或故障提交才正式推进。</summary>
    internal long NextCandidateId => _counter + 1;

    /// <summary>是否已经有提交发生过；参与者注册用它判断是否晚于首次提交。</summary>
    internal bool HasAnyCommit => _counter > 0;

    internal CommitEnvelope? Last => _last;

    internal IReadOnlyList<CommitEnvelope> Envelopes => _envelopes;

    internal IReadOnlyList<CommitFaultRecord> Faults => _faults;

    /// <summary>正式消耗一个提交编号。</summary>
    internal void ConsumeId() => _counter++;

    /// <summary>落账一次成功提交：更新最近信封，并按有界上限保留历史。</summary>
    internal void Append(CommitEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        _last = envelope;
        _envelopes.Add(envelope);
        if (_envelopes.Count > MaxEnvelopes)
        {
            _envelopes.RemoveAt(0);
        }
    }

    /// <summary>记入一条故障提交，返回当前故障条数（供 Ledger.TryFault 记账）。</summary>
    internal int AddFault(CommitFaultRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _faults.Add(record);
        return _faults.Count;
    }
}

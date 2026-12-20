namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 提交参与者：在提交管线的身份确定之后、资源发布之前，对本次提交的事实做一次只读校验，
/// 再应用一次（不失败）。Phase 3 只提供注册与调用顺序，不引入新的权威域。
/// </summary>
internal interface ICommitParticipant
{
    /// <summary>该参与者独占应用的事实种类；跨参与者重复声明注册时直接拒绝。</summary>
    IReadOnlyCollection<string> FactKinds { get; }

    /// <summary>只读校验，可拒绝。拒绝时调用方必须确认尚未产生任何状态修改。</summary>
    WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts);

    /// <summary>应用事实；不允许业务拒绝，也不允许抛异常（异常会进入提交故障）。</summary>
    void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts);
}

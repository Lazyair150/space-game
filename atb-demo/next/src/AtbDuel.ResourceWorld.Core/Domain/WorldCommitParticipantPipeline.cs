namespace AtbDuel.ResourceWorld.Core.Domain;

internal sealed record WorldCommitParticipantValidationResult(
    WorldCommandResult? Rejection,
    Exception? Failure)
{
    public bool Succeeded => Rejection is null && Failure is null;
}

internal sealed record WorldCommitParticipantApplyResult(
    Exception? Failure,
    IReadOnlyList<string> AppliedParticipants)
{
    public bool Succeeded => Failure is null;
}

/// <summary>
/// CommitParticipant 协议执行器：显式分离 Validate 与 Apply 两个阶段。
/// 它不拥有 World、CommitId 或资源状态；World 仍决定 Identity 分配与正式提交时序。
/// </summary>
internal static class WorldCommitParticipantPipeline
{
    public static WorldCommitParticipantValidationResult Validate(
        IReadOnlyList<ICommitParticipant> participants,
        CommitContext context,
        IReadOnlyList<ICommitFact> facts,
        bool worldAlreadyChanged)
    {
        ArgumentNullException.ThrowIfNull(participants);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(facts);

        foreach (var participant in participants)
        {
            WorldCommandResult validation;
            try
            {
                validation = participant.Validate(context, facts);
            }
            catch (Exception exception)
            {
                return new WorldCommitParticipantValidationResult(null, exception);
            }

            if (validation.Accepted)
            {
                continue;
            }

            if (worldAlreadyChanged)
            {
                return new WorldCommitParticipantValidationResult(
                    null,
                    new InvalidOperationException(
                        $"参与者 {participant.GetType().Name} 在已修改状态的提交中拒绝了 {context.Kind}。"));
            }

            return new WorldCommitParticipantValidationResult(validation, null);
        }

        return new WorldCommitParticipantValidationResult(null, null);
    }

    public static WorldCommitParticipantApplyResult Apply(
        IReadOnlyList<ICommitParticipant> participants,
        CommitContext context,
        IReadOnlyList<ICommitFact> facts)
    {
        ArgumentNullException.ThrowIfNull(participants);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(facts);

        var appliedParticipants = new List<string>();
        foreach (var participant in participants)
        {
            try
            {
                participant.Apply(context, facts);
                appliedParticipants.Add(participant.GetType().Name);
            }
            catch (Exception exception)
            {
                return new WorldCommitParticipantApplyResult(exception, appliedParticipants);
            }
        }

        return new WorldCommitParticipantApplyResult(null, appliedParticipants);
    }
}

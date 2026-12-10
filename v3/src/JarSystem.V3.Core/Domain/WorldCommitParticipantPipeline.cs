namespace JarSystem.V3.Core.Domain;

internal sealed record WorldCommitParticipantResult(
    WorldCommandResult? Rejection,
    Exception? Failure,
    CommitPhase? FailurePhase,
    IReadOnlyList<string>? AppliedParticipants)
{
    public bool Succeeded => Rejection is null && Failure is null;
}

/// <summary>
/// CommitParticipant 协议执行器：统一处理 Validate/Apply 顺序、普通拒绝和参与者故障。
/// 它不拥有 World、CommitId 或资源状态；World 仍是唯一事务协调者。
/// </summary>
internal static class WorldCommitParticipantPipeline
{
    public static WorldCommitParticipantResult Execute(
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
                return new WorldCommitParticipantResult(null, exception, CommitPhase.Validate, null);
            }

            if (validation.Accepted)
            {
                continue;
            }

            if (worldAlreadyChanged)
            {
                return new WorldCommitParticipantResult(
                    null,
                    new InvalidOperationException(
                        $"参与者 {participant.GetType().Name} 在已修改状态的提交中拒绝了 {context.Kind}。"),
                    CommitPhase.Validate,
                    null);
            }

            return new WorldCommitParticipantResult(validation, null, null, null);
        }

        var applyContext = context with { Phase = CommitPhase.Apply };
        var appliedParticipants = new List<string>();
        foreach (var participant in participants)
        {
            try
            {
                participant.Apply(applyContext, facts);
                appliedParticipants.Add(participant.GetType().Name);
            }
            catch (Exception exception)
            {
                return new WorldCommitParticipantResult(
                    null, exception, CommitPhase.Apply, appliedParticipants);
            }
        }

        return new WorldCommitParticipantResult(null, null, null, appliedParticipants);
    }
}

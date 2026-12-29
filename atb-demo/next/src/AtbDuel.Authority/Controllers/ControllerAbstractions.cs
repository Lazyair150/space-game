using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Controller families share one "read legal projection → submit intent" interface.
/// Swapping controllers never changes kernel rules; all returned intents still pass the
/// same authoritative validation and idempotency path.
/// </summary>
public enum ControllerKind
{
    LocalHuman = 0,
    RemoteHuman = 1,
    Ai = 2,
    Scripted = 3,
}

public interface IPlayerController
{
    string ControllerId { get; }
    ControllerKind Kind { get; }

    /// <summary>Returns the next intent to submit, or null when waiting for external input.</summary>
    IntentEnvelope? Decide(ControllerDecisionContext context);
}

/// <summary>
/// Decision input for a controller. <see cref="PeekAtOpponent"/> is non-null only when the
/// authority binding explicitly granted full-state peeking, and every such decision is audited.
/// </summary>
public sealed record ControllerDecisionContext(
    PlayerSide Seat,
    PlayerView Projection,
    PlayerView? PeekAtOpponent,
    long PeekAuditSequence)
{
    /// <summary>Concrete legal actions from the same ActionPipeline used for human clients.</summary>
    public IReadOnlyList<AuthorityActionCandidate> AvailableActions { get; init; } = [];
}

public sealed record ControllerPeekRecord(
    long Sequence,
    PlayerSide Seat,
    string ControllerId,
    long PublicRevision);

public sealed record ControllerBinding(
    PlayerSide Seat,
    IPlayerController Controller,
    bool AllowPeek = false);

public sealed record ControllerInvocation(
    PlayerSide Seat,
    IntentEnvelope? Intent,
    IntentAck? Ack);

/// <summary>Controller whose intents arrive out-of-band through the local or remote intent API.</summary>
public abstract class ExternalIntentController : IPlayerController
{
    protected ExternalIntentController(string controllerId)
    {
        if (string.IsNullOrWhiteSpace(controllerId))
        {
            throw new ArgumentException("Controller id is required.", nameof(controllerId));
        }

        ControllerId = controllerId;
    }

    public string ControllerId { get; }

    public abstract ControllerKind Kind { get; }

    public IntentEnvelope? Decide(ControllerDecisionContext context) => null;
}

public sealed class LocalHumanController : ExternalIntentController
{
    public LocalHumanController(string controllerId = "local-human")
        : base(controllerId)
    {
    }

    public override ControllerKind Kind => ControllerKind.LocalHuman;
}

public sealed class RemoteHumanController : ExternalIntentController
{
    public RemoteHumanController(string controllerId = "remote-human")
        : base(controllerId)
    {
    }

    public override ControllerKind Kind => ControllerKind.RemoteHuman;
}

public sealed class ScriptedController : IPlayerController
{
    private readonly Func<ControllerDecisionContext, IntentEnvelope?> _decide;

    public ScriptedController(
        string controllerId,
        Func<ControllerDecisionContext, IntentEnvelope?> decide,
        ControllerKind kind = ControllerKind.Scripted)
    {
        if (string.IsNullOrWhiteSpace(controllerId))
        {
            throw new ArgumentException("Controller id is required.", nameof(controllerId));
        }

        _decide = decide ?? throw new ArgumentNullException(nameof(decide));
        ControllerId = controllerId;
        Kind = kind;
    }

    public string ControllerId { get; }

    public ControllerKind Kind { get; }

    public IntentEnvelope? Decide(ControllerDecisionContext context) => _decide(context);
}

/// <summary>
/// Deterministic baseline PvE/PvP AI: uses only the controller's own legal projection.
/// It executes the first feasible own order readout, attacks the first enemy within
/// the baseline adjacency reach, advances into a legal adjacent empty cell toward the nearest
/// enemy when no attack is available, or passes the action; outside an action window it requests
/// the next global tick. Illegal conditions are never assumed — anything rejected is rejected
/// by the same authority path as human intents.
/// </summary>
public sealed class BaselineAiController : IPlayerController
{
    private int _intentCounter;

    public BaselineAiController(string controllerId = "ai-baseline")
    {
        if (string.IsNullOrWhiteSpace(controllerId))
        {
            throw new ArgumentException("Controller id is required.", nameof(controllerId));
        }

        ControllerId = controllerId;
    }

    public string ControllerId { get; }

    public ControllerKind Kind => ControllerKind.Ai;

    public IntentEnvelope? Decide(ControllerDecisionContext context)
    {
        var view = context.Projection;
        if (view.Status is AuthoritySessionStatus.Paused or AuthoritySessionStatus.Closed or AuthoritySessionStatus.Completed)
            return null;

        var ownSeat = view.Viewer switch
        {
            ViewerScope.Player0 => PlayerSide.Player0,
            ViewerScope.Player1 => PlayerSide.Player1,
            _ => (PlayerSide?)null,
        };
        if (ownSeat != context.Seat)
            return null;

        var battle = view.Battle;
        var intentId = $"{ControllerId}-{++_intentCounter}";
        if (battle.PendingUnitId is not int pending)
            return Intent(intentId, IntentKind.AdvanceTick, battle.Revision, context.Seat);

        var pendingUnit = battle.Units.FirstOrDefault(u => u.UnitId == pending);
        if (pendingUnit is null || pendingUnit.Side != context.Seat || pendingUnit.Dead)
            return null;

        // Only use a skill candidate when the authority has already verified its owned
        // SkillInstance, order instance, order module, resource feasibility and legal target.
        var skill = context.AvailableActions
            .Where(candidate => candidate.ActionId == "combat.use_skill")
            .OrderBy(candidate => candidate.SkillInstanceId, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.SkillOrderInstanceId, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.TargetUnitId)
            .FirstOrDefault();
        if (skill is not null)
        {
            return Intent(
                intentId,
                IntentKind.SubmitPlan,
                battle.Revision,
                context.Seat,
                plan: new ActionPlan
                {
                    Steps =
                    [
                        new ActionPlanStep
                        {
                            ActionId = skill.ActionId,
                            TargetUnitId = skill.TargetUnitId,
                            OptionId = skill.OptionId,
                            OptionVersion = skill.OptionVersion,
                            SkillInstanceId = skill.SkillInstanceId,
                            SkillOrderInstanceId = skill.SkillOrderInstanceId,
                        },
                    ],
                });
        }

        var attack = context.AvailableActions
            .Where(candidate => candidate.ActionId == "combat.attack")
            .OrderBy(candidate => candidate.TargetUnitId)
            .FirstOrDefault();
        if (attack is not null)
        {
            return Intent(
                intentId,
                IntentKind.SubmitPlan,
                battle.Revision,
                context.Seat,
                plan: new ActionPlan
                {
                    Steps =
                    [
                        new ActionPlanStep
                        {
                            ActionId = attack.ActionId,
                            TargetUnitId = attack.TargetUnitId,
                        },
                    ],
                });
        }

        // Under position-holding movement rules nobody is pulled forward at round settlement.
        // A legal adjacent step into an empty ally cell lets the baseline AI close distance
        // instead of stalling when ranged attacks cannot reach the enemy line.
        var enemies = battle.Units.Where(unit => unit.Side != context.Seat && !unit.Dead).ToArray();
        var currentDistance = enemies.Length == 0
            ? int.MaxValue
            : enemies.Min(enemy => Math.Abs(pendingUnit.Cell - enemy.Cell));
        var move = context.AvailableActions
            .Where(candidate => candidate.ActionId == "prep.swap"
                && candidate.TargetPositionId is not null
                && candidate.TargetUnitId is null)
            .Select(candidate => (
                Candidate: candidate,
                Distance: enemies.Length == 0
                    ? int.MaxValue
                    : enemies.Min(enemy => Math.Abs(
                        (battle.Positions.FirstOrDefault(position => position.Id == candidate.TargetPositionId)?.Cell
                            ?? pendingUnit.Cell) - enemy.Cell))))
            .Where(entry => entry.Distance < currentDistance)
            .OrderBy(entry => entry.Distance)
            .ThenBy(entry => entry.Candidate.TargetPositionId, StringComparer.Ordinal)
            .FirstOrDefault();
        if (move.Candidate is not null)
        {
            return Intent(
                intentId,
                IntentKind.SubmitPlan,
                battle.Revision,
                context.Seat,
                plan: new ActionPlan
                {
                    Steps =
                    [
                        new ActionPlanStep
                        {
                            ActionId = move.Candidate.ActionId,
                            TargetPositionId = move.Candidate.TargetPositionId,
                        },
                    ],
                });
        }

        // Passing is always a legal action submission (empty plan).
        return Intent(
            intentId,
            IntentKind.SubmitPlan,
            battle.Revision,
            context.Seat,
            plan: new ActionPlan { Steps = [] });
    }

    private static IntentEnvelope Intent(
        string intentId,
        IntentKind kind,
        long revision,
        PlayerSide seat,
        ActionPlan? plan = null)
        => new()
        {
            IntentId = intentId,
            ApiVersion = AtbDuelApi.Version,
            Kind = kind,
            ExpectedRevision = revision,
            PlayerSlot = seat,
            Plan = plan,
        };
}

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
    long PeekAuditSequence);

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
/// It either executes the first feasible own order readout, attacks the first enemy within
/// the baseline adjacency reach, or passes the action; outside an action window it requests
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
        if (view.Status == AuthoritySessionStatus.Paused)
        {
            // The authority rejects mutating intents while paused, so the AI waits without submitting.
            return null;
        }

        if (view.Status == AuthoritySessionStatus.Closed || view.Status == AuthoritySessionStatus.Completed)
        {
            return null;
        }

        var ownSeat = view.Viewer switch
        {
            ViewerScope.Player0 => PlayerSide.Player0,
            ViewerScope.Player1 => PlayerSide.Player1,
            _ => (PlayerSide?)null,
        };
        if (ownSeat != context.Seat)
        {
            return null;
        }

        var battle = view.Battle;
        var intentId = $"{ControllerId}-{++_intentCounter}";
        if (battle.PendingUnitId is int pending)
        {
            if (view.OwnUnits is null)
            {
                return null;
            }

            var pendingUnit = battle.Units.FirstOrDefault(u => u.UnitId == pending);
            if (pendingUnit is null || pendingUnit.Side != context.Seat || pendingUnit.Dead)
            {
                return null;
            }

            var own = view.OwnUnits.FirstOrDefault(u => u.UnitId == pending);
            if (own is not null)
            {
                var order = own.Domain.Readouts
                    .Where(r => r.Feasible
                                && !string.IsNullOrWhiteSpace(r.Token)
                                && r.Skill is not null
                                && own.Domain.Modules.Any(m =>
                                    m.ModuleId == r.ModuleId
                                    && m.Kind == ProjectedModuleKind.Order
                                    && m.Installed
                                    && m.Enabled))
                    .OrderBy(r => r.ModuleId)
                    .Select(r => BuildOrderStep(pendingUnit, battle.Units, r))
                    .Cast<ActionPlanStep?>()
                    .Where(step => step is not null)
                    .FirstOrDefault();
                if (order is not null)
                {
                    return Intent(
                        intentId,
                        IntentKind.SubmitPlan,
                        battle.Revision,
                        context.Seat,
                        plan: new ActionPlan { Steps = [order] });
                }
            }

            var enemy = battle.Units
                .Where(u => u.Side != context.Seat && !u.Dead && Math.Abs(u.Cell - pendingUnit.Cell) <= 1)
                .OrderBy(u => Math.Abs(u.Cell - pendingUnit.Cell))
                .ThenBy(u => u.UnitId)
                .FirstOrDefault();
            if (enemy is not null)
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
                                ActionId = "combat.attack",
                                TargetUnitId = enemy.UnitId,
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

        return Intent(intentId, IntentKind.AdvanceTick, battle.Revision, context.Seat);
    }

    /// <summary>
    /// The baseline controller keeps its original preference order (a feasible order, then a
    /// nearest adjacent attack, then pass), but since orders are content-bound skills it must
    /// provide the target required by the skill. It deliberately does not look for any target
    /// beyond the skill's range; illegal targets are never submitted and simply fall through
    /// to the next baseline choice.
    /// </summary>
    private static ActionPlanStep? BuildOrderStep(
        UnitSnapshot actor,
        IReadOnlyList<UnitSnapshot> battleUnits,
        ReadoutProjection readout)
    {
        if (readout.Skill is not ProjectedOrderSkill skill)
        {
            return null;
        }

        var legal = battleUnits
            .Where(u => !u.Dead
                        && (skill.TargetSide == ProjectedSkillTargetSide.Enemy
                            ? u.Side != actor.Side
                            : u.Side == actor.Side && (skill.AllowSelf || u.UnitId != actor.UnitId))
                        && Math.Abs(u.Cell - actor.Cell) <= skill.Range)
            .OrderBy(u => Math.Abs(u.Cell - actor.Cell))
            .ThenBy(u => u.UnitId)
            .ToList();
        if (legal.Count == 0)
        {
            return null;
        }

        return new ActionPlanStep
        {
            ActionId = "combat.order",
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
            TargetUnitId = skill.TargetMode == ProjectedSkillTargetMode.Single ? legal[0].UnitId : null,
        };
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

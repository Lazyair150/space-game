using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// One concrete, owner-visible next action admitted by the authoritative rule pipeline. A null
/// target means the action is targetless (for example a group or random weapon attack); the UI
/// must not invent a single target for it. Skill metadata is present only for combat.skill.
/// </summary>
public sealed record AuthorityActionCandidate
{
    public required string ActionId { get; init; }
    public int? TargetUnitId { get; init; }
    public ProjectedOrderSkill? Skill { get; init; }
}

public sealed partial class AuthoritySession
{
    /// <summary>
    /// Lists the next actions accepted by the same ActionPipeline that executes plans. The trial
    /// runs on a pure kernel clone from the pending actor; an owner-private draft's accepted prefix
    /// is replayed first so candidates reflect its staged weapon/position. No rule is reimplemented
    /// in the Host or page, and a candidate query never advances a revision or emits an event.
    /// Targetless actions are tried first; a target is offered only when the kernel rejects the
    /// targetless form. No candidates are exposed to a seat other than the pending actor.
    /// </summary>
    public IReadOnlyList<AuthorityActionCandidate> GetActionCandidates(PlayerSide seat)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(seat))
        {
            throw new ArgumentOutOfRangeException(nameof(seat));
        }

        if (_status != AuthoritySessionStatus.Active
            || _match.State.Battle.PendingUnitId is not UnitId pending
            || _sides[pending] != (KernelSide)(int)seat
            || (_draft is not null && _draft.Owner != seat))
        {
            return [];
        }

        var simulation = _match.BeginSimulation();
        if (simulation is null)
        {
            return [];
        }

        if (_draft is not null)
        {
            foreach (var step in _draft.Steps)
            {
                simulation = simulation.Advance(new PlanStep(
                    step.ActionId,
                    step.TargetUnitId is int target ? new UnitId(target) : null,
                    step.OptionId,
                    step.OptionVersion));
                if (simulation.Frames.Count == 0 || simulation.Frames[^1].Reject is not null)
                {
                    // Accepted drafts are executable by construction; fail closed if that invariant
                    // is ever broken instead of exposing candidates for a phantom state.
                    return [];
                }
            }
        }

        var state = simulation.Snapshot;
        var actionIds = _match.Actions.Definitions
            .Select(definition => definition.ActionId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var targetIds = state.Units
            .Where(unit => !unit.Dead)
            .Select(unit => unit.Id.Value)
            .OrderBy(id => id)
            .ToArray();
        var result = new List<AuthorityActionCandidate>();
        foreach (var actionId in actionIds)
        {
            if (TryAdvance(simulation, actionId, target: null) is not null)
            {
                result.Add(new AuthorityActionCandidate
                {
                    ActionId = actionId,
                    Skill = actionId == "combat.skill" ? ResolveWeaponSkill(state, pending) : null,
                });
                continue;
            }

            foreach (var targetId in targetIds)
            {
                if (TryAdvance(simulation, actionId, targetId) is null)
                {
                    continue;
                }

                result.Add(new AuthorityActionCandidate
                {
                    ActionId = actionId,
                    TargetUnitId = targetId,
                    Skill = actionId == "combat.skill" ? ResolveWeaponSkill(state, pending) : null,
                });
            }
        }

        return result;
    }

    private static SimulationFrame? TryAdvance(
        SimulationSession simulation,
        string actionId,
        int? target)
    {
        var next = simulation.Advance(new PlanStep(
            actionId,
            target is int unitId ? new UnitId(unitId) : null,
            null,
            null));
        var frame = next.Frames[^1];
        return frame.Reject is null ? frame : null;
    }

    private ProjectedOrderSkill? ResolveWeaponSkill(SimulationSnapshot state, UnitId actorId)
    {
        var snapshot = state.Units.FirstOrDefault(unit => unit.Id == actorId);
        if (snapshot?.CurrentWeaponId is not string weaponId)
        {
            return null;
        }

        var categoryIds = _match.State.Battle.Units
            .SelectMany(unit => new[] { unit.Current, unit.Reserve })
            .Where(weapon => weapon is not null && weapon.Profile.Id == weaponId)
            .Select(weapon => weapon!.Profile.CategoryId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (categoryIds.Length != 1)
        {
            return null;
        }

        var skill = _setup.Skills.Values
            .Where(item => string.Equals(item.Category, categoryIds[0], StringComparison.Ordinal))
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        return skill is null ? null : ProjectSkillMetadata(skill);
    }
}

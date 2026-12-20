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
    /// Lists the next actions accepted by the same ActionPipeline that executes plans. Sources are
    /// read from the pushed registry/facts derivation (never from a global category lookup) after
    /// replaying an accepted owner-private draft prefix; each source is then put through the one
    /// authoritative simulator. No rule is reimplemented in the Host or page, and a query never
    /// advances a revision or emits an event.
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
        var targetIds = state.Units
            .Where(unit => !unit.Dead)
            .Select(unit => unit.Id.Value)
            .OrderBy(id => id)
            .ToArray();
        var result = new List<AuthorityActionCandidate>();
        foreach (var source in simulation.Sources)
        {
            var actionId = source.ActionId;
            var skill = source.WeaponSkill is null
                ? null
                : ResolveWeaponSkillMetadata(source.WeaponSkill);
            if (TryAdvance(simulation, actionId, target: null) is not null)
            {
                result.Add(new AuthorityActionCandidate
                {
                    ActionId = actionId,
                    Skill = skill,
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
                    Skill = skill,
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

    /// <summary>
    /// Display metadata only: the kernel already decided that this pushed WeaponSkill source is
    /// available. The registered profile carries the content id/name captured when the source was
    /// pushed; this method never consults the content catalog to decide or enrich legality.
    /// </summary>
    private static ProjectedOrderSkill? ResolveWeaponSkillMetadata(SkillProfile profile)
    {
        if (profile.SourceSkillId is null || profile.DisplayName is null)
        {
            return null;
        }

        return new ProjectedOrderSkill
        {
            SkillId = profile.SourceSkillId,
            Name = profile.DisplayName,
            Effect = profile.EffectKind == EffectKind.Heal ? ProjectedSkillEffect.Heal : ProjectedSkillEffect.Damage,
            TargetSide = profile.TargetSide == TargetSide.Ally
                ? ProjectedSkillTargetSide.Ally
                : ProjectedSkillTargetSide.Enemy,
            TargetMode = profile.TargetMode switch
            {
                TargetMode.Group => ProjectedSkillTargetMode.Group,
                TargetMode.Random => ProjectedSkillTargetMode.Random,
                _ => ProjectedSkillTargetMode.Single,
            },
            Range = profile.Range,
            Value = profile.Value,
            MaxTargets = profile.MaxTargets,
            AllowSelf = profile.AllowSelf,
        };
    }
}

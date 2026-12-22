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
    /// <summary>Order module instance selected for <c>combat.order</c>; null for other actions.</summary>
    public int? OptionId { get; init; }
    /// <summary>Owner-domain monitor readout token required by <c>combat.order</c>.</summary>
    public string? OptionVersion { get; init; }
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

        // A draft prefix containing prep.swap creates private preview domain forks through
        // IPrepSwapPreviewPort. Order candidates must read those same forks (not the confirmed
        // root domains) and the forks must not outlive this query.
        _orderBridge.BeginPreviewSimulation();
        try
        {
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

            var domains = _orderBridge.ActiveDomains;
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
                int? optionId = null;
                string? optionVersion = null;
                ProjectedOrderSkill? skill;
                if (actionId == BaselineActions.CombatOrder && source.OrderId is int orderId)
                {
                    // Order execution is gated by the owner's installed module + a current monitor
                    // readout token and a feasible authoritative re-solve. Resolve both on the same
                    // actor while the target/range checks still run through the one pipeline.
                    if (!TryResolveOrderCandidate(domains, simulation.ActorId, orderId, out var token, out var orderSkill))
                    {
                        continue;
                    }

                    optionId = orderId;
                    optionVersion = token;
                    skill = orderSkill;
                }
                else
                {
                    skill = source.WeaponSkill is null
                        ? null
                        : ResolveWeaponSkillMetadata(source.WeaponSkill);
                }

                if (TryAdvance(simulation, actionId, target: null, optionId, optionVersion) is not null)
                {
                    result.Add(new AuthorityActionCandidate
                    {
                        ActionId = actionId,
                        Skill = skill,
                        OptionId = optionId,
                        OptionVersion = optionVersion,
                    });
                    continue;
                }

                foreach (var targetId in targetIds)
                {
                    if (TryAdvance(simulation, actionId, targetId, optionId, optionVersion) is null)
                    {
                        continue;
                    }

                    result.Add(new AuthorityActionCandidate
                    {
                        ActionId = actionId,
                        TargetUnitId = targetId,
                        Skill = skill,
                        OptionId = optionId,
                        OptionVersion = optionVersion,
                    });
                }
            }

            return result;
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }
    }

    private bool TryResolveOrderCandidate(
        IReadOnlyDictionary<UnitId, CharacterDomain> domains,
        UnitId actor,
        int orderId,
        out string token,
        out ProjectedOrderSkill? skill)
    {
        token = string.Empty;
        skill = null;
        if (!domains.TryGetValue(actor, out var domain))
        {
            return false;
        }

        var moduleId = new ModuleInstanceId(orderId);
        var readout = domain.FindReadout(moduleId);
        if (readout is null || string.IsNullOrWhiteSpace(readout.Stamp.Token))
        {
            return false;
        }

        var preview = domain.PreviewOrderAction(moduleId, readout.Stamp.Token);
        if (preview.Readiness != AtbDuel.Characters.OrderActionReadiness.Feasible)
        {
            return false;
        }

        skill = ResolveProjectedOrderSkill(domain, moduleId);
        if (skill is null)
        {
            return false;
        }

        token = readout.Stamp.Token;
        return true;
    }

    private static SimulationFrame? TryAdvance(
        SimulationSession simulation,
        string actionId,
        int? target,
        int? optionId = null,
        string? optionVersion = null)
    {
        var next = simulation.Advance(new PlanStep(
            actionId,
            target is int unitId ? new UnitId(unitId) : null,
            optionId,
            optionVersion));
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

using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// One concrete, owner-visible next action admitted by the authoritative rule pipeline. A null
/// target means the action is targetless (for example a group or random weapon attack); the UI
/// must not invent a single target for it. Skill metadata is projected for both direct and order-backed skill candidates.
/// </summary>
public sealed record AuthorityActionCandidate
{
    public required string ActionId { get; init; }
    public int? TargetUnitId { get; init; }
    /// <summary>Stable battlefield position selected by prep.swap; occupied and empty positions share one operation.</summary>
    public string? TargetPositionId { get; init; }
    public ProjectedOrderSkill? Skill { get; init; }
    /// <summary>Order module instance selected by the <c>combat.use_skill</c> plan; null for other actions.</summary>
    public int? OptionId { get; init; }
    /// <summary>Owner-domain monitor readout token required by resource-backed skill actions.</summary>
    public string? OptionVersion { get; init; }
    public string? SkillInstanceId { get; init; }
    public string? SkillOrderInstanceId { get; init; }
}

public sealed partial class AuthoritySession
{
    /// <summary>
    /// Lists the next actions accepted by the same ActionPipeline that executes plans. Sources are
    /// read from the pushed registry/facts derivation (never from a global category lookup) after
    /// replaying an accepted owner-private draft prefix; each source is then put through the one
    /// authoritative simulator. No rule is reimplemented in the Host or page, and a query never
    /// advances a revision or emits an event.
    /// Targetless actions are tried first; unit-targeted actions and position-targeted actions
    /// are then enumerated from the simulation snapshot and admitted by the same kernel pipeline.
    /// No candidates are exposed to a seat other than the pending actor.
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
                        step.OptionVersion,
                        step.SkillInstanceId,
                        step.SkillOrderInstanceId,
                        step.TargetPositionId));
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
                ProjectedOrderSkill? skill = null;
                if (actionId == BaselineActions.CombatUseSkill
                    && source.Skill?.SkillInstanceId is { } skillInstanceId
                    && _skillInstances.TryGetValue(new SkillInstanceId(skillInstanceId), out var skillInstance))
                {
                    var actorState = state.Units.FirstOrDefault(unit => unit.Id == simulation.ActorId);
                    var ownerAvailable = _roleInstances.TryGetValue(simulation.ActorId, out var roleInstance)
                        && actorState?.CurrentWeaponInstanceOrdinal is int currentWeaponOrdinal
                        && roleInstance.ResolveAvailableSkills(_skillInventory, currentWeaponOrdinal)
                            .Any(available => available.Id.Value == skillInstanceId);
                    if (!ownerAvailable || !domains.TryGetValue(simulation.ActorId, out var skillDomain))
                        continue;

                    foreach (var orderInstance in skillInstance.Orders
                                 .Where(order => order.Enabled)
                                 .OrderBy(order => order.Id, StringComparer.Ordinal))
                    {
                        var orderKey = AuthoritySkillCatalog.OrderModuleKey(skillInstance.Id, orderInstance.Id);
                        var orderModule = skillDomain.Modules
                            .OfType<OrderModuleInstance>()
                            .FirstOrDefault(module => string.Equals(module.Definition.DefinitionId, orderKey, StringComparison.Ordinal));
                        if (orderModule is null)
                            continue;

                        var orderModuleId = orderModule.Id.Value;
                        if (!TryResolveSkillOrderCandidate(skillDomain, orderModuleId, skillInstance, orderInstance,
                                out var token, out var projectedSkill))
                            continue;

                        if (TryAdvance(simulation, actionId, target: null, orderModuleId, token,
                                skillInstanceId, orderInstance.Id) is not null)
                        {
                            result.Add(new AuthorityActionCandidate
                            {
                                ActionId = actionId,
                                Skill = projectedSkill,
                                OptionId = orderModuleId,
                                OptionVersion = token,
                                SkillInstanceId = skillInstanceId,
                                SkillOrderInstanceId = orderInstance.Id,
                            });
                            continue;
                        }

                        foreach (var targetId in targetIds)
                        {
                            if (TryAdvance(simulation, actionId, targetId, orderModuleId, token,
                                    skillInstanceId, orderInstance.Id) is null)
                                continue;

                            result.Add(new AuthorityActionCandidate
                            {
                                ActionId = actionId,
                                TargetUnitId = targetId,
                                Skill = projectedSkill,
                                OptionId = orderModuleId,
                                OptionVersion = token,
                                SkillInstanceId = skillInstanceId,
                                SkillOrderInstanceId = orderInstance.Id,
                            });
                        }
                    }

                    continue;
                }

                if (actionId == BaselineActions.PrepSwap)
                {
                    var actor = state.Units.FirstOrDefault(unit => unit.Id == simulation.ActorId);
                    var sourcePosition = actor is null ? null : state.Positions.FirstOrDefault(position => position.Id == actor.PositionId);
                    if (sourcePosition is null) continue;
                    foreach (var position in state.Positions
                                 .Where(position => position.Side == actor!.Side
                                     && sourcePosition.AdjacentPositionIds.Contains(position.Id, StringComparer.Ordinal))
                                 .OrderBy(position => position.Slot))
                    {
                        if (TryAdvance(simulation, actionId, target: null, optionId, optionVersion,
                                targetPositionId: position.Id) is null)
                            continue;
                        result.Add(new AuthorityActionCandidate
                        {
                            ActionId = actionId,
                            TargetUnitId = position.OccupantUnitId?.Value,
                            TargetPositionId = position.Id,
                        });
                    }
                    continue;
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

    private bool TryResolveSkillOrderCandidate(
        CharacterDomain domain,
        int orderModuleId,
        SkillInstance instance,
        SkillOrderInstance orderInstance,
        out string token,
        out ProjectedOrderSkill? skill)
    {
        token = string.Empty;
        skill = null;
        var moduleId = new ModuleInstanceId(orderModuleId);
        var module = domain.Modules
            .OfType<OrderModuleInstance>()
            .FirstOrDefault(item => item.Id == moduleId);
        if (module is null
            || !string.Equals(module.Definition.DefinitionId,
                AuthoritySkillCatalog.OrderModuleKey(instance.Id, orderInstance.Id), StringComparison.Ordinal))
            return false;

        var readout = domain.FindReadout(moduleId);
        if (readout is null || string.IsNullOrWhiteSpace(readout.Stamp.Token))
            return false;

        var preview = domain.PreviewOrderAction(moduleId, readout.Stamp.Token);
        if (preview.Readiness != AtbDuel.Characters.OrderActionReadiness.Feasible)
            return false;

        var resolved = AuthoritySkillCatalog.ResolveOrderSkill(
            _setup.Skills,
            _skillInstances,
            domain,
            orderModuleId,
            instance.Id.Value,
            orderInstance.Id);
        if (resolved is null)
            return false;

        skill = AuthoritySkillCatalog.ToProjectedOrderSkill(resolved);
        token = readout.Stamp.Token;
        return true;
    }

    private static SimulationFrame? TryAdvance(
        SimulationSession simulation,
        string actionId,
        int? target,
        int? optionId = null,
        string? optionVersion = null,
        string? skillInstanceId = null,
        string? skillOrderInstanceId = null,
        string? targetPositionId = null)
    {
        var next = simulation.Advance(new PlanStep(
            actionId,
            target is int unitId ? new UnitId(unitId) : null,
            optionId,
            optionVersion,
            skillInstanceId,
            skillOrderInstanceId,
            targetPositionId));
        if (next.Steps.Count == simulation.Steps.Count || next.Frames.Count == 0)
            return null;
        var frame = next.Frames[^1];
        return frame.Reject is null ? frame : null;
    }

}

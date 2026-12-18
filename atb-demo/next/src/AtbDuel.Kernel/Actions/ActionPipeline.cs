namespace AtbDuel.Kernel;

/// <summary>
/// Generic action/effect pipeline: plan submission checks, preview simulation and
/// resolved execution all use the same registered action definitions, target helpers
/// and shared effect application. Preview runs on a state clone with preview contexts
/// (no event emission, no RNG access); execution revalidates each step at its own
/// execution moment and records invalid steps as skips.
/// </summary>
internal sealed class ActionPipeline
{
    private readonly ActionRegistry _registry;
    private readonly IReadOnlyDictionary<string, SkillProfile> _skills;
    private readonly TimingPolicySet _policies;
    private readonly CapabilityRegistry _capabilities;
    private readonly ModuleKindRegistry _modules;
    private readonly IOrderActionPort? _orderActions;

    public ActionPipeline(
        ActionRegistry registry,
        IReadOnlyDictionary<string, SkillProfile> skills,
        TimingPolicySet policies,
        CapabilityRegistry capabilities,
        ModuleKindRegistry modules,
        IOrderActionPort? orderActions = null)
    {
        _registry = registry;
        _skills = skills;
        _policies = policies;
        _capabilities = capabilities;
        _modules = modules;
        _orderActions = orderActions;
    }

    private ActionRejectCode? CheckAvailability(IActionDefinition definition)
    {
        if (definition.RequiredCapability is string capabilityId &&
            !_capabilities.IsAvailable(capabilityId))
        {
            return ActionRejectCode.CapabilityUnavailable;
        }

        if (definition.RequiredModuleKind is string moduleKind &&
            _modules.Query(moduleKind, _capabilities) != ModuleAvailability.Available)
        {
            return ActionRejectCode.ModuleUnavailable;
        }

        return null;
    }

    private readonly record struct StepEntry(int Index, PlanStep Step, IActionDefinition Definition);

    public ActionReject? CheckSubmission(MatchState state, UnitId actorId, KernelPlan plan)
    {
        var entries = new List<StepEntry>();
        var usedLocks = new HashSet<ActionLockSlot>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            if (!_registry.TryGet(step.ActionId, out var definition))
            {
                return new ActionReject(ActionRejectCode.UnknownAction, i, step.TargetUnitId);
            }

            if (CheckAvailability(definition) is ActionRejectCode unavailable)
            {
                return new ActionReject(unavailable, i, step.TargetUnitId);
            }

            if (!usedLocks.Add(definition.LockSlot))
            {
                return new ActionReject(ActionRejectCode.LockAlreadyUsed, i, step.TargetUnitId);
            }

            entries.Add(new StepEntry(i, step, definition));
        }

        if (plan.Steps.Count == 0)
        {
            return null;
        }

        StepEntry? prep = null;
        StepEntry? combat = null;
        foreach (var entry in entries)
        {
            if (entry.Definition.LockSlot == ActionLockSlot.Prep)
            {
                prep = entry;
            }
            else
            {
                combat = entry;
            }
        }

        var rejects = new List<ActionReject>();
        ActionReject? prepReject = null;
        if (prep is { } p)
        {
            var view = state.Clone();
            var ctx = CreatePreviewContext(view);
            var actor = view.Battle.Find(actorId)!;
            if (actor.Dead)
            {
                prepReject = new ActionReject(ActionRejectCode.ActorDead, p.Index, p.Step.TargetUnitId);
            }
            else
            {
                var code = p.Definition.CheckLegality(ctx, actor, p.Step);
                if (code is ActionRejectCode prepCode)
                {
                    prepReject = new ActionReject(prepCode, p.Index, p.Step.TargetUnitId);
                }
            }

            if (prepReject is not null)
            {
                rejects.Add(prepReject);
            }
        }

        if (combat is { } combatEntry)
        {
            var view = state.Clone();
            var ctx = CreatePreviewContext(view);
            if (prep is { } pBefore && prepReject is null && pBefore.Index < combatEntry.Index)
            {
                var prepActor = view.Battle.Find(actorId)!;
                ctx.BeginPreviewStep();
                pBefore.Definition.Resolve(ctx, prepActor, pBefore.Step);
                ctx.EndPreviewStep();
            }

            var actor = view.Battle.Find(actorId)!;
            if (actor.Dead)
            {
                rejects.Add(new ActionReject(ActionRejectCode.ActorDead, combatEntry.Index, combatEntry.Step.TargetUnitId));
            }
            else
            {
                var code = combatEntry.Definition.CheckLegality(ctx, actor, combatEntry.Step);
                if (code is ActionRejectCode combatCode)
                {
                    rejects.Add(new ActionReject(combatCode, combatEntry.Index, combatEntry.Step.TargetUnitId));
                }
            }
        }

        return rejects.Count == 0 ? null : rejects.OrderBy(r => r.StepIndex).First();
    }

    public PlanPreview PreviewPlan(MatchState state, UnitId actorId, KernelPlan plan)
    {
        var rejection = CheckSubmission(state, actorId, plan);
        if (rejection is not null)
        {
            var stepIndex = rejection.StepIndex;
            var actionId = stepIndex >= 0 && stepIndex < plan.Steps.Count
                ? plan.Steps[stepIndex].ActionId
                : string.Empty;
            return new PlanPreview(
                Accepted: false,
                Reject: rejection,
                Steps: [new ActionStepPreview(stepIndex, actionId, null, rejection, [])]);
        }

        var working = state.Clone();
        var ctx = CreatePreviewContext(working);
        var steps = new List<ActionStepPreview>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            _registry.TryGet(step.ActionId, out var definition);
            if (CheckAvailability(definition) is ActionRejectCode unavailable)
            {
                steps.Add(new ActionStepPreview(
                    i,
                    step.ActionId,
                    definition.LockSlot,
                    new ActionReject(unavailable, i, step.TargetUnitId),
                    []));
                continue;
            }

            var actor = working.Battle.Find(actorId)!;
            if (actor.Dead)
            {
                steps.Add(new ActionStepPreview(
                    i,
                    step.ActionId,
                    definition.LockSlot,
                    new ActionReject(ActionRejectCode.ActorDead, i, step.TargetUnitId),
                    []));
                continue;
            }

            var code = definition.CheckLegality(ctx, actor, step);
            if (code is ActionRejectCode c)
            {
                steps.Add(new ActionStepPreview(
                    i,
                    step.ActionId,
                    definition.LockSlot,
                    new ActionReject(c, i, step.TargetUnitId),
                    []));
                continue;
            }

            ctx.BeginPreviewStep();
            definition.Resolve(ctx, actor, step);
            var effects = ctx.EndPreviewStep();
            steps.Add(new ActionStepPreview(i, step.ActionId, definition.LockSlot, null, effects));
        }

        return new PlanPreview(Accepted: true, Reject: null, Steps: steps);
    }

    public IReadOnlyList<ActionStepOutcome> Execute(TimingContext timing, UnitId actorId, KernelPlan plan)
    {
        var ctx = new ActionContext(timing, _registry, _skills, _capabilities, _modules, _orderActions, isPreview: false);
        var outcomes = new List<ActionStepOutcome>();
        var usedLocks = new HashSet<ActionLockSlot>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            if (!_registry.TryGet(step.ActionId, out var definition))
            {
                var reject = ActionRejectCode.UnknownAction;
                ctx.Emit(new ActionSkipped(step.ActionId, reject));
                outcomes.Add(new ActionStepOutcome(i, step.ActionId, ActionLockSlot.Prep, false, reject));
                continue;
            }

            if (CheckAvailability(definition) is ActionRejectCode unavailable)
            {
                ctx.Emit(new ActionSkipped(step.ActionId, unavailable));
                outcomes.Add(new ActionStepOutcome(i, step.ActionId, definition.LockSlot, false, unavailable));
                continue;
            }

            if (!usedLocks.Add(definition.LockSlot))
            {
                var reject = ActionRejectCode.LockAlreadyUsed;
                ctx.Emit(new ActionSkipped(step.ActionId, reject));
                outcomes.Add(new ActionStepOutcome(i, step.ActionId, definition.LockSlot, false, reject));
                continue;
            }

            var actor = ctx.Find(actorId)!;
            if (actor.Dead)
            {
                var reject = ActionRejectCode.ActorDead;
                ctx.Emit(new ActionSkipped(step.ActionId, reject));
                outcomes.Add(new ActionStepOutcome(i, step.ActionId, definition.LockSlot, false, reject));
                continue;
            }

            var code = definition.CheckLegality(ctx, actor, step);
            if (code is ActionRejectCode c)
            {
                ctx.Emit(new ActionSkipped(step.ActionId, c));
                outcomes.Add(new ActionStepOutcome(i, step.ActionId, definition.LockSlot, false, c));
                continue;
            }

            ctx.Emit(new ActionStepExecuted(step.ActionId, definition.LockSlot, step.TargetUnitId));
            definition.Resolve(ctx, actor, step);
            outcomes.Add(new ActionStepOutcome(i, step.ActionId, definition.LockSlot, true, null));
        }

        return outcomes;
    }

    private ActionContext CreatePreviewContext(MatchState state)
    {
        var timing = new TimingContext(state, new DeterministicRng(state.Meta.Seed), _policies, []);
        return new ActionContext(timing, _registry, _skills, _capabilities, _modules, _orderActions, isPreview: true);
    }
}

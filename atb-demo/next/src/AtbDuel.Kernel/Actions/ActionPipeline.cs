namespace AtbDuel.Kernel;

/// <summary>
/// Generic action/effect pipeline. Submission gate, preview and execution are all consumers
/// of ONE ordered <see cref="Simulate"/>: it sequences every step's legality rules and effect
/// application in a single place, so the same plan always yields the same verdict. The preview
/// context (clone, no event emission, no RNG) makes <c>Simulate</c> a prediction; the real
/// context makes the same code the authoritative execution. At execution time a step that has
/// become invalid is recorded as a skip (no rollback), preserving the prediction/fact split.
/// </summary>
internal sealed class ActionPipeline
{
    private readonly ActionRegistry _registry;
    private readonly TimingPolicySet _policies;
    private readonly CapabilityRegistry _capabilities;
    private readonly ModuleKindRegistry _modules;
    private readonly IOrderActionPort? _orderActions;

    public ActionPipeline(
        ActionRegistry registry,
        TimingPolicySet policies,
        CapabilityRegistry capabilities,
        ModuleKindRegistry modules,
        IOrderActionPort? orderActions = null)
    {
        _registry = registry;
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

    /// <summary>
    /// The single ordered simulation of a plan. It is the ONLY place that sequences the legality
    /// rules (registry / availability / lock / dead / CheckLegality) and effect application
    /// (Resolve). Submission gate, preview and execution are all consumers of this one method;
    /// isPreview (carried by ctx) controls only whether events/RNG touch the real world —
    /// the verdict (reject code per step) is identical across all three.
    /// </summary>
    private readonly record struct SimStep(
        int Index,
        string ActionId,
        ActionLockSlot? LockSlot,
        ActionRejectCode? Reject,
        IReadOnlyList<PreviewEffect> Effects);

    /// <summary>
    /// Structural checks (registry / availability / lock) run as a separate first pass over the
    /// WHOLE plan before any legality check. This preserves the established contract that a
    /// lock conflict at a later step is reported before a target error at an earlier step —
    /// structural validity outranks situational legality. Returns the resolved definitions.
    /// </summary>
    private SimStep? CheckStructure(KernelPlan plan, ActionContext ctx)
    {
        var usedLocks = new HashSet<ActionLockSlot>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            if (!_registry.TryGet(step.ActionId, out var definition))
            {
                EmitSkipOrIgnore(ctx, step.ActionId, ActionRejectCode.UnknownAction);
                return new SimStep(i, step.ActionId, null, ActionRejectCode.UnknownAction, []);
            }

            if (CheckAvailability(definition) is ActionRejectCode unavailable)
            {
                EmitSkipOrIgnore(ctx, step.ActionId, unavailable);
                return new SimStep(i, step.ActionId, definition.LockSlot, unavailable, []);
            }

            if (!usedLocks.Add(definition.LockSlot))
            {
                EmitSkipOrIgnore(ctx, step.ActionId, ActionRejectCode.LockAlreadyUsed);
                return new SimStep(i, step.ActionId, definition.LockSlot, ActionRejectCode.LockAlreadyUsed, []);
            }
        }
        return null;
    }

    /// <summary>
    /// resolveLast: the submission gate decides legality only and must not apply the FINAL
    /// step's effects (nothing depends on them, and resolving it would consume external port
    /// calls / produce effects that belong to the preview or execution phase). Preview and
    /// execution resolve every step. Legality checking itself is identical in all consumers.
    ///
    /// onStep (G3): optional read-only capture of the state AFTER each step. It is a pure
    /// observer — the three existing consumers pass null, so their behaviour is unchanged.
    /// The G3 trail passes it to build per-step snapshots without a second rule engine.
    /// </summary>
    private IReadOnlyList<SimStep> Simulate(
        ActionContext ctx,
        UnitId actorId,
        KernelPlan plan,
        bool resolveLast,
        Action<int, MatchState>? onStep = null)
    {
        // Pass 1: whole-plan structural validity, before any state-dependent legality check.
        var structural = CheckStructure(plan, ctx);
        if (structural is SimStep bad)
        {
            onStep?.Invoke(bad.Index, ctx.State);
            return [bad];
        }

        // Pass 2: ordered legality + effects. Re-fetch the actor each step: an earlier step
        // (e.g. swap) may have moved it, so later steps see the simulated post-state.
        var results = new List<SimStep>(plan.Steps.Count);
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            _registry.TryGet(step.ActionId, out var definition); // guaranteed by pass 1
            if (!ctx.HasRegisteredActionSlot(actorId, definition.LockSlot))
            {
                results.Add(new SimStep(i, step.ActionId, definition.LockSlot, ActionRejectCode.ModuleUnavailable, []));
                EmitSkipOrIgnore(ctx, step.ActionId, ActionRejectCode.ModuleUnavailable);
                onStep?.Invoke(i, ctx.State);
                continue;
            }

            var actor = ctx.Find(actorId)!;
            var actorFact = ctx.Facts.Query(StateSubjects.Unit(actorId));
            if (actorFact.Dead)
            {
                results.Add(new SimStep(i, step.ActionId, definition.LockSlot, ActionRejectCode.ActorDead, []));
                EmitSkipOrIgnore(ctx, step.ActionId, ActionRejectCode.ActorDead);
                onStep?.Invoke(i, ctx.State);
                continue;
            }

            if (actorFact.Frozen)
            {
                results.Add(new SimStep(i, step.ActionId, definition.LockSlot, ActionRejectCode.ActorFrozen, []));
                EmitSkipOrIgnore(ctx, step.ActionId, ActionRejectCode.ActorFrozen);
                onStep?.Invoke(i, ctx.State);
                continue;
            }

            if (definition.CheckLegality(ctx, actor, step) is ActionRejectCode reject)
            {
                results.Add(new SimStep(i, step.ActionId, definition.LockSlot, reject, []));
                EmitSkipOrIgnore(ctx, step.ActionId, reject);
                onStep?.Invoke(i, ctx.State);
                continue;
            }

            // Legal step: apply effects when this step is needed (all steps for preview/execute;
            // all but the final one for the submission gate). No later step depends on the final
            // step's effect, so skipping it at the gate avoids consuming external port calls.
            var shouldResolve = resolveLast || i < plan.Steps.Count - 1;
            if (!shouldResolve)
            {
                results.Add(new SimStep(i, step.ActionId, definition.LockSlot, null, []));
                onStep?.Invoke(i, ctx.State);
                continue;
            }

            if (!ctx.IsPreview)
            {
                ctx.Emit(new ActionStepExecuted(step.ActionId, definition.LockSlot, step.TargetUnitId));
            }

            IReadOnlyList<PreviewEffect> effects = [];
            if (ctx.IsPreview)
            {
                ctx.BeginPreviewStep();
                definition.Resolve(ctx, actor, step);
                effects = ctx.EndPreviewStep();
            }
            else
            {
                definition.Resolve(ctx, actor, step);
            }

            results.Add(new SimStep(i, step.ActionId, definition.LockSlot, null, effects));
            onStep?.Invoke(i, ctx.State);
            if (ctx.AbortRemainingStepsRequested)
            {
                break;
            }
        }

        return results;
    }

    /// <summary>Skips are facts and only exist in real execution; preview must not emit.</summary>
    private static void EmitSkipOrIgnore(ActionContext ctx, string actionId, ActionRejectCode code)
    {
        if (!ctx.IsPreview)
        {
            ctx.Emit(new ActionSkipped(actionId, code));
        }
    }

    private static ActionReject? FirstReject(IReadOnlyList<SimStep> steps, KernelPlan plan)
    {
        foreach (var step in steps)
        {
            if (step.Reject is ActionRejectCode code)
            {
                var target = step.Index >= 0 && step.Index < plan.Steps.Count
                    ? plan.Steps[step.Index].TargetUnitId
                    : null;
                return new ActionReject(code, step.Index, target);
            }
        }
        return null;
    }

    public ActionReject? CheckSubmission(MatchState state, UnitId actorId, KernelPlan plan)
    {
        if (plan.Steps.Count == 0)
        {
            return null;
        }

        var view = state.Clone();
        var ctx = CreatePreviewContext(view);
        return FirstReject(Simulate(ctx, actorId, plan, resolveLast: false), plan);
    }

    public PlanPreview PreviewPlan(MatchState state, UnitId actorId, KernelPlan plan)
    {
        var working = state.Clone();
        var ctx = CreatePreviewContext(working);
        var sim = Simulate(ctx, actorId, plan, resolveLast: true);
        var steps = ProjectSteps(sim, plan);
        var rejection = FirstReject(sim, plan);
        return new PlanPreview(Accepted: rejection is null, Reject: rejection, Steps: steps);
    }

    /// <summary>
    /// G3 kernel base: the SAME Simulate as submission/preview/execution, but capturing a
    /// read-only snapshot of the working state after each step. Runs entirely on a clone with
    /// a preview context (no events, no RNG), so the real match is never touched. Rejecting
    /// steps leave the state unchanged; their snapshot equals the previous step's AFTER.
    /// </summary>
    internal SimulationTrace SimulateTrace(MatchState state, UnitId actorId, KernelPlan plan)
    {
        var working = state.Clone();
        var ctx = CreatePreviewContext(working);
        var snapshots = new Dictionary<int, SimulationSnapshot>();
        var sim = Simulate(ctx, actorId, plan, resolveLast: true,
            onStep: (index, stepState) => snapshots[index] = SimulationSnapshot.Capture(stepState));
        var steps = ProjectSteps(sim, plan);
        var frames = steps.Select(step => new SimulationFrame(
            step.StepIndex,
            step.ActionId,
            step.LockSlot,
            step.Reject,
            step.Effects,
            snapshots.TryGetValue(step.StepIndex, out var after)
                ? after
                : SimulationSnapshot.Capture(state))).ToArray();
        return new SimulationTrace(steps, frames, working);
    }

    /// <summary>
    /// W4: candidates are read from the same facts/registry source derivation as legality.
    /// The pipeline's registry only supplies the action-definition catalog for this snapshot;
    /// whether a source is present is decided by the pushed registration and its live facts.
    /// </summary>
    internal IReadOnlyList<DerivedActionSource> DeriveSources(MatchState state, UnitId actorId)
        => ActionSourceDeriver.Derive(state, _registry, actorId);

    private static ActionStepPreview[] ProjectSteps(IReadOnlyList<SimStep> sim, KernelPlan plan)
        => sim.Select(s => new ActionStepPreview(
            s.Index, s.ActionId, s.LockSlot,
            s.Reject is ActionRejectCode code
                ? new ActionReject(code, s.Index, plan.Steps[s.Index].TargetUnitId)
                : null,
            s.Effects)).ToArray();

    public IReadOnlyList<ActionStepOutcome> Execute(TimingContext timing, UnitId actorId, KernelPlan plan)
    {
        var ctx = new ActionContext(timing, _registry, _capabilities, _modules, _orderActions, isPreview: false);
        var sim = Simulate(ctx, actorId, plan, resolveLast: true);
        return sim.Select(s => new ActionStepOutcome(
            s.Index,
            s.ActionId,
            s.LockSlot ?? ActionLockSlot.Prep,
            s.Reject is null,
            s.Reject)).ToArray();
    }

    private ActionContext CreatePreviewContext(MatchState state)
    {
        var timing = new TimingContext(state, new DeterministicRng(state.Meta.Seed), _policies);
        return new ActionContext(timing, _registry, _capabilities, _modules, _orderActions, isPreview: true);
    }
}

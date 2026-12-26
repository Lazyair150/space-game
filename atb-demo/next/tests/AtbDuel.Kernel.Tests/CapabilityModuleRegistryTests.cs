using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class CapabilityModuleRegistryTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 1, 1, 1);

    private static readonly IReadOnlyDictionary<string, SkillProfile> Skills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 1, TargetMode.Single, EffectKind.Damage, 3, 1, false),
        };

    private static UnitSeed[] Units()
    {
        return
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 10, currentWeapon: Blade),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 100, maxHp: 10, currentWeapon: Blade),
        ];
    }

    private static KernelMatch PendingMatch(
        CapabilityRegistry? capabilities = null,
        ModuleKindRegistry? modules = null,
        ActionRegistry? actions = null)
    {
        var match = KernelMatch.Create(
            1,
            Units(),
            actions: actions,
            skills: Skills,
            capabilities: capabilities,
            modules: modules);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return match;
    }

    private sealed class GatedAction(string actionId, string? capability = null, string? moduleKind = null) : IActionDefinition
    {
        public string ActionId => actionId;
        public ActionLockSlot LockSlot => ActionLockSlot.Prep;
        public string? RequiredCapability => capability;
        public string? RequiredModuleKind => moduleKind;

        public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
            => step.TargetUnitId is null ? null : ActionRejectCode.TargetNotAllowed;

        public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
        {
            // Gated no-op action: availability is the only behavior under test.
        }
    }

    [Fact]
    public void Baseline_capabilities_are_available_and_unknown_capabilities_are_unregistered()
    {
        Assert.All(KernelCapabilities.BaselineIds, id =>
            Assert.Equal(CapabilityAvailability.Available, CapabilityRegistry.Baseline.Query(id)));
        Assert.Equal(CapabilityAvailability.Unregistered, CapabilityRegistry.Baseline.Query("test.missing"));
        Assert.Equal(CapabilityAvailability.Unregistered, CapabilityRegistry.Baseline.Query(null));
        Assert.Equal(CapabilityAvailability.Unregistered, CapabilityRegistry.Empty.Query(KernelCapabilities.CombatAttack));

        Assert.All(KernelCapabilities.BaselineIds, id =>
            Assert.True(KernelRuleset.Baseline.EffectiveCapabilities.IsAvailable(id)));
        Assert.Empty(KernelRuleset.Baseline.EffectiveModules.Registrations);
    }

    [Fact]
    public void Capability_registry_is_immutable_and_reports_disabled_and_removed_states()
    {
        var baseline = CapabilityRegistry.Baseline;
        var disabled = baseline.WithDisabled(KernelCapabilities.CombatUseSkill);

        Assert.Equal(CapabilityAvailability.Disabled, disabled.Query(KernelCapabilities.CombatUseSkill));
        Assert.Equal(CapabilityAvailability.Available, baseline.Query(KernelCapabilities.CombatUseSkill));
        Assert.True(disabled.IsAvailable(KernelCapabilities.CombatAttack));

        var restored = disabled.WithEnabled(KernelCapabilities.CombatUseSkill);
        Assert.Equal(CapabilityAvailability.Available, restored.Query(KernelCapabilities.CombatUseSkill));
        Assert.Equal(CapabilityAvailability.Disabled, disabled.Query(KernelCapabilities.CombatUseSkill));

        var removed = baseline.Without(KernelCapabilities.CombatUseSkill);
        Assert.Equal(CapabilityAvailability.Unregistered, removed.Query(KernelCapabilities.CombatUseSkill));
        Assert.Equal(CapabilityAvailability.Available, baseline.Query(KernelCapabilities.CombatUseSkill));

        var custom = baseline.WithEnabled("test.gate");
        Assert.Equal(CapabilityAvailability.Available, custom.Query("test.gate"));
        Assert.Equal(CapabilityAvailability.Unregistered, baseline.Query("test.gate"));
    }

    [Fact]
    public void Disabling_a_baseline_capability_blocks_only_that_action()
    {
        var match = PendingMatch(capabilities: CapabilityRegistry.Baseline.WithDisabled(KernelCapabilities.CombatUseSkill));
        var revision = match.Revision;
        var eventCount = match.Events.Count;

        var skillPlan = new KernelPlan([new PlanStep(BaselineActions.CombatUseSkill, Id(2))]);
        var preview = match.PreviewPlan(skillPlan);
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.CapabilityUnavailable, preview.Reject!.Code);
        Assert.Equal(0, preview.Reject.StepIndex);

        var skillSubmission = match.SubmitPlan(skillPlan);
        Assert.False(skillSubmission.Accepted);
        Assert.Equal(ActionRejectCode.CapabilityUnavailable, skillSubmission.Reject!.Code);
        Assert.Equal(revision, match.Revision);
        Assert.Equal(eventCount, match.Events.Count);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);

        var attackPlan = new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]);
        var attack = match.SubmitPlan(attackPlan);
        Assert.True(attack.Accepted, attack.Reject?.ToString());
        Assert.Equal(revision + 1, match.Revision);
        Assert.True(match.Events.Count > eventCount);
        Assert.Null(match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Unregistered_and_disabled_capabilities_reject_custom_action_until_enabled()
    {
        var gate = new GatedAction("test.gate", capability: "test.gate.cap");
        var actions = ActionRegistry.Default.With(gate);

        void AssertRejected(CapabilityRegistry capabilities)
        {
            var match = PendingMatch(capabilities: capabilities, actions: actions);
            var revision = match.Revision;
            var events = match.Events.Count;
            var plan = new KernelPlan([new PlanStep("test.gate")]);

            var preview = match.PreviewPlan(plan);
            Assert.False(preview.Accepted);
            Assert.Equal(ActionRejectCode.CapabilityUnavailable, preview.Reject!.Code);
            Assert.Equal(0, preview.Reject.StepIndex);

            var submission = match.SubmitPlan(plan);
            Assert.False(submission.Accepted);
            Assert.Equal(ActionRejectCode.CapabilityUnavailable, submission.Reject!.Code);
            Assert.Equal(revision, match.Revision);
            Assert.Equal(events, match.Events.Count);
        }

        AssertRejected(CapabilityRegistry.Baseline);
        AssertRejected(CapabilityRegistry.Baseline.WithEnabled("test.gate.cap").WithDisabled("test.gate.cap"));
        AssertRejected(CapabilityRegistry.Baseline.WithEnabled("test.gate.cap").Without("test.gate.cap"));

        var enabled = PendingMatch(
            capabilities: CapabilityRegistry.Baseline.WithEnabled("test.gate.cap"),
            actions: actions);
        var accepted = enabled.SubmitPlan(new KernelPlan([new PlanStep("test.gate")]));
        Assert.True(accepted.Accepted, accepted.Reject?.ToString());
        Assert.Contains(enabled.Events, e => e.Event is ActionStepExecuted { ActionId: "test.gate" });
    }

    [Fact]
    public void Composite_plan_with_unavailable_capability_is_rejected_atomically_at_the_step_index()
    {
        var gate = new GatedAction("test.gate", capability: "test.gate.cap");
        var actions = ActionRegistry.Default.With(gate);
        var match = PendingMatch(capabilities: CapabilityRegistry.Baseline, actions: actions);
        var revision = match.Revision;
        var events = match.Events.Count;

        var plan = new KernelPlan(
        [
            new PlanStep(BaselineActions.CombatAttack, Id(2)),
            new PlanStep("test.gate"),
        ]);

        var preview = match.PreviewPlan(plan);
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.CapabilityUnavailable, preview.Reject!.Code);
        Assert.Equal(1, preview.Reject.StepIndex);

        var submission = match.SubmitPlan(plan);
        Assert.False(submission.Accepted);
        Assert.Equal(ActionRejectCode.CapabilityUnavailable, submission.Reject!.Code);
        Assert.Equal(1, submission.Reject.StepIndex);
        Assert.Equal(revision, match.Revision);
        Assert.Equal(events, match.Events.Count);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.Equal(10, match.State.Battle.Find(Id(2))!.Hp);

        var attackOnly = match.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]));
        Assert.True(attackOnly.Accepted, attackOnly.Reject?.ToString());
        Assert.Equal(9, match.State.Battle.Find(Id(2))!.Hp);
    }

    [Fact]
    public void Module_registry_requires_registration_enabled_flag_and_capabilities()
    {
        var registry = ModuleKindRegistry.Empty;
        Assert.Empty(registry.Registrations);
        Assert.Null(registry.Find("test.order-board"));
        Assert.Equal(ModuleAvailability.Unregistered, registry.Query("test.order-board", CapabilityRegistry.Baseline));
        Assert.Equal(ModuleAvailability.Unregistered, registry.Query(null, CapabilityRegistry.Baseline));

        var registration = new ModuleKindRegistration(
            "test.order-board",
            ["core.combat.use-skill", "core.combat.attack"]);
        var withModule = registry.With(registration);

        Assert.Equal(ModuleAvailability.Available, withModule.Query("test.order-board", CapabilityRegistry.Baseline));
        Assert.Equal(
            [KernelCapabilities.CombatAttack, KernelCapabilities.CombatUseSkill],
            withModule.Find("test.order-board")!.RequiredCapabilities);
        Assert.Empty(registry.Registrations);

        var missingCapability = withModule.Query(
            "test.order-board",
            CapabilityRegistry.Baseline.WithDisabled(KernelCapabilities.CombatUseSkill));
        Assert.Equal(ModuleAvailability.MissingCapability, missingCapability);

        var disabled = withModule.WithDisabled("test.order-board");
        Assert.Equal(ModuleAvailability.Disabled, disabled.Query("test.order-board", CapabilityRegistry.Baseline));
        Assert.Equal(ModuleAvailability.Available, withModule.Query("test.order-board", CapabilityRegistry.Baseline));

        var reenabled = disabled.WithEnabled("test.order-board");
        Assert.Equal(ModuleAvailability.Available, reenabled.Query("test.order-board", CapabilityRegistry.Baseline));
    }

    [Fact]
    public void Module_gated_action_is_rejected_in_every_unavailable_state_without_blocking_other_actions()
    {
        var gate = new GatedAction("test.order", moduleKind: "test.order-board");
        var actions = ActionRegistry.Default.With(gate);
        var moduleRegistry = ModuleKindRegistry.Empty.With(
            new ModuleKindRegistration("test.order-board", [KernelCapabilities.CombatUseSkill]));

        void AssertModuleUnavailable(CapabilityRegistry capabilities, ModuleKindRegistry modules)
        {
            var match = PendingMatch(capabilities: capabilities, modules: modules, actions: actions);
            var revision = match.Revision;
            var events = match.Events.Count;
            var plan = new KernelPlan([new PlanStep("test.order")]);

            var preview = match.PreviewPlan(plan);
            Assert.False(preview.Accepted);
            Assert.Equal(ActionRejectCode.ModuleUnavailable, preview.Reject!.Code);

            var submission = match.SubmitPlan(plan);
            Assert.False(submission.Accepted);
            Assert.Equal(ActionRejectCode.ModuleUnavailable, submission.Reject!.Code);
            Assert.Equal(revision, match.Revision);
            Assert.Equal(events, match.Events.Count);
        }

        // Unregistered module.
        AssertModuleUnavailable(CapabilityRegistry.Baseline, ModuleKindRegistry.Empty);

        // Registered and enabled, but a required capability is disabled.
        AssertModuleUnavailable(
            CapabilityRegistry.Baseline.WithDisabled(KernelCapabilities.CombatUseSkill),
            moduleRegistry);

        // Registered but disabled, even though all required capabilities are available.
        AssertModuleUnavailable(CapabilityRegistry.Baseline, moduleRegistry.WithDisabled("test.order-board"));

        // Closed module does not block unrelated baseline actions.
        var closedMatch = PendingMatch(
            capabilities: CapabilityRegistry.Baseline,
            modules: moduleRegistry.WithDisabled("test.order-board"),
            actions: actions);
        Assert.False(closedMatch.SubmitPlan(new KernelPlan([new PlanStep("test.order")])).Accepted);
        var attack = closedMatch.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]));
        Assert.True(attack.Accepted, attack.Reject?.ToString());

        // Enabled module with required capability available accepts the action.
        var open = PendingMatch(CapabilityRegistry.Baseline, moduleRegistry, actions);
        var accepted = open.SubmitPlan(new KernelPlan([new PlanStep("test.order")]));
        Assert.True(accepted.Accepted, accepted.Reject?.ToString());
        Assert.Contains(open.Events, e => e.Event is ActionStepExecuted { ActionId: "test.order" });
    }

    [Fact]
    public void Capability_gate_is_checked_before_module_gate()
    {
        var gate = new GatedAction(
            "test.both",
            capability: "test.gate.cap",
            moduleKind: "test.order-board");
        var actions = ActionRegistry.Default.With(gate);
        var moduleRegistry = ModuleKindRegistry.Empty.With(
            new ModuleKindRegistration("test.order-board", ["test.gate.cap"]));
        var plan = new KernelPlan([new PlanStep("test.both")]);

        var neither = PendingMatch(capabilities: CapabilityRegistry.Baseline, modules: ModuleKindRegistry.Empty, actions: actions);
        Assert.Equal(ActionRejectCode.CapabilityUnavailable, neither.SubmitPlan(plan).Reject!.Code);

        var capabilityOnly = PendingMatch(
            capabilities: CapabilityRegistry.Baseline.WithEnabled("test.gate.cap"),
            modules: ModuleKindRegistry.Empty,
            actions: actions);
        Assert.Equal(ActionRejectCode.ModuleUnavailable, capabilityOnly.SubmitPlan(plan).Reject!.Code);

        var both = PendingMatch(
            capabilities: CapabilityRegistry.Baseline.WithEnabled("test.gate.cap"),
            modules: moduleRegistry,
            actions: actions);
        Assert.True(both.SubmitPlan(plan).Accepted);
    }

    [Fact]
    public void Registries_validate_identifiers_duplicates_and_arguments()
    {
        Assert.Throws<ArgumentException>(() => CapabilityRegistry.Baseline.WithEnabled(" "));
        Assert.Throws<ArgumentException>(() => CapabilityRegistry.Baseline.WithDisabled(""));
        Assert.Throws<ArgumentException>(() => CapabilityRegistry.Baseline.Without(" "));

        Assert.Throws<ArgumentException>(() => ModuleKindRegistry.Empty.With(new ModuleKindRegistration("", [])));
        Assert.Throws<ArgumentException>(() =>
            ModuleKindRegistry.Empty.With(new ModuleKindRegistration("test.module", [" "])));

        var registry = ModuleKindRegistry.Empty.With(new ModuleKindRegistration("test.module", []));
        Assert.Throws<ArgumentException>(() =>
            registry.With(new ModuleKindRegistration("test.module", [])));
        Assert.Throws<ArgumentException>(() => registry.WithEnabled("test.unknown"));
        Assert.Throws<ArgumentException>(() => registry.WithDisabled("test.unknown"));
        Assert.Throws<ArgumentNullException>(() => registry.Query("test.module", null!));
        Assert.Throws<ArgumentNullException>(() => ModuleKindRegistry.Empty.With(null!));
    }

    [Fact]
    public void Replay_uses_capability_and_module_registries_from_the_ruleset()
    {
        var gate = new GatedAction("test.gate", capability: "test.gate.cap", moduleKind: "test.order-board");
        var actions = ActionRegistry.Default.With(gate);
        var capabilities = CapabilityRegistry.Baseline.WithEnabled("test.gate.cap");
        var modules = ModuleKindRegistry.Empty.With(
            new ModuleKindRegistration("test.order-board", ["test.gate.cap"]));
        const string rulesetId = "test.caps.v1";

        var match = KernelMatch.Create(
            9,
            Units(),
            actions: actions,
            skills: Skills,
            rulesetId: rulesetId,
            capabilities: capabilities,
            modules: modules);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.SubmitPlan(new KernelPlan([new PlanStep("test.gate")])).Accepted);
        var log = match.ExportReplay();

        var correctRuleset = new KernelRuleset(rulesetId, TimingPolicySet.Default, actions, capabilities, modules);
        var rebuilt = KernelMatch.Replay(log, correctRuleset);
        Assert.True(rebuilt.Ok, rebuilt.Failure?.ToString());
        Assert.Equal(match.State.Battle.PhaseId, rebuilt.Match!.State.Battle.PhaseId);
        Assert.Equal(log.FinalDigest, rebuilt.Match.ExportReplay().FinalDigest);

        var missingCapabilities = new KernelRuleset(rulesetId, TimingPolicySet.Default, actions);
        var missingCapResult = KernelMatch.Replay(log, missingCapabilities);
        Assert.False(missingCapResult.Ok);
        Assert.Equal(ReplayFailureCode.CommandRejected, missingCapResult.Failure!.Code);
        Assert.Equal(2, missingCapResult.Failure.CommandIndex);

        var missingModules = new KernelRuleset(rulesetId, TimingPolicySet.Default, actions, capabilities);
        var missingModuleResult = KernelMatch.Replay(log, missingModules);
        Assert.False(missingModuleResult.Ok);
        Assert.Equal(ReplayFailureCode.CommandRejected, missingModuleResult.Failure!.Code);
        Assert.Equal(2, missingModuleResult.Failure.CommandIndex);
    }
}

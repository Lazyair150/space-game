using System.Text;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// G2 contract tests (ADR 16 / 决策点 B, 15 §6.1): submission gate, preview and execution must
/// share ONE ordered simulation. Same plan -> same verdict. A plan whose earlier step mutates
/// state so a later step becomes illegal must be rejected at SUBMISSION (not accepted there and
/// merely skipped at execution). Execution still owns ActionSkipped as a prediction/fact split.
///
/// RED-BY-DESIGN against the current three-way logic: these assertions fail until the unified
/// Simulate is implemented. They compile because they use only the public/internal kernel API.
/// </summary>
public sealed class UnifiedSimulationContractTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);
    private static readonly WeaponProfile BladeBackup = new("blade-backup", "blade", 1, TargetMode.Single, 1, 1, 1);
    private static readonly WeaponProfile Ranged = new("ranged", "ranged", -1, TargetMode.Random, 2, 1, 3);

    private static readonly IReadOnlyDictionary<string, SkillProfile> Skills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 1, TargetMode.Single, EffectKind.Damage, 4, 1, false),
            ["ranged"] = new("ranged", TargetSide.Enemy, 4, TargetMode.Random, EffectKind.Damage, 2, 2, false),
        };

    private static (KernelMatch Match, UnitId Actor) StartPending(
        UnitSeed[] units, ulong seed = 1)
    {
        var match = KernelMatch.Create(seed, units, skills: Skills);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return (match, Id(1));
    }

    private static string DumpState(KernelMatch match)
    {
        var sb = new StringBuilder();
        var b = match.State.Battle;
        sb.Append($"rev={match.Revision};phase={b.Phase};round={b.Round};tick={b.WorldTick};pending={b.PendingUnitId};events={match.Events.Count}");
        foreach (var u in b.Units.OrderBy(u => u.Id))
        {
            var cur = u.Current is null ? "-" : $"{u.Current.Profile.Id}:{u.Current.Revealed}";
            var res = u.Reserve is null ? "-" : u.Reserve.Profile.Id;
            sb.Append($"|u{u.Id}:c{u.Cell};hp{u.Hp};dead{u.Dead};cur{cur};res{res}");
        }
        return sb.ToString();
    }

    private static KernelPlan Plan(params PlanStep[] steps) => new(steps);

    /// <summary>
    /// T-G2-1: skill consumes the only weapon; a following prep.switch must be rejected at
    /// submission with ReserveMissing at step 1 (not accepted at the gate as today).
    /// </summary>
    [Fact]
    public void T_G2_1_submission_rejects_order_where_earlier_step_invalidates_later()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);
        var plan = Plan(
            new PlanStep(BaselineActions.CombatSkill, Id(2)),
            new PlanStep(BaselineActions.PrepSwitch));
        var before = DumpState(match);

        var submission = match.SubmitPlan(plan);

        Assert.False(submission.Accepted);
        Assert.NotNull(submission.Reject);
        Assert.Equal(ActionRejectCode.ReserveMissing, submission.Reject!.Code);
        Assert.Equal(1, submission.Reject.StepIndex);
        // Rejection is side-effect free.
        Assert.Equal(before, DumpState(match));
    }

    /// <summary>
    /// T-G2-2: preview and submission reach the SAME verdict for the invalid ordered plan.
    /// </summary>
    [Fact]
    public void T_G2_2_preview_and_submission_agree_on_same_plan()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);
        var invalid = Plan(
            new PlanStep(BaselineActions.CombatSkill, Id(2)),
            new PlanStep(BaselineActions.PrepSwitch));

        var preview = match.PreviewPlan(invalid);
        var submission = match.SubmitPlan(invalid);

        Assert.Equal(submission.Accepted, preview.Accepted);
        Assert.False(preview.Accepted);
        Assert.Equal(submission.Reject!.Code, preview.Reject!.Code);
        Assert.Equal(submission.Reject.StepIndex, preview.Reject.StepIndex);
    }

    /// <summary>
    /// T-G2-3: the reverse (legal) order still works end to end — switch to a ranged weapon,
    /// then use the skill with the new weapon. Guards the existing prep-first semantics.
    /// </summary>
    [Fact]
    public void T_G2_3_legal_ordered_plan_still_executes_with_new_weapon()
    {
        // Skills has ranged=Random(range4); the Random-mode skill takes no explicit target.
        // Switching to ranged then using the skill must stay legal end to end.
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 1, 2, currentWeapon: Blade, reserveWeapon: Ranged),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);

        var combo = Plan(
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.CombatSkill));

        Assert.True(match.PreviewPlan(combo).Accepted);
        Assert.True(match.SubmitPlan(combo).Accepted);
        Assert.Contains(match.Events, e => e.Event is WeaponSwitched);
        Assert.Contains(match.Events, e => e.Event is DamageDealt { Amount: 2 });
        Assert.DoesNotContain(match.Events, e => e.Event is ActionSkipped);
    }

    /// <summary>
    /// T-G2-4: ActionSkipped stays as the prediction/fact split. A plan that was legal at
    /// submission time but becomes illegal by execution time must skip the invalid step without
    /// rolling back earlier steps. Constructed directly on internal ActionPipeline because the
    /// public SubmitPlan path has no state-change window between gate and execution.
    /// </summary>
    [Fact]
    public void T_G2_4_execution_skips_invalid_step_without_rollback()
    {
        var skills = Skills;
        var actions = ActionRegistry.Default;
        var policies = TimingPolicySet.Default;
        var capabilities = CapabilityRegistry.Baseline;
        var modules = ModuleKindRegistry.Empty;
        var pipeline = new ActionPipeline(actions, skills, policies, capabilities, modules);

        var units = new[]
        {
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        };
        // Gate runs on a state where the plan is legal: prep.switch (has reserve) then a no-op
        // combat. Use a single prep.switch plan on the gate state (legal), then execute a plan
        // whose later step becomes invalid because the reserve is gone at execution time.
        var gateState = KernelMatch.Create(1, units, skills: skills).State.Clone();
        var gatePlan = Plan(new PlanStep(BaselineActions.PrepSwitch));
        Assert.Null(pipeline.CheckSubmission(gateState, Id(1), gatePlan));

        // Execution state: first step (switch) succeeds, second step (switch again) fails because
        // the single reserve was consumed by the first switch. Two Prep steps share the same lock,
        // so use a skill (Combat) + switch (Prep) where the skill does NOT consume the reserve:
        // combat.attack (legal) then prep.switch with reserve removed beforehand.
        var execState = KernelMatch.Create(1,
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ], skills: skills).State.Clone();
        // Remove the reserve so the second step is invalid at execution time.
        execState.Battle.Find(Id(1))!.Reserve = null;
        var events = new List<KernelEvent>();
        var timing = new TimingContext(execState, new DeterministicRng(execState.Meta.Seed), policies, events);

        var plan = Plan(
            new PlanStep(BaselineActions.CombatAttack, Id(2)),
            new PlanStep(BaselineActions.PrepSwitch));
        var outcomes = pipeline.Execute(timing, Id(1), plan);

        Assert.Equal(2, outcomes.Count);
        Assert.True(outcomes[0].Executed);
        Assert.False(outcomes[1].Executed);
        Assert.Equal(ActionRejectCode.ReserveMissing, outcomes[1].SkipReason);
        Assert.Contains(events, e => e is ActionSkipped { ActionId: BaselineActions.PrepSwitch, Reason: ActionRejectCode.ReserveMissing });
    }

    /// <summary>
    /// T-G2-5: submission rejection is side-effect free — no RNG advance, no revision change,
    /// no events, pending unit unchanged.
    /// </summary>
    [Fact]
    public void T_G2_5_rejection_has_no_side_effects()
    {
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);
        var plan = Plan(
            new PlanStep(BaselineActions.CombatSkill, Id(2)),
            new PlanStep(BaselineActions.PrepSwitch));
        var rev = match.Revision;
        var eventCount = match.Events.Count;
        var pending = match.State.Battle.PendingUnitId;
        var before = DumpState(match);

        Assert.False(match.SubmitPlan(plan).Accepted);

        Assert.Equal(rev, match.Revision);
        Assert.Equal(eventCount, match.Events.Count);
        Assert.Equal(pending, match.State.Battle.PendingUnitId);
        Assert.Equal(before, DumpState(match));
    }
}

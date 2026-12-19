using System.Collections;
using System.Reflection;
using System.Text;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// G3 contract tests (ADR 17 / 决策点 C, 15 §6.1): the kernel must expose a stepwise,
/// branchable, rollback-able simulation of the pending actor's plan. Frames carry the state
/// AFTER each step (a read-only snapshot of public parameters), and the whole trail is a pure
/// replay of an immutable step prefix over a cloned root — never a write to the real match.
///
/// RED-BY-DESIGN: SimulationSession / SimulationFrame / SimulationSnapshot and
/// KernelMatch.BeginSimulation do not exist yet. Reflection keeps the suite COMPILING while
/// assertions FAIL on the missing contract, matching the V-line precedent. Implementation
/// adds the kernel-only API; these tests then turn green.
/// </summary>
public sealed class SimulationTrailContractTests
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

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

    private static (KernelMatch Match, UnitId Actor) Standard()
        => StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, hp: 10),
        ]);

    // ---- reflection surface (red = contract missing, not setup/compile failure) ----

    private static object Begin(KernelMatch match)
    {
        var method = typeof(KernelMatch).GetMethod("BeginSimulation", Flags);
        Assert.True(method is not null, "missing KernelMatch.BeginSimulation (G3 kernel base)");
        return method!.Invoke(match, null)!;
    }

    private static object Call(object target, string name, params object?[] args)
    {
        var method = target.GetType().GetMethod(name, Flags);
        Assert.True(method is not null, $"missing kernel simulation method: {name}");
        return method!.Invoke(target, args)!;
    }

    private static object? Get(object target, string name)
    {
        var property = target.GetType().GetProperty(name, Flags);
        Assert.True(property is not null, $"missing kernel simulation property: {name}");
        return property!.GetValue(target);
    }

    private static object Advance(object session, PlanStep step) => Call(session, "Advance", step);

    private static object Rollback(object session, int steps) => Call(session, "Rollback", steps);

    private static IReadOnlyList<object> Frames(object session)
        => ((IEnumerable)Get(session, "Frames")!).Cast<object>().ToArray();

    private static IReadOnlyList<PlanStep> Steps(object session)
        => (IReadOnlyList<PlanStep>)Get(session, "Steps")!;

    private static ActionReject? Reject(object frame) => (ActionReject?)Get(frame, "Reject");

    private static IReadOnlyList<PreviewEffect> Effects(object frame)
        => (IReadOnlyList<PreviewEffect>)Get(frame, "Effects")!;

    private static object Snapshot(object session) => Get(session, "Snapshot")!;

    private static string DumpSnapshot(object snapshot)
    {
        var sb = new StringBuilder();
        sb.Append($"phase={Get(snapshot, "Phase")};round={Get(snapshot, "Round")};tick={Get(snapshot, "WorldTick")};pending={Get(snapshot, "PendingUnitId")}");
        foreach (var unit in ((IEnumerable)Get(snapshot, "Units")!).Cast<object>().OrderBy(u => Get(u, "Id")!.ToString()))
        {
            sb.Append($"|u{Get(unit, "Id")}:c{Get(unit, "Cell")};hp{Get(unit, "Hp")};dead{Get(unit, "Dead")};acted{Get(unit, "Acted")};cur{Get(unit, "CurrentWeaponId")}:{Get(unit, "CurrentRevealed")};res{Get(unit, "ReserveWeaponId")}:{Get(unit, "ReserveRevealed")}");
        }

        return sb.ToString();
    }

    private static KernelPlan Plan(params PlanStep[] steps) => new(steps);

    private static string DumpState(KernelMatch match)
    {
        var sb = new StringBuilder();
        var rngField = typeof(KernelMatch).GetField("_rng", BindingFlags.NonPublic | BindingFlags.Instance);
        var rngState = rngField?.GetValue(match)?.GetType()
            .GetProperty("State", BindingFlags.Public | BindingFlags.Instance)?.GetValue(rngField.GetValue(match));
        var b = match.State.Battle;
        sb.Append($"rev={match.Revision};phase={b.Phase};round={b.Round};tick={b.WorldTick};pending={b.PendingUnitId};events={match.Events.Count};rng={rngState}");
        foreach (var u in b.Units.OrderBy(u => u.Id))
        {
            var cur = u.Current is null ? "-" : $"{u.Current.Profile.Id}:{u.Current.Revealed}";
            var res = u.Reserve is null ? "-" : u.Reserve.Profile.Id;
            sb.Append($"|u{u.Id}:c{u.Cell};hp{u.Hp};dead{u.Dead};cur{cur};res{res}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// T-G3-1: one step is observable as a frame carrying its own AFTER snapshot and effects.
    /// prep.switch promotes the reserve weapon; the snapshot reflects the post-step public params.
    /// </summary>
    [Fact]
    public void T_G3_1_advance_exposes_step_frame_with_intermediate_snapshot()
    {
        var (match, _) = Standard();
        var session = Begin(match);

        var next = Advance(session, new PlanStep(BaselineActions.PrepSwitch));

        Assert.Single(Steps(next));
        var frames = Frames(next);
        Assert.Single(frames);
        var frame = frames[0];
        Assert.Equal(0, Get(frame, "StepIndex"));
        Assert.Equal(BaselineActions.PrepSwitch, Get(frame, "ActionId"));
        Assert.Equal(ActionLockSlot.Prep, Get(frame, "LockSlot"));
        Assert.Null(Reject(frame));
        Assert.Contains(Effects(frame), e => e.Kind == PreviewEffectKind.SwitchWeapon);
        var view = DumpSnapshot(Get(frame, "After")!);
        Assert.Contains("curblade-backup:True", view);
        Assert.Contains("resblade:True", view);
        Assert.Equal(view, DumpSnapshot(Snapshot(next)));
    }

    /// <summary>
    /// T-G3-2: two ordered steps replayed stepwise agree field-by-field with PreviewPlan.
    /// The trail is a consumer of the SAME G2 Simulate, not a second rule implementation.
    /// </summary>
    [Fact]
    public void T_G3_2_stepwise_frames_match_preview_plan_field_by_field()
    {
        var (match, _) = Standard();
        var steps = new[]
        {
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.CombatSkill, Id(2)),
        };
        var preview = match.PreviewPlan(Plan(steps));
        Assert.True(preview.Accepted);

        var session = Begin(match);
        var next = Advance(Advance(session, steps[0]), steps[1]);

        var frames = Frames(next);
        Assert.Equal(preview.Steps.Count, frames.Count);
        for (var i = 0; i < frames.Count; i++)
        {
            Assert.Equal(preview.Steps[i].StepIndex, Get(frames[i], "StepIndex"));
            Assert.Equal(preview.Steps[i].ActionId, Get(frames[i], "ActionId"));
            Assert.Equal(preview.Steps[i].LockSlot, Get(frames[i], "LockSlot"));
            Assert.Equal(preview.Steps[i].Reject, Reject(frames[i]));
            Assert.Equal(preview.Steps[i].Effects, Effects(frames[i]));
        }

        Assert.DoesNotContain(frames, f => Reject(f) is not null);
        Assert.Contains(Effects(frames[1]), e => e.Kind == PreviewEffectKind.WeaponConsumed);
    }

    /// <summary>
    /// T-G3-3: rollback truncates the prefix; advancing from the truncated point forks a new
    /// branch without mutating the original trail. Both trails share the same immutable root.
    /// </summary>
    [Fact]
    public void T_G3_3_rollback_and_branch_keep_trails_independent()
    {
        var (match, _) = Standard();
        var session = Begin(match);
        var skillBranch = Advance(
            Advance(session, new PlanStep(BaselineActions.PrepSwitch)),
            new PlanStep(BaselineActions.CombatSkill, Id(2)));
        var originalView = DumpSnapshot(Snapshot(skillBranch));

        var rolledBack = Rollback(skillBranch, 1);
        Assert.Single(Steps(rolledBack));
        Assert.Single(Frames(rolledBack));
        Assert.Equal(DumpSnapshot(Snapshot(Advance(session, new PlanStep(BaselineActions.PrepSwitch)))),
            DumpSnapshot(Snapshot(rolledBack)));

        var attackBranch = Advance(rolledBack, new PlanStep(BaselineActions.CombatAttack, Id(2)));
        Assert.Equal(2, Steps(attackBranch).Count);
        Assert.NotEqual(originalView, DumpSnapshot(Snapshot(attackBranch)));
        Assert.Equal(originalView, DumpSnapshot(Snapshot(skillBranch))); // original untouched
        Assert.Equal(2, Frames(skillBranch).Count);
    }

    /// <summary>
    /// T-G3-4: a rejected step records its reject on the frame but does NOT advance the
    /// hypothetical state — its AFTER snapshot equals the previous frame's AFTER.
    /// </summary>
    [Fact]
    public void T_G3_4_rejected_step_records_reject_without_advancing_state()
    {
        var (match, _) = Standard();
        var session = Begin(match);
        var afterSkill = Advance(session, new PlanStep(BaselineActions.CombatSkill, Id(2)));
        var withInvalidSwitch = Advance(afterSkill, new PlanStep(BaselineActions.PrepSwitch));

        var frames = Frames(withInvalidSwitch);
        Assert.Equal(2, frames.Count);
        var reject = Reject(frames[1]);
        Assert.NotNull(reject);
        Assert.Equal(ActionRejectCode.ReserveMissing, reject!.Code);
        Assert.Equal(1, reject.StepIndex);
        Assert.Empty(Effects(frames[1]));
        Assert.Equal(DumpSnapshot(Get(frames[0], "After")!), DumpSnapshot(Get(frames[1], "After")!));
        Assert.Equal(DumpSnapshot(Snapshot(afterSkill)), DumpSnapshot(Snapshot(withInvalidSwitch)));
    }

    /// <summary>
    /// T-G3-5: the whole trail is side-effect free — real state, revision, event log, pending
    /// and RNG are unchanged after advancing, rolling back and branching.
    /// </summary>
    [Fact]
    public void T_G3_5_trail_never_touches_the_real_match()
    {
        var (match, _) = Standard();
        var before = DumpState(match);

        var session = Begin(match);
        var one = Advance(session, new PlanStep(BaselineActions.PrepSwitch));
        var two = Advance(one, new PlanStep(BaselineActions.CombatSkill, Id(2)));
        _ = Rollback(two, 1);
        _ = Advance(two, new PlanStep(BaselineActions.CombatAttack, Id(2)));

        Assert.Equal(before, DumpState(match));
    }

    /// <summary>
    /// T-G3-6: whole-plan structure checks stay the single source — duplication of the Prep
    /// lock is reported at step 1, outranking situational checks, consistent with PreviewPlan.
    /// </summary>
    [Fact]
    public void T_G3_6_structure_check_is_shared_with_preview()
    {
        var (match, _) = Standard();
        var steps = new[]
        {
            new PlanStep(BaselineActions.PrepSwitch),
            new PlanStep(BaselineActions.PrepSwap, Id(2)),
        };
        var preview = match.PreviewPlan(Plan(steps));
        Assert.False(preview.Accepted);

        var session = Begin(match);
        var trail = Advance(Advance(session, steps[0]), steps[1]);

        var frames = Frames(trail);
        Assert.Single(frames); // structure check fails before ordered legality
        var reject = Reject(frames[0]);
        Assert.NotNull(reject);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, reject!.Code);
        Assert.Equal(1, reject.StepIndex);
        Assert.Equal(preview.Reject, reject);
    }
}

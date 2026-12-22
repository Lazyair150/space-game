using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// R1.7 port of the prototype randomized playout invariants onto the new kernel,
/// using the six-unit starting battle derived from the frozen golden setup.
/// </summary>
public sealed class PrototypePropertyRegressionTests
{
    private sealed record PlayoutSummary(int Steps, KernelOutcome Outcome, string Digest);

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "content", "base", "pack.json")) &&
                File.Exists(Path.Combine(dir.FullName, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Cannot locate atb-demo repository root from " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Random_playouts_from_prototype_setup_maintain_invariants_and_terminate()
    {
        var fixture = PrototypeGoldenHarness.LoadStartingBattle(FindRepositoryRoot());

        for (ulong seed = 1; seed <= 12; seed++)
        {
            var summary = RunPlayout(fixture, seed);
            Assert.True(summary.Steps < 2000, $"seed={seed} did not finish within the step limit ({summary.Steps}).");
            Assert.NotEqual(KernelOutcome.Ongoing, summary.Outcome);
        }
    }

    [Fact]
    public void Random_playouts_are_deterministic_and_replayable()
    {
        var fixture = PrototypeGoldenHarness.LoadStartingBattle(FindRepositoryRoot());

        foreach (ulong seed in new ulong[] { 1, 5, 9 })
        {
            var first = RunPlayout(fixture, seed);
            var second = RunPlayout(fixture, seed);
            Assert.Equal(first, second);
        }
    }

    private static PlayoutSummary RunPlayout(PropertyBattleFixture fixture, ulong playoutSeed)
    {
        var matchSeed = fixture.Seed + playoutSeed * 97 + 13;
        // This property test targets action ordering, determinism and invariants rather
        // than prototype weapon balance. Give each seeded unit a legal single-target attack
        // range so the playout does not rely on the retired implicit category-skill fallback.
        var playoutUnits = fixture.Units.Select(unit => unit with
        {
            CurrentWeapon = unit.CurrentWeapon is { } current
                ? current with { Range = 99, AttackMode = TargetMode.Single }
                : new WeaponProfile("property-test-unarmed", "property-test", 0, TargetMode.Single, 99, 1, 1),
        }).ToArray();
        var match = KernelMatch.Create(matchSeed, playoutUnits, skills: fixture.Skills);
        Assert.True(match.BeginBattle());
        var chooser = new DeterministicRng(playoutSeed * 1009 + 7);
        var steps = 0;

        while (match.State.Battle.Phase != KernelPhase.GameOver && steps < 2000)
        {
            ValidateInvariants(match, playoutSeed, steps);
            steps++;

            if (match.State.Battle.PendingUnitId is null)
            {
                Assert.True(match.AdvanceTick(), $"seed={playoutSeed} step={steps}: AdvanceTick rejected");
                continue;
            }

            var actorId = match.State.Battle.PendingUnitId!.Value;
            var actor = match.State.Battle.Find(actorId)!;
            var beforeRevision = match.Revision;
            var beforeEvents = match.Events.Count;
            var beforeDigest = match.ExportReplay().FinalDigest;

            var plan = ChoosePlan(match, actor, chooser);

            Assert.Equal(beforeRevision, match.Revision);
            Assert.Equal(beforeEvents, match.Events.Count);
            Assert.Equal(beforeDigest, match.ExportReplay().FinalDigest);

            var preview = match.PreviewPlan(plan);
            Assert.True(preview.Accepted, $"seed={playoutSeed} step={steps}: preview rejected {preview.Reject}");
            Assert.Equal(beforeDigest, match.ExportReplay().FinalDigest);

            var submission = match.SubmitPlan(plan);
            Assert.True(submission.Accepted, $"seed={playoutSeed} step={steps}: submit rejected {submission.Reject}");
        }

        ValidateInvariants(match, playoutSeed, steps);
        Assert.Equal(KernelPhase.GameOver, match.State.Battle.Phase);
        Assert.True(steps < 2000, $"seed={playoutSeed} did not finish within the step limit.");

        var log = match.ExportReplay();
        var replay = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(replay.Ok, $"seed={playoutSeed} replay failed: {replay.Failure}");
        Assert.Equal(log.FinalDigest, replay.Match!.ExportReplay().FinalDigest);

        return new PlayoutSummary(steps, match.State.Battle.Outcome, log.FinalDigest);
    }

    private static KernelPlan ChoosePlan(
        KernelMatch match,
        UnitState actor,
        DeterministicRng chooser)
    {
        var battle = match.State.Battle;
        var prepOptions = new List<PlanStep?> { null };
        if (actor.Reserve is not null)
        {
            prepOptions.Add(new PlanStep(BaselineActions.PrepSwitch));
        }

        foreach (var ally in battle.Units)
        {
            if (!ally.Dead && ally.Side == actor.Side && ally.Id != actor.Id && Math.Abs(ally.Cell - actor.Cell) == 1)
            {
                prepOptions.Add(new PlanStep(BaselineActions.PrepSwap, ally.Id));
            }
        }

        var combatOptions = new List<PlanStep?> { null };
        var weapon = actor.Current?.Profile ?? UnarmedProfile.Instance;
        if (weapon.AttackMode == TargetMode.Single)
        {
            foreach (var enemy in battle.Units)
            {
                if (!enemy.Dead && enemy.Side != actor.Side && Math.Abs(enemy.Cell - actor.Cell) <= weapon.Range)
                {
                    combatOptions.Add(new PlanStep(BaselineActions.CombatAttack, enemy.Id));
                }
            }
        }
        else
        {
            combatOptions.Add(new PlanStep(BaselineActions.CombatAttack));
        }


        var plans = new List<KernelPlan>();
        foreach (var prepFirst in new[] { true, false })
        {
            foreach (var prep in prepOptions)
            {
                foreach (var combat in combatOptions)
                {
                    var steps = new List<PlanStep>();
                    if (prepFirst)
                    {
                        if (prep is PlanStep prepStep)
                        {
                            steps.Add(prepStep);
                        }

                        if (combat is PlanStep combatStep)
                        {
                            steps.Add(combatStep);
                        }
                    }
                    else
                    {
                        if (combat is PlanStep combatStep)
                        {
                            steps.Add(combatStep);
                        }

                        if (prep is PlanStep prepStep)
                        {
                            steps.Add(prepStep);
                        }
                    }

                    var plan = new KernelPlan(steps);
                    if (match.PreviewPlan(plan).Accepted)
                    {
                        plans.Add(plan);
                    }
                }
            }
        }

        Assert.NotEmpty(plans);
        return plans[chooser.NextInt(plans.Count)];
    }

    private static void ValidateInvariants(KernelMatch match, ulong seed, int step)
    {
        var battle = match.State.Battle;
        var context = $"seed={seed} step={step} round={battle.Round} tick={battle.WorldTick}";

        if (battle.Phase == KernelPhase.GameOver)
        {
            Assert.True(battle.Outcome != KernelOutcome.Ongoing, context + ": GameOver must have an outcome");
            Assert.Null(battle.PendingUnitId);
            Assert.All(battle.Units, u => Assert.False(u.Dead));
            return;
        }

        if (battle.Phase != KernelPhase.Battle)
        {
            return;
        }

        Assert.True(battle.Round >= 1, context + ": round must be >= 1");
        Assert.True(battle.WorldTick >= 0, context + ": tick must be >= 0");

        var cells = new HashSet<int>();
        var unitIds = new HashSet<UnitId>();
        var weaponIds = new HashSet<WeaponInstanceId>();

        foreach (var unit in battle.Units)
        {
            Assert.True(unitIds.Add(unit.Id), context + ": duplicate unit id " + unit.Id);
            Assert.InRange(unit.Cell, 1, 6);
            var ownHalf = unit.Side == KernelSide.Player0 ? unit.Cell is >= 1 and <= 3 : unit.Cell is >= 4 and <= 6;
            Assert.True(ownHalf, context + $": unit {unit.Id} occupies cell {unit.Cell} outside its half");
            Assert.True(cells.Add(unit.Cell), context + ": duplicate cell " + unit.Cell);
            Assert.InRange(unit.Hp, 0, unit.MaxHp);
            Assert.Equal(unit.Dead, unit.Hp == 0);

            if (!unit.Dead)
            {
                Assert.True(unit.TickTarget >= 1, context + ": tick target must be >= 1");
                Assert.InRange(unit.Progress, 0, unit.TickTarget);
                if (unit.Acted)
                {
                    Assert.Equal(unit.TickTarget, unit.Progress);
                }
            }

            if (unit.Current is not null)
            {
                Assert.True(weaponIds.Add(unit.Current.InstanceId), context + ": duplicate weapon instance");
                Assert.Equal(unit.Id, unit.Current.InstanceId.Owner);
                Assert.True(unit.Current.Revealed, context + ": current weapon must be revealed");
                Assert.False(string.IsNullOrEmpty(unit.Current.Profile.Id));
            }

            if (unit.Reserve is not null)
            {
                Assert.True(weaponIds.Add(unit.Reserve.InstanceId), context + ": duplicate reserve weapon instance");
                Assert.Equal(unit.Id, unit.Reserve.InstanceId.Owner);
                Assert.False(string.IsNullOrEmpty(unit.Reserve.Profile.Id));
            }
        }

        if (battle.PendingUnitId is UnitId pending)
        {
            var actor = battle.Find(pending);
            Assert.NotNull(actor);
            Assert.False(actor!.Dead);
            Assert.False(actor.Acted);
            Assert.True(actor.Progress >= actor.TickTarget);
        }

        Assert.Contains(battle.Units, u => !u.Dead);
    }
}

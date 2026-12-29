using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class TimingKernelTests
{
    private static UnitId Id(int value) => new(value);

    private static KernelMatch Started(ulong seed, TimingPolicySet? policies, params UnitSeed[] units)
    {
        var match = KernelMatch.Create(seed, units, policies);
        Assert.True(match.BeginBattle());
        return match;
    }

    private sealed class FixedOutcomePolicy(KernelOutcome outcome) : IRoundOutcomePolicy
    {
        public KernelOutcome Resolve(TimingContext ctx) => outcome;
    }

    private static TimingPolicySet OngoingPolicies => new() { Outcome = new FixedOutcomePolicy(KernelOutcome.Ongoing) };

    private sealed class RepeatActionConsumptionPolicy : IActionConsumptionPolicy
    {
        public void CompleteAction(TimingContext ctx, UnitState actor)
        {
            actor.Acted = false;
            actor.Progress = actor.TickTarget;
        }
    }

    private sealed class ReschedulableProgressPolicy : ITickProgressPolicy
    {
        private readonly DefaultTickProgressPolicy _inner = new();

        public void OnRoundStarted(TimingContext ctx) => _inner.OnRoundStarted(ctx);
        public void Advance(TimingContext ctx) => _inner.Advance(ctx);
        public int ProjectedReadyTick(TimingContext ctx, UnitState unit) => _inner.ProjectedReadyTick(ctx, unit);

        public bool TryReschedule(TimingContext ctx, UnitState unit, int newTarget)
        {
            unit.TickTarget = newTarget;
            return true;
        }
    }

    private static string Describe(KernelMatch match)
    {
        var lines = new List<string>
        {
            $"rev={match.Revision};round={match.State.Battle.Round};tick={match.State.Battle.WorldTick};stop={match.State.Battle.StopTick};phase={match.State.Battle.PhaseId};pending={match.State.Battle.PendingUnitId};outcome={match.State.Battle.Outcome}",
        };
        foreach (var unit in match.State.Battle.Units)
        {
            lines.Add($"unit={unit.Id}:side={unit.Side};cell={unit.Cell};hp={unit.Hp}/{unit.MaxHp};dead={unit.Dead};acted={unit.Acted};progress={unit.Progress};target={unit.TickTarget};weaponMod={unit.WeaponTickModifier}");
        }

        foreach (var logged in match.Events)
        {
            var detail = logged.Event switch
            {
                RoundStarted e => $"RoundStarted({e.Round};{string.Join(",", e.Targets.Select(t => $"{t.Unit}:{t.TickTarget}"))})",
                TickAdvanced e => $"TickAdvanced({e.WorldTick};{string.Join(",", e.Progress.Select(p => $"{p.Unit}:{p.Progress}"))})",
                RandomResolved e => $"RandomResolved({e.Purpose};{e.CandidateCount};{e.Index};{e.Picked})",
                ReadySelected e => $"ReadySelected({e.Unit};{string.Join(",", e.Ready)};{e.RandomTie})",
                PendingCancelled e => $"PendingCancelled({e.Unit};{e.Reason})",
                ActionConsumed e => $"ActionConsumed({e.Unit})",
                RoundEnded e => $"RoundEnded({e.Round};{e.StopTick})",
                UnitRemoved e => $"UnitRemoved({e.Unit})",
                UnitAdvanced e => $"UnitAdvanced({e.Unit};{e.FromCell}->{e.ToCell})",
                GameEnded e => $"GameEnded({e.Outcome})",
                _ => logged.Event.ToString() ?? "null",
            };
            lines.Add($"@{logged.Revision}#{logged.Sequence}:{detail}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    [Fact]
    public void Kernel_match_rejects_nonpositive_or_overflowing_initial_tick_targets()
    {
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(1, KernelSide.Player0, 3, baseTick: 0)]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(
                1, KernelSide.Player0, 3, baseTick: 1,
                currentWeapon: new WeaponProfile("too-fast", "blade", -1, TargetMode.Single, 1, 1, 1))]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(
                1, KernelSide.Player0, 3, baseTick: int.MaxValue,
                currentWeapon: new WeaponProfile("overflow", "blade", 1, TargetMode.Single, 1, 1, 1))]));
        Assert.Throws<ArgumentException>(() => KernelMatch.Create(
            1,
            [UnitSeed.Battle(
                1, KernelSide.Player0, 3, baseTick: 1,
                reserveWeapon: new WeaponProfile("reserve-too-fast", "blade", -1, TargetMode.Single, 1, 1, 1))]));
    }

    [Fact]
    public void Tempo_progress_clamps_with_wide_intermediate_before_integer_overflow()
    {
        var policies = new TimingPolicySet
        {
            Progress = new TempoTickProgressPolicy(int.MaxValue - 1, allowReschedule: false),
            Outcome = new FixedOutcomePolicy(KernelOutcome.Ongoing),
        };
        var match = Started(1, policies, UnitSeed.Of(1, int.MaxValue));

        Assert.Equal(2, match.ComputeHorizon());
        Assert.True(match.AdvanceTick());
        Assert.Equal(int.MaxValue - 1, match.State.Battle.Find(Id(1))!.Progress);
        Assert.Null(match.State.Battle.PendingUnitId);

        Assert.True(match.AdvanceTick());
        Assert.Equal(int.MaxValue, match.State.Battle.Find(Id(1))!.Progress);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Tempo_projected_ready_tick_does_not_overflow_at_maximum_target_and_rate()
    {
        var policies = new TimingPolicySet
        {
            Progress = new TempoTickProgressPolicy(int.MaxValue, allowReschedule: false),
            Outcome = new FixedOutcomePolicy(KernelOutcome.Ongoing),
        };
        var match = Started(1, policies, UnitSeed.Of(1, int.MaxValue));

        Assert.Equal(1, match.ComputeHorizon());
        Assert.True(match.AdvanceTick());
        Assert.Equal(int.MaxValue, match.State.Battle.Find(Id(1))!.Progress);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Round_start_locks_targets_and_resets_progress()
    {
        var match = KernelMatch.Create(1, [UnitSeed.Of(2, 5, 1), UnitSeed.Of(1, 3, 2)]);
        Assert.True(match.BeginBattle());

        var battle = match.State.Battle;
        Assert.Equal("Battle", battle.PhaseId);
        Assert.Equal(1, battle.Round);
        Assert.Equal(0, battle.WorldTick);
        Assert.Null(battle.PendingUnitId);
        Assert.Equal(6, battle.Find(Id(2))!.TickTarget);
        Assert.Equal(5, battle.Find(Id(1))!.TickTarget);
        Assert.All(battle.Units, u =>
        {
            Assert.Equal(0, u.Progress);
            Assert.False(u.Acted);
        });
        Assert.Equal(6, match.ComputeHorizon());
        var started = Assert.IsType<RoundStarted>(Assert.Single(match.Events).Event);
        Assert.Equal(1, started.Round);
        Assert.Equal([new UnitTickView(Id(1), 5), new UnitTickView(Id(2), 6)], started.Targets);
    }

    [Fact]
    public void Advance_tick_progresses_eligible_units_and_rejects_while_pending()
    {
        var policies = new TimingPolicySet { Outcome = new FixedOutcomePolicy(KernelOutcome.Ongoing) };
        var match = Started(1, policies, UnitSeed.Of(1, 2), UnitSeed.Of(2, 5));

        Assert.True(match.AdvanceTick());
        Assert.Equal(1, match.State.Battle.WorldTick);
        Assert.Equal(1, match.State.Battle.Find(Id(1))!.Progress);
        Assert.Equal(1, match.State.Battle.Find(Id(2))!.Progress);
        Assert.Equal(5, match.ComputeHorizon());

        Assert.True(match.AdvanceTick());
        Assert.Equal(2, match.State.Battle.WorldTick);
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.Equal(2, match.State.Battle.Units.Single(u => u.Id == Id(2)).Progress);

        var revisionBefore = match.Revision;
        var eventsBefore = match.Events.Count;
        Assert.False(match.AdvanceTick());
        Assert.Equal(revisionBefore, match.Revision);
        Assert.Equal(eventsBefore, match.Events.Count);
    }

    [Fact]
    public void Same_tick_ready_units_queue_and_settle_without_extra_ticks()
    {
        var match = Started(7, OngoingPolicies, UnitSeed.Of(1, 2), UnitSeed.Of(2, 2));

        Assert.True(match.AdvanceTick());
        Assert.True(match.AdvanceTick());
        Assert.Equal(2, match.State.Battle.WorldTick);

        var selected = Assert.IsType<ReadySelected>(match.Events.Last().Event);
        Assert.Equal([Id(1), Id(2)], selected.Ready);
        Assert.True(selected.RandomTie);
        Assert.Contains(match.Events, e => e.Event is RandomResolved { Purpose: "ReadyTieBreak", CandidateCount: 2 });
        var first = selected.Unit;
        var second = first == Id(1) ? Id(2) : Id(1);
        Assert.Equal(first, match.State.Battle.PendingUnitId);

        Assert.True(match.CompletePendingAction());
        Assert.Equal(2, match.State.Battle.WorldTick);
        Assert.Equal(second, match.State.Battle.PendingUnitId);
        Assert.True(match.State.Battle.Find(first)!.Acted);
        Assert.Equal(2, match.State.Battle.Find(first)!.Progress);

        var ticksBefore = match.Events.Count(e => e.Event is TickAdvanced);
        Assert.True(match.CompletePendingAction());
        Assert.Equal(ticksBefore, match.Events.Count(e => e.Event is TickAdvanced));
        Assert.Equal(2, match.State.Battle.Round);
        Assert.Equal(0, match.State.Battle.WorldTick);
        Assert.Null(match.State.Battle.PendingUnitId);
        Assert.All(match.State.Battle.Units, u =>
        {
            Assert.False(u.Acted);
            Assert.Equal(0, u.Progress);
        });
        Assert.Contains(match.Events, e => e.Event is RoundEnded { Round: 1, StopTick: 2 });
        Assert.Contains(match.Events, e => e.Event is RoundStarted { Round: 2 });
    }

    [Fact]
    public void Dynamic_horizon_shrinks_and_last_eligible_death_settles_immediately()
    {
        var policies = new TimingPolicySet { Outcome = new FixedOutcomePolicy(KernelOutcome.Draw) };
        var match = Started(3, policies, UnitSeed.Of(1, 2), UnitSeed.Of(2, 5), UnitSeed.Of(3, 9));

        Assert.Equal(9, match.ComputeHorizon());
        Assert.True(match.AdvanceTick());
        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);

        Assert.True(match.Kill(Id(1)));
        Assert.Null(match.State.Battle.PendingUnitId);
        Assert.Contains(match.Events, e => e.Event is PendingCancelled { Reason: TimingChangeReason.UnitDied });
        Assert.Equal(9, match.ComputeHorizon());

        Assert.True(match.Kill(Id(3)));
        Assert.Equal(5, match.ComputeHorizon());
        Assert.Equal(2, match.State.Battle.WorldTick);

        Assert.True(match.AdvanceTick());
        Assert.True(match.AdvanceTick());
        Assert.Equal(4, match.State.Battle.WorldTick);
        Assert.Equal(Id(2), match.State.Battle.Find(Id(2))!.Id);
        Assert.Equal(4, match.State.Battle.Find(Id(2))!.Progress);

        Assert.True(match.Kill(Id(2)));
        Assert.Equal("GameOver", match.State.Battle.PhaseId);
        Assert.Equal(4, match.State.Battle.StopTick);
        Assert.Empty(match.State.Battle.Units);
        Assert.Contains(match.Events, e => e.Event is RoundEnded { Round: 1, StopTick: 4 });
        Assert.Contains(match.Events, e => e.Event is GameEnded { Outcome: KernelOutcome.Draw });
        Assert.DoesNotContain(match.Events, e => e.Event is TickAdvanced { WorldTick: > 4 });
        Assert.DoesNotContain(match.Events, e => e.Event is RoundStarted { Round: 2 });
        Assert.Equal(3, match.Events.Count(e => e.Event is UnitRemoved));
    }

    [Fact]
    public void Last_action_settles_round_at_current_tick_and_starts_next_round()
    {
        var match = Started(5, OngoingPolicies, UnitSeed.Of(1, 1));

        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.True(match.CompletePendingAction());

        Assert.Equal(1, match.Events.Count(e => e.Event is TickAdvanced));
        var ended = Assert.Single(match.Events.Select(e => e.Event).OfType<RoundEnded>());
        Assert.Equal((1, 1), (ended.Round, ended.StopTick));
        var roundStarted = match.Events.Select(e => e.Event).OfType<RoundStarted>().Last();
        Assert.Equal(2, roundStarted.Round);
        Assert.Equal(2, match.State.Battle.Round);
        Assert.Equal(0, match.State.Battle.WorldTick);
        Assert.Null(match.State.Battle.StopTick);
        Assert.False(match.State.Battle.Find(Id(1))!.Acted);
        Assert.Equal(0, match.State.Battle.Find(Id(1))!.Progress);
    }

    [Fact]
    public void Custom_consumption_policy_can_grant_extra_action_without_touching_core_loop()
    {
        var policies = new TimingPolicySet { Consumption = new RepeatActionConsumptionPolicy() };
        var match = Started(1, policies, UnitSeed.Of(1, 1));

        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.True(match.CompletePendingAction());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.Equal(1, match.State.Battle.Round);
        Assert.Equal(1, match.State.Battle.WorldTick);
        Assert.True(match.CompletePendingAction());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        Assert.Equal(2, match.Events.Count(e => e.Event is ActionConsumed));
        Assert.DoesNotContain(match.Events, e => e.Event is RoundEnded);
    }

    [Fact]
    public void Default_policy_locks_target_while_explicit_reschedule_policy_allows_it()
    {
        var slow = new WeaponProfile("slow", "blade", TickModifier: 2, TargetMode.Single, 1, 1, 1);
        var fast = new WeaponProfile("fast", "blade", TickModifier: 0, TargetMode.Single, 1, 1, 1);
        var defaultMatch = KernelMatch.Create(
            1,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 3, baseTick: 3, currentWeapon: slow, reserveWeapon: fast),
                UnitSeed.Battle(2, KernelSide.Player1, 4, baseTick: 20),
            ],
            OngoingPolicies);
        Assert.True(defaultMatch.BeginBattle());
        Assert.Equal(5, defaultMatch.State.Battle.Find(Id(1))!.TickTarget);
        for (var i = 0; i < 5; i++)
        {
            Assert.True(defaultMatch.AdvanceTick());
        }

        Assert.Equal(Id(1), defaultMatch.State.Battle.PendingUnitId);
        var rev = defaultMatch.Revision;
        Assert.False(defaultMatch.TryRescheduleTarget(Id(1), 2));
        Assert.Equal(rev, defaultMatch.Revision);
        Assert.Equal(5, defaultMatch.State.Battle.Find(Id(1))!.TickTarget);

        var switchPlan = new KernelPlan([new PlanStep(BaselineActions.PrepSwitch)]);
        var switchPreview = defaultMatch.PreviewPlan(switchPlan);
        Assert.True(switchPreview.Accepted);
        Assert.Contains(switchPreview.Steps[0].Effects, e => e.Kind == PreviewEffectKind.SwitchWeapon);
        Assert.True(defaultMatch.SubmitPlan(switchPlan).Accepted);

        var actor = defaultMatch.State.Battle.Find(Id(1))!;
        Assert.Equal(5, actor.TickTarget);
        Assert.Equal(0, actor.WeaponTickModifier);
        Assert.Equal("fast", actor.Current!.Profile.Id);
        Assert.Equal("slow", actor.Reserve!.Profile.Id);
        Assert.True(actor.Current.Revealed);
        Assert.True(actor.Reserve.Revealed);
        Assert.Equal(1, defaultMatch.State.Battle.Round);

        var reschedulable = new TimingPolicySet { Progress = new ReschedulableProgressPolicy() };
        var customMatch = Started(1, reschedulable, UnitSeed.Of(1, 5));
        Assert.True(customMatch.TryRescheduleTarget(Id(1), 2));
        Assert.Equal(2, customMatch.State.Battle.Find(Id(1))!.TickTarget);
        Assert.True(customMatch.AdvanceTick());
        Assert.True(customMatch.AdvanceTick());
        Assert.Equal(Id(1), customMatch.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Settlement_stages_and_hooks_run_in_fixed_order()
    {
        var log = new List<string>();
        IRoundSettlementHook Hook(RoundSettlementStage stage, int order, string label) => new RecordingHook(stage, order, log, label);
        var policies = new TimingPolicySet
        {
            Outcome = new FixedOutcomePolicy(KernelOutcome.Ongoing),
            Hooks =
            [
                Hook(RoundSettlementStage.NextRoundStart, 0, "next"),
                Hook(RoundSettlementStage.TickStopped, 2, "tick2"),
                Hook(RoundSettlementStage.VictoryResolution, 0, "victory"),
                Hook(RoundSettlementStage.TickStopped, 1, "tick1"),
                Hook(RoundSettlementStage.DefeatCleanup, 0, "cleanup"),
                Hook(RoundSettlementStage.Compaction, 0, "compaction"),
            ],
        };
        var match = Started(1, policies, UnitSeed.Of(1, 1), UnitSeed.Of(2, 1, dead: true));

        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());

        Assert.Equal(["tick1", "tick2", "cleanup", "compaction", "victory", "next"], log);
        Assert.Equal(2, match.State.Battle.Round);
        Assert.Equal([Id(1)], match.State.Battle.Units.Select(u => u.Id).ToArray());
        var removed = Assert.Single(match.Events.Select(e => e.Event).OfType<UnitRemoved>());
        Assert.Equal(Id(2), removed.Unit);

        var ended = Assert.Single(match.Events.Select(e => e.Event).OfType<RoundEnded>());
        Assert.Equal(1, ended.Round);
        Assert.Equal(1, ended.StopTick);
    }

    [Fact]
    public void Game_over_skips_next_round_stage_and_hooks()
    {
        var log = new List<string>();
        IRoundSettlementHook Hook(RoundSettlementStage stage, string label) => new RecordingHook(stage, 0, log, label);
        var policies = new TimingPolicySet
        {
            Outcome = new FixedOutcomePolicy(KernelOutcome.Player0Win),
            Hooks =
            [
                Hook(RoundSettlementStage.VictoryResolution, "victory"),
                Hook(RoundSettlementStage.NextRoundStart, "next"),
            ],
        };
        var match = Started(1, policies, UnitSeed.Of(1, 1));

        Assert.True(match.AdvanceTick());
        Assert.True(match.CompletePendingAction());

        Assert.Equal(["victory"], log);
        Assert.Equal("GameOver", match.State.Battle.PhaseId);
        Assert.Equal(KernelOutcome.Player0Win, match.State.Battle.Outcome);
        Assert.Contains(match.Events, e => e.Event is GameEnded { Outcome: KernelOutcome.Player0Win });
        Assert.DoesNotContain(match.Events, e => e.Event is RoundStarted { Round: 2 });
    }

    [Fact]
    public void Rejected_commands_do_not_change_state_or_revision_and_are_deterministic()
    {
        static string Run()
        {
            var policies = new TimingPolicySet { Outcome = new FixedOutcomePolicy(KernelOutcome.Ongoing) };
            var match = Started(77, policies, UnitSeed.Of(3, 2), UnitSeed.Of(1, 2), UnitSeed.Of(2, 4));
            Assert.True(match.AdvanceTick());
            Assert.True(match.AdvanceTick());
            Assert.False(match.AdvanceTick());
            Assert.True(match.CompletePendingAction());
            Assert.True(match.CompletePendingAction());
            Assert.True(match.AdvanceTick());
            Assert.True(match.AdvanceTick());
            return Describe(match);
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Mutual_wipe_under_first_fall_settles_as_draw_instead_of_stalling()
    {
        var policies = new TimingPolicySet { Outcome = new FirstFallOutcomePolicy() };
        var match = Started(7, policies,
            UnitSeed.Battle(1, KernelSide.Player0, 1, 1, dead: true),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 1, dead: true));

        Assert.Equal(KernelOutcome.Draw, match.State.Battle.Outcome);
        Assert.Equal("GameOver", match.State.Battle.PhaseId);
        Assert.False(match.AdvanceTick());
        Assert.Null(match.State.Battle.PendingUnitId);
        Assert.Empty(match.State.Battle.Units);
    }

    [Fact]
    public void All_frozen_survivors_settle_as_draw_instead_of_stalling()
    {
        var match = Started(7, OngoingPolicies, UnitSeed.Of(1, 1), UnitSeed.Of(2, 1));
        Assert.True(match.AdvanceTick());
        Assert.NotNull(match.State.Battle.PendingUnitId);
        Assert.True(match.SetFrozen(Id(1), true));
        Assert.True(match.SetFrozen(Id(2), true));

        Assert.True(match.SubmitPlan(new KernelPlan([])).Accepted);
        Assert.Equal(KernelOutcome.Draw, match.State.Battle.Outcome);
        Assert.Equal("GameOver", match.State.Battle.PhaseId);
    }

    private sealed class RecordingHook(RoundSettlementStage stage, int order, List<string> log, string label)
        : IRoundSettlementHook
    {
        public RoundSettlementStage Stage => stage;
        public int Order => order;

        public void Execute(RoundSettlementContext ctx) => log.Add(label);
    }
}

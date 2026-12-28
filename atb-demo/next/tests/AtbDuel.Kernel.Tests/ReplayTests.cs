using System.Text;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class ReplayTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);
    private static readonly WeaponProfile BladeBackup = new("blade-backup", "blade", 1, TargetMode.Single, 1, 1, 1);
    private static readonly WeaponProfile Bow = new("bow", "bow", -1, TargetMode.Random, 2, 1, 3);

    private static readonly IReadOnlyDictionary<string, SkillProfile> Skills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
        {
            ["blade"] = new("blade", TargetSide.Enemy, 1, TargetMode.Single, EffectKind.Damage, 4, 1, false),
            ["bow"] = new("bow", TargetSide.Enemy, 3, TargetMode.Random, EffectKind.Damage, 2, 1, false),
        };

    private static UnitSeed[] SampleUnits(bool reverse = false)
    {
        UnitSeed[] units =
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 2, maxHp: 8, currentWeapon: Blade, reserveWeapon: BladeBackup),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 2, maxHp: 8, currentWeapon: Bow),
        ];
        return reverse ? units.Reverse().ToArray() : units;
    }

    private static KernelMatch PlaySample(
        ulong seed = 11,
        bool reverseUnits = false,
        ActionRegistry? actions = null,
        string? rulesetId = null)
    {
        var match = rulesetId is null
            ? KernelMatch.Create(seed, SampleUnits(reverseUnits), actions: actions, skills: Skills)
            : KernelMatch.Create(seed, SampleUnits(reverseUnits), actions: actions, skills: Skills, rulesetId: rulesetId);
        Assert.True(match.BeginBattle());
        for (var step = 0; step < 200 && match.State.Battle.PhaseId == "Battle"; step++)
        {
            var battle = match.State.Battle;
            if (battle.PendingUnitId is UnitId pending)
            {
                var actor = battle.Find(pending)!;
                var enemy = battle.Units.FirstOrDefault(u => !u.Dead && u.Side != actor.Side);
                if (enemy is not null)
                {
                    var attack = new KernelPlan([new PlanStep(BaselineActions.CombatAttack, enemy.Id)]);
                    if (match.SubmitPlan(attack).Accepted)
                    {
                        continue;
                    }
                }

                if (actor.Reserve is not null)
                {
                    var switchWeapon = new KernelPlan([new PlanStep(BaselineActions.PrepSwitch)]);
                    if (match.SubmitPlan(switchWeapon).Accepted)
                    {
                        continue;
                    }
                }

                Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
            }
            else
            {
                Assert.True(match.AdvanceTick());
            }
        }

        Assert.Equal("GameOver", match.State.Battle.PhaseId);
        Assert.Equal(KernelOutcome.Player0Win, match.State.Battle.Outcome);
        return match;
    }

    private static string DescribeState(KernelMatch match)
    {
        var sb = new StringBuilder();
        var b = match.State.Battle;
        sb.Append($"rev={match.Revision};phase={b.PhaseId};round={b.Round};tick={b.WorldTick};stop={b.StopTick};pending={b.PendingUnitId};outcome={b.Outcome};events={match.Events.Count}");
        foreach (var u in b.Units.OrderBy(u => u.Id))
        {
            var cur = u.Current is null ? "-" : $"{u.Current.Profile.Id}:{u.Current.InstanceId.Ordinal}:{u.Current.Revealed}";
            var res = u.Reserve is null ? "-" : $"{u.Reserve.Profile.Id}:{u.Reserve.InstanceId.Ordinal}:{u.Reserve.Revealed}";
            sb.Append($"|u{u.Id}:s{u.Side};c{u.Cell};hp{u.Hp}/{u.MaxHp};dead{u.Dead};acted{u.Acted};p{u.Progress}/{u.TickTarget};mod{u.WeaponTickModifier};cur{cur};res{res}");
        }

        return sb.ToString();
    }

    private static string DescribeCommand(KernelCommandRecord command)
    {
        var plan = command.Plan is null
            ? "-"
            : string.Join(",", command.Plan.Steps.Select(s => $"{s.ActionId}:{s.TargetUnitId}:{s.TargetPositionId}"));
        return $"{command.CommandId}|plan={plan}|unit={command.UnitId}|newTarget={command.NewTarget}";
    }

    private static void AssertLogsEquivalent(ReplayLog expected, ReplayLog actual)
    {
        Assert.Equal(expected.FormatVersion, actual.FormatVersion);
        Assert.Equal(expected.RulesetId, actual.RulesetId);
        Assert.Equal(expected.Seed, actual.Seed);
        Assert.Equal(expected.ConfigurationDigest, actual.ConfigurationDigest);
        Assert.Equal(expected.FinalRevision, actual.FinalRevision);
        Assert.Equal(expected.FinalDigest, actual.FinalDigest);
        Assert.Equal(expected.Units, actual.Units);
        Assert.Equal(
            expected.Commands.Select(DescribeCommand),
            actual.Commands.Select(DescribeCommand));
    }

    [Fact]
    public void Export_then_replay_reproduces_state_events_and_log()
    {
        var original = PlaySample();
        var log = original.ExportReplay();
        Assert.True(log.Commands.Count >= 9);

        var result = KernelMatch.Replay(log, KernelRuleset.Baseline);

        Assert.True(result.Ok, result.Failure?.ToString());
        Assert.Null(result.Failure);
        var rebuilt = result.Match!;
        Assert.Equal(DescribeState(original), DescribeState(rebuilt));
        Assert.Equal(original.Events.Count, rebuilt.Events.Count);
        AssertLogsEquivalent(log, rebuilt.ExportReplay());
    }

    [Fact]
    public void Replay_recomputes_structured_damage_outcomes_identically()
    {
        var original = PlaySample();
        var replay = KernelMatch.Replay(original.ExportReplay(), KernelRuleset.Baseline);
        Assert.True(replay.Ok, replay.Failure?.ToString());

        var originalDamage = original.Events.Select(entry => entry.Event)
            .OfType<DamageDealt>().ToArray();
        var replayDamage = replay.Match!.Events.Select(entry => entry.Event)
            .OfType<DamageDealt>().ToArray();
        Assert.NotEmpty(originalDamage);
        Assert.Equal(originalDamage.Length, replayDamage.Length);
        for (var i = 0; i < originalDamage.Length; i++)
        {
            Assert.Equal(originalDamage[i].Amount, replayDamage[i].Amount);
            Assert.Equal(originalDamage[i].BeforeHp, replayDamage[i].BeforeHp);
            Assert.Equal(originalDamage[i].AfterHp, replayDamage[i].AfterHp);
            Assert.Equal(originalDamage[i].Outcomes, replayDamage[i].Outcomes);
        }
    }

    [Fact]
    public void Replay_preserves_position_target_and_unit_moved_event()
    {
        var match = KernelMatch.Create(11, SampleUnits(), skills: Skills);
        Assert.True(match.BeginBattle());
        for (var tick = 0; tick < 200 && match.State.Battle.PendingUnitId != Id(1); tick++)
        {
            if (match.State.Battle.PendingUnitId is UnitId pending)
                Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
            else
                Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        var move = new KernelPlan([new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "P0-2")]);
        Assert.True(match.SubmitPlan(move).Accepted);

        var log = match.ExportReplay();
        Assert.Equal("P0-2", log.Commands[^1].Plan!.Steps[0].TargetPositionId);
        Assert.Contains(match.Events, entry => entry.Event is UnitMoved { PositionId: "P0-2" });

        var replay = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(replay.Ok, replay.Failure?.ToString());
        Assert.Equal(log.FinalDigest, replay.Match!.ExportReplay().FinalDigest);
        // The round settlement compacts the sole surviving ally back to the front slot after the move.
        Assert.Equal("P0-3", replay.Match.State.Battle.Find(Id(1))!.PositionId);
        Assert.Equal(Id(1), replay.Match.State.Battle.FindPosition("P0-3")!.OccupantUnitId);
        Assert.Contains(replay.Match.Events, entry => entry.Event is UnitMoved { PositionId: "P0-2" });
    }

    [Fact]
    public void Export_is_deterministic_and_independent_of_seed_enumeration_order()
    {
        var forward = PlaySample(reverseUnits: false).ExportReplay();
        var reversed = PlaySample(reverseUnits: true).ExportReplay();

        Assert.Equal(forward.Units, reversed.Units);
        AssertLogsEquivalent(forward, reversed);
    }

    [Fact]
    public async Task Replay_is_deterministic_under_parallel_rebuilds()
    {
        var log = PlaySample().ExportReplay();
        var digests = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            var result = KernelMatch.Replay(log, KernelRuleset.Baseline);
            Assert.True(result.Ok);
            return result.Match!.ExportReplay().FinalDigest;
        })));

        Assert.All(digests, digest => Assert.Equal(log.FinalDigest, digest));
    }

    [Fact]
    public void Replay_rejects_unsupported_format()
    {
        var log = PlaySample().ExportReplay();

        var result = KernelMatch.Replay(log with { FormatVersion = ReplayLog.CurrentFormatVersion + 1 }, KernelRuleset.Baseline);

        Assert.False(result.Ok);
        Assert.Equal(ReplayFailureCode.UnsupportedFormat, result.Failure!.Code);
        Assert.Equal(-1, result.Failure.CommandIndex);
    }

    [Fact]
    public void Replay_rejects_ruleset_mismatch()
    {
        var log = PlaySample().ExportReplay();
        var otherRuleset = new KernelRuleset("another.ruleset.v1", TimingPolicySet.Default, ActionRegistry.Default);

        var result = KernelMatch.Replay(log, otherRuleset);

        Assert.False(result.Ok);
        Assert.Equal(ReplayFailureCode.RulesetMismatch, result.Failure!.Code);
    }

    [Fact]
    public void Replay_rejects_configuration_tampering()
    {
        var log = PlaySample().ExportReplay();

        var seedChanged = KernelMatch.Replay(log with { Seed = log.Seed + 1 }, KernelRuleset.Baseline);
        Assert.False(seedChanged.Ok);
        Assert.Equal(ReplayFailureCode.ConfigurationMismatch, seedChanged.Failure!.Code);

        var unitsTampered = log.Units.ToArray();
        unitsTampered[0] = unitsTampered[0] with { ReserveWeapon = null };
        var unitChanged = KernelMatch.Replay(log with { Units = unitsTampered }, KernelRuleset.Baseline);
        Assert.False(unitChanged.Ok);
        Assert.Equal(ReplayFailureCode.ConfigurationMismatch, unitChanged.Failure!.Code);
    }

    [Fact]
    public void Replay_rejects_unknown_and_malformed_commands()
    {
        var log = PlaySample().ExportReplay();

        var withUnknown = log with
        {
            Commands = [.. log.Commands, new KernelCommandRecord("future.command")],
        };
        var unknown = KernelMatch.Replay(withUnknown, KernelRuleset.Baseline);
        Assert.False(unknown.Ok);
        Assert.Equal(ReplayFailureCode.UnsupportedCommand, unknown.Failure!.Code);
        Assert.Equal(log.Commands.Count, unknown.Failure.CommandIndex);

        var withMalformed = log with
        {
            Commands = [.. log.Commands, new KernelCommandRecord(KernelCommandIds.SubmitPlan)],
        };
        var malformed = KernelMatch.Replay(withMalformed, KernelRuleset.Baseline);
        Assert.False(malformed.Ok);
        Assert.Equal(ReplayFailureCode.MalformedCommand, malformed.Failure!.Code);
        Assert.Equal(log.Commands.Count, malformed.Failure.CommandIndex);

        var malformedKill = log with
        {
            Commands = [.. log.Commands, new KernelCommandRecord(KernelCommandIds.Kill, UnitId: Id(1), NewTarget: 9)],
        };
        var extraPayload = KernelMatch.Replay(malformedKill, KernelRuleset.Baseline);
        Assert.False(extraPayload.Ok);
        Assert.Equal(ReplayFailureCode.MalformedCommand, extraPayload.Failure!.Code);
    }

    [Fact]
    public void Replay_rejects_a_command_that_no_longer_succeeds()
    {
        var log = PlaySample().ExportReplay();
        var tampered = log with
        {
            Commands = [new KernelCommandRecord(KernelCommandIds.Kill, UnitId: Id(1)), .. log.Commands.Skip(1)],
        };

        var result = KernelMatch.Replay(tampered, KernelRuleset.Baseline);

        Assert.False(result.Ok);
        Assert.Equal(ReplayFailureCode.CommandRejected, result.Failure!.Code);
        Assert.Equal(0, result.Failure.CommandIndex);
    }

    [Fact]
    public void Replay_checks_final_revision_then_final_digest()
    {
        var log = PlaySample().ExportReplay();

        var revisionChanged = KernelMatch.Replay(log with { FinalRevision = log.FinalRevision + 1 }, KernelRuleset.Baseline);
        Assert.False(revisionChanged.Ok);
        Assert.Equal(ReplayFailureCode.FinalRevisionMismatch, revisionChanged.Failure!.Code);

        var flipped = (log.FinalDigest[0] == '0' ? '1' : '0') + log.FinalDigest[1..];
        var digestChanged = KernelMatch.Replay(log with { FinalDigest = flipped }, KernelRuleset.Baseline);
        Assert.False(digestChanged.Ok);
        Assert.Equal(ReplayFailureCode.FinalDigestMismatch, digestChanged.Failure!.Code);
    }

    [Fact]
    public void Replay_rejects_null_log_sections()
    {
        var log = PlaySample().ExportReplay();

        var result = KernelMatch.Replay(log with { Commands = null! }, KernelRuleset.Baseline);

        Assert.False(result.Ok);
        Assert.Equal(ReplayFailureCode.MalformedLog, result.Failure!.Code);
    }

    private sealed class PassAction : IActionDefinition
    {
        public string ActionId => "test.pass";
        public ActionLockSlot LockSlot => ActionLockSlot.Prep;

        public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
            => step.TargetUnitId is null ? null : ActionRejectCode.TargetNotAllowed;

        public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
        {
            // Intentionally no effect; the step event and consumption are enough to prove registry replay.
        }
    }

    [Fact]
    public void Replay_requires_the_declared_ruleset_and_can_run_custom_actions()
    {
        var customActions = ActionRegistry.Default.With(new PassAction());
        var match = KernelMatch.Create(
            21,
            [UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 5)],
            actions: customActions,
            rulesetId: "test.custom.v1");
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        var pass = new KernelPlan([new PlanStep("test.pass")]);
        Assert.True(match.SubmitPlan(pass).Accepted);
        Assert.Equal(KernelOutcome.Player0Win, match.State.Battle.Outcome);

        var log = match.ExportReplay();

        var baselineAttempt = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.False(baselineAttempt.Ok);
        Assert.Equal(ReplayFailureCode.RulesetMismatch, baselineAttempt.Failure!.Code);

        var customRuleset = new KernelRuleset("test.custom.v1", TimingPolicySet.Default, customActions);
        var result = KernelMatch.Replay(log, customRuleset);
        Assert.True(result.Ok, result.Failure?.ToString());
        Assert.Equal(DescribeState(match), DescribeState(result.Match!));
        Assert.Contains(result.Match!.Events, e => e.Event is ActionStepExecuted { ActionId: "test.pass" });
        AssertLogsEquivalent(log, result.Match.ExportReplay());
    }

    [Fact]
    public void Operation_id_is_carried_by_every_event_in_a_plan_and_survives_replay()
    {
        var match = KernelMatch.Create(
            17,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 8, currentWeapon: Blade, reserveWeapon: BladeBackup),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 2, maxHp: 8, currentWeapon: Bow),
            ],
            skills: Skills);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId != Id(1); i++)
        {
            if (match.State.Battle.PendingUnitId is not null)
            {
                Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
            }
            else
            {
                Assert.True(match.AdvanceTick());
            }
        }

        var actor = match.State.Battle.PendingUnitId!.Value;
        Assert.Equal(Id(1), actor);
        var actorState = match.State.Battle.Find(actor)!;
        var target = match.State.Battle.Units.Single(unit => unit.Side != actorState.Side);
        var targetId = actorState.Current?.Profile.AttackMode == TargetMode.Single ? target.Id : (UnitId?)null;
        var operationId = new OperationId("intent:0:plan-42");

        var submission = match.SubmitPlan(
            new KernelPlan([
                new PlanStep(BaselineActions.PrepSwitch),
                new PlanStep(BaselineActions.CombatAttack, targetId),
            ]),
            operationId);

        Assert.True(submission.Accepted, submission.Reject?.ToString());
        var log = match.ExportReplay();
        Assert.Equal(operationId, log.Commands[^1].RootOperationId);
        var operationEvents = match.Events.Where(item => item.RootOperationId == operationId).ToArray();
        Assert.NotEmpty(operationEvents);
        Assert.Equal(2, operationEvents.Count(item => item.Event is ActionStepExecuted));
        Assert.Contains(operationEvents, item => item.Event is ActionConsumed);
        Assert.All(operationEvents, item => Assert.Equal(operationId, item.RootOperationId));

        var replay = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(replay.Ok, replay.Failure?.ToString());
        Assert.Equal(
            operationEvents.Select(item => (item.Sequence, item.CauseEventId, item.Event.GetType().Name, item.RootOperationId)),
            replay.Match!.Events.Where(item => item.RootOperationId == operationId)
                .Select(item => (item.Sequence, item.CauseEventId, item.Event.GetType().Name, item.RootOperationId)));
    }

    [Fact]
    public void Generated_operation_id_is_stable_across_equivalent_kernel_rebuilds()
    {
        static (OperationId? OperationId, string Digest) Play()
        {
            var match = KernelMatch.Create(17, SampleUnits(), skills: Skills);
            Assert.True(match.BeginBattle());
            Assert.True(match.AdvanceTick());
            var actor = match.State.Battle.PendingUnitId!.Value;
            var actorState = match.State.Battle.Find(actor)!;
            var target = match.State.Battle.Units.Single(unit => unit.Side != actorState.Side);
            var targetId = actorState.Current?.Profile.AttackMode == TargetMode.Single ? target.Id : (UnitId?)null;
            var submission = match.SubmitPlan(
                new KernelPlan([new PlanStep(BaselineActions.CombatAttack, targetId)]));
            Assert.True(submission.Accepted, submission.Reject?.ToString());
            var log = match.ExportReplay();
            return (log.Commands[^1].RootOperationId, log.FinalDigest);
        }

        var first = Play();
        var rebuilt = Play();

        Assert.Equal(new OperationId("kernel.submit-plan:3"), first.OperationId);
        Assert.Equal(first.OperationId, rebuilt.OperationId);
        Assert.Equal(first.Digest, rebuilt.Digest);
    }

    [Fact]
    public void Replay_preserves_legacy_submit_plan_commands_without_root_operation_id()
    {
        var match = KernelMatch.Create(19, SampleUnits(), skills: Skills);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        var actor = match.State.Battle.PendingUnitId!.Value;
        var actorState = match.State.Battle.Find(actor)!;
        var target = match.State.Battle.Units.Single(unit => unit.Side != actorState.Side);
        var targetId = actorState.Current?.Profile.AttackMode == TargetMode.Single ? target.Id : (UnitId?)null;

        var submission = match.SubmitPlan(
            new KernelPlan([new PlanStep(BaselineActions.CombatAttack, targetId)]),
            generateRootOperationId: false);

        Assert.True(submission.Accepted, submission.Reject?.ToString());
        var log = match.ExportReplay();
        Assert.Null(log.Commands[^1].RootOperationId);
        Assert.DoesNotContain(match.Events, item => item.RootOperationId is not null);

        var replay = KernelMatch.Replay(log, KernelRuleset.Baseline);

        Assert.True(replay.Ok, replay.Failure?.ToString());
        Assert.Equal(log.FinalDigest, replay.Match!.ExportReplay().FinalDigest);
    }

    [Fact]
    public void Rejected_commands_and_failed_submissions_stay_out_of_the_log()
    {
        var match = KernelMatch.Create(3, [UnitSeed.Of(1, 2, weaponTickModifier: 0)]);
        Assert.Empty(match.ExportReplay().Commands);

        Assert.False(match.Kill(Id(1)));
        Assert.Empty(match.ExportReplay().Commands);

        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.AdvanceTick());
        var pending = match.State.Battle.PendingUnitId;
        Assert.NotNull(pending);
        var beforeRejected = match.ExportReplay().Commands.Count;

        var rejected = match.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.CombatAttack)]));
        Assert.False(rejected.Accepted);
        Assert.Equal(beforeRejected, match.ExportReplay().Commands.Count);

        Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
        var log = match.ExportReplay();
        Assert.Equal(beforeRejected + 1, log.Commands.Count);
        Assert.Equal(KernelCommandIds.SubmitPlan, log.Commands[^1].CommandId);

        var replay = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(replay.Ok, replay.Failure?.ToString());
        AssertLogsEquivalent(log, replay.Match!.ExportReplay());
    }
}

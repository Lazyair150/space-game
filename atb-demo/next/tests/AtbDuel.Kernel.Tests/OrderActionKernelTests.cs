using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class OrderActionKernelTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);
    private static readonly OrderSkillSpec BoundSkill = new(
        "sk-order-test", EffectKind.Damage, TargetSide.Enemy, TargetMode.Group, 5, 2, 1, false);

    private sealed class ScriptedOrderPort : IOrderActionPort
    {
        private readonly Queue<OrderActionPreview> _previews = new();

        public OrderActionPreview DefaultPreview { get; set; } = new(OrderActionReadiness.Feasible, 2, 3) { Skill = BoundSkill };

        public OrderActionExecution Execution { get; set; } = new(OrderActionOutcome.Delivered, 2, 2, 4, 3) { Skill = BoundSkill };

        public List<OrderActionRequest> Requests { get; } = [];

        public int PreviewCalls { get; private set; }

        public int ExecuteCalls { get; private set; }

        public void EnqueuePreviews(params OrderActionPreview[] previews)
        {
            foreach (var preview in previews)
            {
                _previews.Enqueue(preview);
            }
        }

        public OrderActionPreview PreviewOrder(OrderActionRequest request)
        {
            PreviewCalls++;
            Requests.Add(request);
            return _previews.Count > 0 ? _previews.Dequeue() : DefaultPreview;
        }

        public OrderActionExecution ExecuteOrder(OrderActionRequest request)
        {
            ExecuteCalls++;
            Requests.Add(request);
            return Execution;
        }
    }

    private sealed class RecordingObserver : ITickEndObserver
    {
        public List<(int WorldTick, int Revision)> Calls { get; } = [];

        public void OnTickEnded(MatchState state, int worldTick)
            => Calls.Add((worldTick, (int)state.Meta.Revision));
    }

    private static UnitSeed[] DuelUnits() =>
    [
        UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10, currentWeapon: Blade),
        UnitSeed.Battle(2, KernelSide.Player1, 4, 3, maxHp: 10),
    ];

    private static KernelMatch StartPending(
        IOrderActionPort? port,
        CapabilityRegistry? capabilities = null,
        ITickEndObserver? observer = null)
    {
        var match = KernelMatch.Create(
            1,
            DuelUnits(),
            capabilities: capabilities,
            orderActions: port,
            tickEndObserver: observer);
        if (port is not null)
        {
            Assert.True(match.RegisterOrderAbility(1, 1));
        }

        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return match;
    }

    private static KernelPlan Plan(params PlanStep[] steps) => new(steps);

    private static PlanStep OrderStep(int? optionId = 1, string? version = "1.2.3", UnitId? target = null)
        => new(BaselineActions.CombatOrder, target, optionId, version);

    [Fact]
    public void Order_action_uses_combat_lock_has_no_target_and_does_not_bind_weapon()
    {
        var port = new ScriptedOrderPort();
        var match = StartPending(port);
        var tickBefore = match.State.Battle.WorldTick;
        var actorBefore = match.State.Battle.Find(Id(1))!;
        var currentBefore = actorBefore.Current!.InstanceId;

        var conflict = match.PreviewPlan(Plan(
            new PlanStep(BaselineActions.CombatAttack, Id(2)),
            OrderStep()));
        Assert.False(conflict.Accepted);
        Assert.Equal((ActionRejectCode.LockAlreadyUsed, 1), (conflict.Reject!.Code, conflict.Reject.StepIndex));

        var preview = match.PreviewPlan(Plan(OrderStep()));
        Assert.True(preview.Accepted);
        var step = Assert.Single(preview.Steps);
        Assert.Equal(ActionLockSlot.Combat, step.LockSlot);
        Assert.Collection(
            step.Effects,
            effect =>
            {
                Assert.Equal(PreviewEffectKind.OrderAction, effect.Kind);
                Assert.Equal((Id(1), 2, 3), (effect.Unit, effect.Value, effect.CandidateCount));
            },
            effect => Assert.Equal((PreviewEffectKind.Damage, Id(2), Id(1), 2), (effect.Kind, effect.Unit, effect.OtherUnit, effect.Value)));
        Assert.Equal(0, port.ExecuteCalls);

        var submitted = match.SubmitPlan(Plan(OrderStep()));
        Assert.True(submitted.Accepted);
        Assert.Equal(1, port.ExecuteCalls);
        Assert.Equal(new OrderActionRequest(Id(1), 1, "1.2.3"), port.Requests[^1]);
        Assert.Equal(tickBefore, match.State.Battle.WorldTick);
        Assert.Equal(currentBefore, match.State.Battle.Find(Id(1))!.Current!.InstanceId);
        Assert.Equal(Id(1), match.State.Battle.Find(Id(1))!.Current!.InstanceId.Owner);
        Assert.True(match.State.Battle.Find(Id(1))!.Acted);
        Assert.Null(match.State.Battle.PendingUnitId);

        var events = match.Events.Select(e => e.Event).ToArray();
        var resolved = Assert.Single(events.OfType<OrderActionResolved>());
        Assert.Equal((Id(1), 1, OrderActionOutcome.Delivered, 2, 2, 4, 3),
            (resolved.Actor, resolved.OrderId, resolved.Outcome, resolved.DeliveredJars, resolved.TotalJars, resolved.EventCount, resolved.ActualCost));
        Assert.Contains(events, e => e is ActionStepExecuted { ActionId: BaselineActions.CombatOrder, LockSlot: ActionLockSlot.Combat, Target: null });
        Assert.Contains(events, e => e is ActionConsumed { Unit: var unit } && unit == Id(1));
        Assert.DoesNotContain(events, e => e is WeaponConsumed or WeaponSwitched);
        Assert.Equal(8, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Contains(events, e => e is DamageDealt { Source: var source, Target: var target, Amount: 2 } && source == Id(1) && target == Id(2));
    }

    [Fact]
    public void Order_action_selection_and_readout_validation_maps_to_structured_rejects_without_side_effects()
    {
        var port = new ScriptedOrderPort();
        var match = StartPending(port);
        var revision = match.Revision;
        var events = match.Events.Count;

        AssertReject(match, Plan(OrderStep(optionId: null)), ActionRejectCode.OrderSelectionRequired);
        AssertReject(match, Plan(OrderStep(version: null)), ActionRejectCode.OrderReadoutRequired);
        AssertReject(match, Plan(OrderStep(version: "")), ActionRejectCode.OrderReadoutRequired);
        AssertReject(match, Plan(OrderStep(target: Id(2))), ActionRejectCode.TargetNotAllowed);

        var cases = new (OrderActionReadiness Readiness, ActionRejectCode Code)[]
        {
            (OrderActionReadiness.SelectionRequired, ActionRejectCode.OrderSelectionRequired),
            (OrderActionReadiness.NotFound, ActionRejectCode.OrderNotFound),
            (OrderActionReadiness.Unavailable, ActionRejectCode.OrderUnavailable),
            (OrderActionReadiness.Infeasible, ActionRejectCode.OrderInfeasible),
            (OrderActionReadiness.ReadoutRequired, ActionRejectCode.OrderReadoutRequired),
            (OrderActionReadiness.ReadoutStale, ActionRejectCode.OrderReadoutStale),
        };
        foreach (var (readiness, code) in cases)
        {
            port.DefaultPreview = new OrderActionPreview(readiness, 0, 0);
            AssertReject(match, Plan(OrderStep()), code);
        }

        Assert.Equal(revision, match.Revision);
        Assert.Equal(events, match.Events.Count);
        Assert.Equal(0, port.ExecuteCalls);

        // Missing port -> OrderUnavailable; no execution.
        var noPort = StartPending(port: null);
        var noPortReject = noPort.PreviewPlan(Plan(OrderStep())).Reject!.Code;
        Assert.Equal(ActionRejectCode.OrderUnavailable, noPortReject);

        // The global capability is no longer the grant; the acting unit's installed order and its
        // feasible binding are. Other actions' capability semantics are unchanged.
        port.DefaultPreview = new OrderActionPreview(OrderActionReadiness.Feasible, 2, 3) { Skill = BoundSkill };
        var disabled = StartPending(port, CapabilityRegistry.Baseline.WithDisabled(KernelCapabilities.CombatOrder));
        var callsBefore = port.PreviewCalls;
        var gated = disabled.PreviewPlan(Plan(OrderStep()));
        Assert.True(gated.Accepted, gated.Reject?.Code.ToString());
        Assert.Equal(callsBefore + 1, port.PreviewCalls);
    }

    private static void AssertReject(KernelMatch match, KernelPlan plan, ActionRejectCode code)
    {
        var preview = match.PreviewPlan(plan);
        Assert.False(preview.Accepted);
        Assert.Equal(code, preview.Reject!.Code);
        var submission = match.SubmitPlan(plan);
        Assert.False(submission.Accepted);
        Assert.Equal(code, submission.Reject!.Code);
    }

    [Fact]
    public void Order_action_preview_is_pure_and_execution_reports_each_terminal_outcome_once()
    {
        var port = new ScriptedOrderPort();
        var match = StartPending(port);
        var stateBefore = DescribeState(match);

        var first = match.PreviewPlan(Plan(OrderStep()));
        var second = match.PreviewPlan(Plan(OrderStep()));
        Assert.True(first.Accepted && second.Accepted);
        Assert.Equal(stateBefore, DescribeState(match));
        Assert.Equal(0, port.ExecuteCalls);

        var outcomes = new[]
        {
            OrderActionOutcome.Delivered,
            OrderActionOutcome.Failed,
            OrderActionOutcome.Aborted,
            OrderActionOutcome.Faulted,
            OrderActionOutcome.Blocked,
            OrderActionOutcome.LimitReached,
            OrderActionOutcome.Cancelled,
            OrderActionOutcome.NotStarted,
        };
        foreach (var outcome in outcomes)
        {
            var freshPort = new ScriptedOrderPort
            {
                Execution = new OrderActionExecution(outcome, outcome == OrderActionOutcome.Delivered ? 2 : 0, 2, 1, 5)
                {
                    Skill = outcome == OrderActionOutcome.Delivered ? BoundSkill : null,
                },
            };
            var fresh = StartPending(freshPort);
            var tick = fresh.State.Battle.WorldTick;
            var result = fresh.SubmitPlan(Plan(OrderStep()));
            Assert.True(result.Accepted);
            var resolved = Assert.Single(fresh.Events.Select(e => e.Event).OfType<OrderActionResolved>());
            Assert.Equal(outcome, resolved.Outcome);
            Assert.Equal(tick, fresh.State.Battle.WorldTick);
            Assert.True(fresh.State.Battle.Find(Id(1))!.Acted);
            Assert.Null(fresh.State.Battle.PendingUnitId);
        }
    }

    [Fact]
    public void Order_action_execution_revalidates_and_skips_when_readout_becomes_stale()
    {
        var port = new ScriptedOrderPort();
        port.EnqueuePreviews(
            new OrderActionPreview(OrderActionReadiness.Feasible, 2, 3) { Skill = BoundSkill },
            new OrderActionPreview(OrderActionReadiness.ReadoutStale, 0, 0));
        var match = StartPending(port);
        var tick = match.State.Battle.WorldTick;

        var submitted = match.SubmitPlan(Plan(OrderStep()));
        Assert.True(submitted.Accepted);
        Assert.Equal(0, port.ExecuteCalls);
        var events = match.Events.Select(e => e.Event).ToArray();
        Assert.Contains(events, e => e is ActionSkipped { ActionId: BaselineActions.CombatOrder, Reason: ActionRejectCode.OrderReadoutStale });
        Assert.DoesNotContain(events, e => e is OrderActionResolved);
        Assert.Contains(events, e => e is ActionConsumed);
        Assert.True(match.State.Battle.Find(Id(1))!.Acted);
        Assert.Equal(tick, match.State.Battle.WorldTick);
    }

    [Fact]
    public void Order_action_replay_uses_the_same_port_and_requires_it_for_rebuild()
    {
        var port = new ScriptedOrderPort();
        var match = StartPending(port);
        Assert.True(match.SubmitPlan(Plan(OrderStep())).Accepted);
        var log = match.ExportReplay();
        Assert.Contains(log.Commands, c =>
            c.CommandId == KernelCommandIds.SubmitPlan &&
            c.Plan!.Steps[0].OptionId == 1 &&
            c.Plan.Steps[0].OptionVersion == "1.2.3");

        var replayRuleset = KernelRuleset.Baseline with { OrderActions = new ScriptedOrderPort() };
        var rebuilt = KernelMatch.Replay(log, replayRuleset);
        Assert.True(rebuilt.Ok, rebuilt.Failure?.Code.ToString());
        Assert.Equal(log.FinalDigest, rebuilt.Match!.ExportReplay().FinalDigest);
        Assert.Equal(OrderActionOutcome.Delivered, Assert.Single(rebuilt.Match.Events.Select(e => e.Event).OfType<OrderActionResolved>()).Outcome);

        var missingPort = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.False(missingPort.Ok);
        Assert.Equal(ReplayFailureCode.CommandRejected, missingPort.Failure!.Code);

        var tampered = log with
        {
            Commands = log.Commands
                .Select(c => c.CommandId == KernelCommandIds.SubmitPlan
                    ? c with { Plan = new KernelPlan([OrderStep(version: "9.9.9")]) }
                    : c)
                .ToArray(),
        };
        var tamperedResult = KernelMatch.Replay(tampered, replayRuleset);
        Assert.False(tamperedResult.Ok);
        Assert.Equal(ReplayFailureCode.FinalDigestMismatch, tamperedResult.Failure!.Code);
    }

    [Fact]
    public void Tick_end_observer_runs_only_for_accepted_ticks_and_during_replay()
    {
        var observer = new RecordingObserver();
        var match = StartPending(port: null, observer: observer);
        var tick = match.State.Battle.WorldTick;
        Assert.Equal(tick, observer.Calls.Count);
        Assert.Equal((tick, match.Events[^1].Revision), observer.Calls[^1]);
        Assert.Contains(observer.Calls, c => c.WorldTick == 1);

        // Pending actor blocks AdvanceTick; observer must not run.
        var count = observer.Calls.Count;
        Assert.False(match.AdvanceTick());
        Assert.Equal(count, observer.Calls.Count);

        Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
        Assert.True(match.AdvanceTick());
        Assert.Equal(count + 1, observer.Calls.Count);
        Assert.Equal(match.State.Battle.WorldTick, observer.Calls[^1].WorldTick);

        var log = match.ExportReplay();
        var replayObserver = new RecordingObserver();
        var rebuilt = KernelMatch.Replay(
            log,
            KernelRuleset.Baseline with { TickEndObserver = replayObserver });
        Assert.True(rebuilt.Ok, rebuilt.Failure?.Code.ToString());
        Assert.Equal(observer.Calls, replayObserver.Calls);
    }

    private static string DescribeState(KernelMatch match)
    {
        var b = match.State.Battle;
        var units = string.Join("|", b.Units.OrderBy(u => u.Id).Select(u =>
            $"{u.Id}:{u.Cell}:{u.Hp}:{u.Acted}:{u.Progress}/{u.TickTarget}:{u.Current?.InstanceId.Ordinal}:{u.Reserve?.InstanceId.Ordinal}"));
        return $"rev={match.Revision};phase={b.Phase};round={b.Round};tick={b.WorldTick};pending={b.PendingUnitId};events={match.Events.Count};units={units}";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// SC-09 跨模块集成：正常闭环、Check 拒绝、Apply 故障、参与者拒绝/异常、
/// Observer 异常/重入、Abort 与终态结算，全部检查终态而不只看返回值。
/// </summary>
public sealed class IntegrationScenarioTests
{
    private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(type, counts);
    }

    private static OrderDemand LongDemand() => Demand(OrderType.B, ("长", LiquidMark.Empty, 1));

    private static World TwoWaysWorld()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 0), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("方", LiquidMark.Yang));
        return world;
    }

    [Fact]
    public void HappyPathDeliversAndPublishesFactsAcrossCommits()
    {
        var world = TwoWaysWorld();
        var observer = new RecordingObserver();
        world.RegisterCommitObserver(observer);
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(LongDemand(), out var execution));
        var run = scheduler.RunUntilIdle();

        Assert.False(run.Blocked);
        Assert.Equal(ExecutionState.Delivered, execution!.State);
        Assert.Empty(world.Order.Jars);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.False(world.IsCommitFaulted);
        Assert.Empty(world.Main.Workbench!.OperationQueue.Entries);

        var facts = observer.Commits.SelectMany(commit => commit.Facts ?? []).ToList();
        Assert.Contains(facts, fact => fact is ExecutionBoundFact);
        Assert.True(facts.Count(fact => fact is GateOpenedFact) >= 2);
        Assert.Contains(facts, fact => fact is QueueEnqueuedFact);
        Assert.Contains(facts, fact => fact is ExecutionDeliveredFact);
        Assert.Contains(facts, fact => fact is AttemptSucceededFact);
        Assert.Contains(facts, fact => fact is OrderFulfilledFact);

        var settlement = observer.Commits.Single(commit => commit.Facts!.Any(fact => fact is OrderFulfilledFact));
        Assert.Contains(settlement.Facts!, fact => fact is ExecutionDeliveredFact);
        Assert.Contains(settlement.Facts!, fact => fact is AttemptSucceededFact);
        Assert.Equal(settlement.Identity!.Value.CommitId, settlement.Context!.CommitId);
        Assert.Equal(CommitPhase.Notify, settlement.Context.Phase);
    }

    [Fact]
    public void InfeasibleOrderIsRejectedBeforeAnyWrite()
    {
        var world = TwoWaysWorld();
        var version = world.Version;

        var error = Assert.Throws<InvalidOperationException>(
            () => Execution.Create(world, Demand(OrderType.B, ("长", LiquidMark.Empty, 8))));

        Assert.Contains("订单不可行", error.Message);
        Assert.Equal(version, world.Version);
        Assert.Equal(0, world.Resource.ReservedLiquidCount);
        Assert.DoesNotContain(world.Resource.Jars, jar => jar.ExecutionId is not null);
        Assert.Empty(world.Main.Workbench!.OperationQueue.Entries);
        Assert.Null(world.LastCommit);
    }

    [Fact]
    public void ApplyFaultMarksWorldAndRecordsProgress()
    {
        var world = TwoWaysWorld();
        var applied = new RecordingParticipant("ExecutionBound");
        var failing = new RecordingParticipant("GateOpened") { ThrowOnApply = true };
        world.RegisterCommitParticipant(applied);
        world.RegisterCommitParticipant(failing);

        var result = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                scope.AddFact(new ExecutionBoundFact(1, 1));
                scope.AddFact(new GateOpenedFact(1, 0, 1, 1, false, "None"));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(CommitPhase.Apply, fault.Phase);
        Assert.NotEmpty(fault.AppliedParticipants ?? []);
        Assert.True(fault.RequiresRecovery);

        var rejected = world.TryAddJar(world.Main, TestData.Jar("方"));
        Assert.Equal(WorldCommandRejection.InvalidState, rejected.Rejection);
    }

    [Fact]
    public void ParticipantRejectionBeforeMutationKeepsWorldUsable()
    {
        var world = TwoWaysWorld();
        world.RegisterCommitParticipant(new RecordingParticipant("ExecutionBound")
        {
            ValidationResult = WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "参与者拒绝。"),
        });

        var rejected = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.InvalidState, rejected.Rejection);
        Assert.False(world.IsCommitFaulted);
        Assert.Null(world.LastCommit);
        Assert.True(world.TryAddJar(world.Main, TestData.Jar("圆")));
    }

    [Fact]
    public void ObserverExceptionIsIsolatedAndCommitStaysCommitted()
    {
        var world = TwoWaysWorld();
        for (var index = 0; index < 20; index++)
        {
            world.RegisterCommitObserver(new ThrowingObserver());
        }

        var recorder = new RecordingObserver();
        world.RegisterCommitObserver(recorder);

        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(LongDemand(), out var execution));
        Assert.False(scheduler.RunUntilIdle().Blocked);

        Assert.Equal(ExecutionState.Delivered, execution!.State);
        Assert.NotEmpty(recorder.Commits);
        Assert.All(recorder.Commits, commit => Assert.NotNull(commit.Identity));
        Assert.True(world.CommitObserverErrors.Count <= 16);
    }

    [Fact]
    public void ObserverReentryIsRejectedWithoutCorruptingCommit()
    {
        var world = TwoWaysWorld();
        var observer = new ReentryObserver();
        world.RegisterCommitObserver(observer);
        observer.World = world;

        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(LongDemand(), out var execution));
        Assert.False(scheduler.RunUntilIdle().Blocked);

        Assert.Equal(ExecutionState.Delivered, execution!.State);
        Assert.NotEmpty(observer.Rejections);
        Assert.All(observer.Rejections, rejection => Assert.Equal(WorldCommandRejection.ReentrantMutation, rejection));
        Assert.False(world.IsCommitFaulted);
    }

    [Fact]
    public void AbortReleasesLocksReservationsAndQueueAndWorldRemainsUsable()
    {
        var world = TwoWaysWorld();
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(LongDemand(), out var execution));
        Assert.Contains(world.Resource.Jars, jar => jar.ExecutionId == execution!.ExecutionId);

        execution!.Abort("集成测试终止。");

        Assert.Equal(ExecutionState.Aborted, execution!.State);
        Assert.DoesNotContain(world.Resource.Jars, jar => jar.ExecutionId == execution!.ExecutionId);
        Assert.DoesNotContain(world.Main.Jars, jar => jar.ExecutionId == execution!.ExecutionId);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
        Assert.Empty(world.Main.Workbench!.OperationQueue.Entries);
        Assert.Empty(world.Secondary.Workbench!.OperationQueue.Entries);
        Assert.False(world.IsCommitFaulted);

        Assert.True(scheduler.TryStart(LongDemand(), out var second));
        Assert.NotEqual(execution!.ExecutionId, second!.ExecutionId);
    }

    [Fact]
    public void TerminalExecutionIgnoresFurtherSettlement()
    {
        var world = TwoWaysWorld();
        var scheduler = new WorldScheduler(world);
        Assert.True(scheduler.TryStart(LongDemand(), out var execution));
        Assert.False(scheduler.RunUntilIdle().Blocked);
        Assert.Equal(ExecutionState.Delivered, execution!.State);

        var commits = world.CommitEnvelopes.Count;
        var version = world.Version;
        execution!.Abort("重复结算。");

        Assert.Equal(ExecutionState.Delivered, execution!.State);
        Assert.Equal(commits, world.CommitEnvelopes.Count);
        Assert.Equal(version, world.Version);
        Assert.Empty(world.CommitFaults);
        Assert.Equal(0, world.Main.ReservedLiquidCount);
    }

    private sealed class RecordingObserver : IWorldCommitObserver
    {
        public List<CommitInfo> Commits { get; } = [];

        public bool WantsSnapshot => false;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) => Commits.Add(commit);
    }

    private sealed class ThrowingObserver : IWorldCommitObserver
    {
        public bool WantsSnapshot => false;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) =>
            throw new InvalidOperationException("observer boom");
    }

    private sealed class ReentryObserver : IWorldCommitObserver
    {
        public World? World { get; set; }

        public List<WorldCommandRejection> Rejections { get; } = [];

        public bool WantsSnapshot => false;

        public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot)
        {
            if (World is null)
            {
                return;
            }

            var result = World.TryAddJar(World.Resource, TestData.Jar("三角"));
            Rejections.Add(result.Rejection);
            if (result.Accepted)
            {
                throw new InvalidOperationException("重入写命令不应被接受。");
            }
        }
    }

    private sealed class RecordingParticipant : ICommitParticipant
    {
        public RecordingParticipant(params string[] factKinds) => FactKinds = factKinds;

        public IReadOnlyCollection<string> FactKinds { get; }

        public bool ThrowOnApply { get; set; }

        public WorldCommandResult? ValidationResult { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            ValidationResult ?? WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (ThrowOnApply)
            {
                throw new InvalidOperationException("参与者应用失败。");
            }
        }
    }
}

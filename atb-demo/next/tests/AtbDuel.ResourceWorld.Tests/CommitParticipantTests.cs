using System;
using System.Collections.Generic;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// C 阶段 Phase 3：提交参与者注册、只读校验、应用顺序与故障边界。
/// </summary>
public sealed class CommitParticipantTests
{
    private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary());

    private sealed class RecordingParticipant : ICommitParticipant
    {
        public RecordingParticipant(params string[] factKinds)
        {
            FactKinds = factKinds;
        }

        public IReadOnlyCollection<string> FactKinds { get; }

        public int ValidateCalls { get; private set; }

        public int ApplyCalls { get; private set; }

        public List<CommitPhase> Phases { get; } = [];

        public List<CommitContext> Contexts { get; } = [];

        public WorldCommandResult? ValidationResult { get; set; }

        public bool ThrowOnApply { get; set; }

        public string? Name { get; set; }

        public List<string>? SharedLog { get; set; }

        public Action<CommitContext>? OnValidate { get; set; }

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            ValidateCalls++;
            Phases.Add(context.Phase);
            Contexts.Add(context);
            OnValidate?.Invoke(context);
            return ValidationResult ?? WorldCommandResult.Success();
        }

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            ApplyCalls++;
            Phases.Add(context.Phase);
            Contexts.Add(context);
            SharedLog?.Add(Name ?? "participant");
            if (ThrowOnApply)
            {
                throw new InvalidOperationException("参与者应用失败。");
            }
        }
    }

    [Fact]
    public void ParticipantsMustRegisterBeforeFirstCommit()
    {
        var world = CreateWorld();
        Assert.True(world.Seal());

        var participant = new RecordingParticipant("ExecutionBound");

        var error = Assert.Throws<InvalidOperationException>(
            () => world.RegisterCommitParticipant(participant));

        Assert.Contains("第一次提交", error.Message);
    }

    [Fact]
    public void DuplicateFactKindRegistrationIsRejected()
    {
        var world = CreateWorld();
        world.RegisterCommitParticipant(new RecordingParticipant("ExecutionBound"));

        var error = Assert.Throws<InvalidOperationException>(
            () => world.RegisterCommitParticipant(new RecordingParticipant("ExecutionBound")));

        Assert.Contains("已经由另一个参与者应用", error.Message);
    }

    [Fact]
    public void ParticipantFactKindsAreSnapshottedAtRegistration()
    {
        var world = CreateWorld();
        var mutableKinds = new[] { "ExecutionBound" };
        var participant = new RecordingParticipant(mutableKinds);
        world.RegisterCommitParticipant(participant);
        mutableKinds[0] = "ExecutionDelivered";

        var result = world.RunTransition(
            TransitionKind.ExecutionLock,
            null,
            scope =>
            {
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.True(result.Accepted);
        Assert.Equal(1, participant.ValidateCalls);
        Assert.Equal(1, participant.ApplyCalls);
    }

    [Fact]
    public void ParticipantRegistrationRejectsDuplicateAndBlankFactKinds()
    {
        var duplicateWorld = CreateWorld();
        var duplicate = new RecordingParticipant("ExecutionBound", "ExecutionBound");
        Assert.Throws<ArgumentException>(() => duplicateWorld.RegisterCommitParticipant(duplicate));

        var blankWorld = CreateWorld();
        var blank = new RecordingParticipant(" ");
        Assert.Throws<ArgumentException>(() => blankWorld.RegisterCommitParticipant(blank));
    }

    [Fact]
    public void ParticipantContextCollectionsAreReadOnlySnapshots()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var participant = new RecordingParticipant("ExecutionBound")
        {
            OnValidate = context =>
            {
                Assert.Throws<NotSupportedException>(() =>
                    ((IList<ZoneCommitInfo>)context.ChangedZones!).Clear());
                Assert.Throws<NotSupportedException>(() =>
                    ((IList<QueueVersionInfo>)context.ChangedQueues!).Clear());
            },
        };
        world.RegisterCommitParticipant(participant);

        var execution = Execution.Create(
            world,
            new OrderDemand(
                OrderType.A,
                new Dictionary<JarType, int>
                {
                    [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1,
                }));

        Assert.NotNull(execution);
        Assert.Equal(1, participant.ValidateCalls);
        Assert.Equal(1, participant.ApplyCalls);
    }

    [Fact]
    public void ParticipantValidatesThenAppliesWithFacts()
    {
        var world = CreateWorld();
        world.Resource.AddJar(TestData.Jar("圆"));
        var participant = new RecordingParticipant("ExecutionBound");
        world.RegisterCommitParticipant(participant);

        var execution = Execution.Create(
            world,
            new OrderDemand(
                OrderType.A,
                new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1 }));

        Assert.Equal(1, participant.ValidateCalls);
        Assert.Equal(1, participant.ApplyCalls);
        Assert.Equal([CommitPhase.Validate, CommitPhase.Apply], participant.Phases);
        Assert.Equal(execution.ExecutionId, world.LastCommit!.ExecutionId);
        Assert.NotEmpty(participant.Contexts[0].ChangedZones!);
        Assert.NotNull(participant.Contexts[0].ChangedQueues);
    }

    [Fact]
    public void ParticipantRejectionBeforeMutationIsReturnedWithoutCommit()
    {
        var world = CreateWorld();
        var participant = new RecordingParticipant("ExecutionBound")
        {
            ValidationResult = WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "参与者拒绝。"),
        };
        world.RegisterCommitParticipant(participant);

        var result = world.RunTransition(
            TransitionKind.ExecutionDeliver,
            null,
            scope =>
            {
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.InvalidState, result.Rejection);
        Assert.False(world.IsCommitFaulted);
        Assert.Null(world.LastCommit);
        Assert.Equal(0, participant.ApplyCalls);
    }

    [Fact]
    public void ParticipantRejectionBeforeMutationDoesNotConsumeCommitId()
    {
        var world = CreateWorld();
        var participant = new RecordingParticipant("ExecutionBound")
        {
            ValidationResult = WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "参与者拒绝。"),
        };
        world.RegisterCommitParticipant(participant);

        var rejected = world.RunTransition(
            TransitionKind.ExecutionDeliver,
            null,
            scope =>
            {
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.InvalidState, rejected.Rejection);
        Assert.Null(world.LastCommit);

        participant.ValidationResult = WorldCommandResult.Success();
        var accepted = world.RunTransition(
            TransitionKind.ExecutionDeliver,
            null,
            scope =>
            {
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.True(accepted.Accepted);
        Assert.Equal(1, world.LastCommit!.Identity.CommitId.Value);
    }

    [Fact]
    public void ParticipantRejectionAfterMutationEntersCommitFault()
    {
        var world = CreateWorld();
        var participant = new RecordingParticipant("ExecutionBound")
        {
            ValidationResult = WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "参与者拒绝。"),
        };
        world.RegisterCommitParticipant(participant);

        var result = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        Assert.True(world.IsCommitFaulted);
        Assert.Equal(CommitPhase.Validate, world.CommitFaults[0].Phase);
    }

    [Fact]
    public void ParticipantApplyExceptionEntersCommitFault()
    {
        var world = CreateWorld();
        var participant = new RecordingParticipant("ExecutionBound") { ThrowOnApply = true };
        world.RegisterCommitParticipant(participant);

        var result = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                scope.AddFact(new ExecutionBoundFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        Assert.True(world.IsCommitFaulted);
        Assert.Equal(CommitPhase.Apply, world.CommitFaults[0].Phase);
        Assert.Single(world.CommitFaults);
    }

    [Fact]
    public void ParticipantsApplyInRegistrationOrder()
    {
        var world = CreateWorld();
        var log = new List<string>();
        world.RegisterCommitParticipant(new RecordingParticipant("ExecutionBound")
        {
            Name = "first",
            SharedLog = log,
        });
        world.RegisterCommitParticipant(new RecordingParticipant("ExecutionDelivered")
        {
            Name = "second",
            SharedLog = log,
        });

        var result = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                scope.AddFact(new ExecutionBoundFact(1, 1));
                scope.AddFact(new ExecutionDeliveredFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.True(result.Accepted);
        Assert.Equal(["first", "second"], log);
    }

    [Fact]
    public void FaultRecordCarriesFactKindsAndAppliedParticipants()
    {
        var world = CreateWorld();
        world.RegisterCommitParticipant(new RecordingParticipant("ExecutionBound"));
        world.RegisterCommitParticipant(new RecordingParticipant("ExecutionDelivered")
        {
            ThrowOnApply = true,
        });

        var result = world.RunTransition(
            TransitionKind.JarAdd,
            null,
            scope =>
            {
                world.Resource.AddJar(TestData.Jar("圆"), scope);
                scope.AddFact(new ExecutionBoundFact(1, 1));
                scope.AddFact(new ExecutionDeliveredFact(1, 1));
                return WorldCommandResult.Success();
            });

        Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Contains("ExecutionBound", fault.FactKinds!);
        Assert.Contains("RecordingParticipant", fault.AppliedParticipants!);
        Assert.True(fault.RequiresRecovery);
    }

    [Fact]
    public void SnapshotCarriesQueueVersion()
    {
        var world = CreateWorld();

        var snapshot = world.CaptureResourceSnapshot();
        var main = snapshot.Zones[1];

        Assert.NotNull(main.Workbench);
        Assert.Equal(world.Main.Workbench!.OperationQueue.Version, main.Workbench!.QueueVersion);
    }
}

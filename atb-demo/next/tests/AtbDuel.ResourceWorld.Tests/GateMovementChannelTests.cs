using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0016 H3 契约测试：放闸由内联转移改为「登记 → 世界按登记顺序处理 → 执行取回结果」。
/// <para>
/// 这些测试只断言 H3 引入的结构性契约：登记不移动、结果未取回前游标不推进、
/// 与宿主登记共用同一条通道顺序、中止不留孤儿登记、个体前置条件逐项可观察、重放确定。
/// 物理结果（部分放闸、液体整批）由既有测试覆盖。
/// </para>
/// </summary>
public sealed class GateMovementChannelTests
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

    private static World NewWorld(int mainJarCapacity = 7) =>
        new(TestData.MainWorkbench(jarCapacity: mainJarCapacity), TestData.Secondary());

    [Fact]
    public void GateRegistersIntoTheBoundaryChannelAndMovesNothingUntilTheWorldProcessesIt()
    {
        var world = NewWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        // 第一步只登记：载荷进入边界通道，世界里什么都没动。
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Gate, execution.State);
        Assert.True(execution.HasPendingGate);
        var boundary = execution.PendingGateBoundary!.Value;
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Empty(world.Main.Jars);
        Assert.Equal(1, world.MovementChannelFor(boundary).Count);
        Assert.Contains(world.LastCommit!.Facts, fact => fact is MovementRegisteredFact);

        // 世界还没处理：再走一步仍然等待，游标不推进，也不重复登记。
        Assert.False(execution.Step());
        Assert.Equal(0, execution.StepCount);
        Assert.Equal(1, world.MovementChannelFor(boundary).Count);

        var processed = world.ProcessMovementChannelHead(boundary);
        Assert.NotNull(processed);
        Assert.Equal(MovementOrigin.ExecutionGate, processed!.Origin);
        Assert.Same(jar, Assert.Single(world.Main.Jars));

        // 取回结果才发布放闸事件并推进游标。
        Assert.True(execution.Step());
        Assert.Equal(ExecutionState.Ready, execution.State);
        Assert.False(execution.HasPendingGate);
        var gate = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.GateOpened);
        Assert.Equal(1, gate.JarTransfer!.Moved);
        Assert.Equal(processed.CommitId, gate.CommitId);
        Assert.Equal(0, world.MovementChannelFor(boundary).ResultCount);
    }

    [Fact]
    public void GateWaitsBehindAnEarlierHostRegistrationOnTheSameBoundary()
    {
        var world = NewWorld();
        var gateJar = TestData.Jar("圆");
        var hostJar = TestData.Jar("方");
        world.Resource.AddJar(gateJar);
        world.Resource.AddJar(hostJar);
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        // 宿主先登记：放闸登记只能排在它后面，世界只有一条移动路径（D4）。
        var target = world.BoundaryTarget(MovementBoundary.ResourceToMain);
        var host = world.RegisterMovement(
            MovementBoundary.ResourceToMain,
            MovementOrigin.HostCommand,
            executionId: null,
            gateIndex: null,
            logicalActionId: "test:host-before-gate",
            jars: [hostJar],
            liquidType: LiquidMark.Empty,
            liquidCount: 0,
            boundaryJarCapacity: target.JarCapacity,
            boundaryLiquidCapacity: target.LiquidCapacity,
            boundaryAcceptedLiquids: target.AcceptedLiquids);
        Assert.True(host.Accepted, host.Result.Message);

        Assert.False(execution.Step());
        var channel = world.MovementChannelFor(MovementBoundary.ResourceToMain);
        Assert.Equal(2, channel.Count);
        Assert.Equal(host.Registration!.RegistrationId, channel.Pending[0].RegistrationId);
        Assert.Equal(execution.PendingGateRegistrationId, channel.Pending[1].RegistrationId);

        // 队首是宿主登记：世界先处理它，放闸仍在排队，执行不能插队。
        var first = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(first);
        Assert.Equal(MovementOrigin.HostCommand, first!.Origin);
        Assert.Same(hostJar, Assert.Single(world.Main.Jars));
        Assert.False(execution.Step());
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.GateOpened);

        var second = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(second);
        Assert.Equal(MovementOrigin.ExecutionGate, second!.Origin);
        Assert.True(execution.Step());
        Assert.Contains(execution.Events, item => item.Kind == ExecutionEventKind.GateOpened);
    }

    [Fact]
    public void AbortingWhileTheGateIsQueuedCancelsTheRegistrationAndLeavesNoOrphan()
    {
        var world = NewWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 1)));

        Assert.False(execution.Step());
        var boundary = execution.PendingGateBoundary!.Value;
        Assert.Equal(1, world.MovementChannelFor(boundary).Count);

        Assert.Equal(ExecutionState.Aborted, execution.Abort("测试：放闸排队中中止。"));

        Assert.Equal(0, world.MovementChannelFor(boundary).Count);
        Assert.Equal(0, world.PendingMovementCountForExecution(execution.ExecutionId!.Value));
        Assert.Empty(WorldInvariants.Check(world, new[] { execution }));
        // 登记从未被处理：jar 仍在资源区，锁已释放。
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Empty(world.Main.Jars);
        Assert.Null(jar.ExecutionId);
    }

    [Fact]
    public void GateEventReportsEveryIndividualPrecondition()
    {
        var world = NewWorld(mainJarCapacity: 2);
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("圆"));
        var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 2)));

        // 执行启动后外部占掉一个槽位：目标区只放得下一只，第二只因声明容量用尽而不移动。
        world.Main.AddJar(TestData.Jar("方"));

        Assert.Equal(ExecutionState.Failed, execution.Run());

        var gate = Assert.Single(execution.Events,
            item => item.Kind == ExecutionEventKind.GateOpened && item.FromZone == "资源区");
        Assert.Equal("Partial", gate.StepStatus);
        Assert.Equal(2, gate.JarTransfer!.Requested);
        Assert.Equal(1, gate.JarTransfer.Moved);
        Assert.Equal(1, gate.JarTransfer.Remaining);

        // 逐个体判定必须逐项可观察：移动的那只有 Moved，移不动的那只有稳定判据。
        Assert.Contains(gate.StepChecks!, check => check.Code == "Moved" && check.Passed);
        var blocked = Assert.Single(gate.StepChecks!, check =>
            check.Code == "DeclaredJarCapacityReached" && !check.Passed);
        Assert.False(string.IsNullOrWhiteSpace(blocked.FailureReason));
    }

    [Fact]
    public void ReplayingTheSameGateSequenceProducesTheSameEventsAndCommitIds()
    {
        static (string Events, string Commits) RunOnce()
        {
            var world = NewWorld(mainJarCapacity: 2);
            world.Resource.AddJar(TestData.Jar("圆"));
            world.Resource.AddJar(TestData.Jar("圆"));
            var execution = Execution.Create(world, Demand(OrderType.A, ("圆", LiquidMark.Empty, 2)));
            world.Main.AddJar(TestData.Jar("方"));
            execution.Run();

            var events = string.Join(
                "|",
                execution.Events.Select(item => $"{item.Kind}:{item.StepStatus}:{item.Description}"));
            var commits = string.Join(
                "|",
                world.CommitEnvelopes.Select(item => $"{item.Kind}:{item.Identity.CommitId.Value}"));
            return (events, commits);
        }

        var first = RunOnce();
        var second = RunOnce();

        Assert.Equal(first.Events, second.Events);
        Assert.Equal(first.Commits, second.Commits);
    }
}

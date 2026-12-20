using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0016 H4 契约测试：宿主跨区命令与订单放闸共用同一批通道。
/// <para>
/// 这里只断言 H4 引入的结构性契约：命令立即返回登记号与位次、资源在后续 tick 才移动、
/// 宿主登记不缓存结果、既有领域事实仍由处理提交发布、公开契约版本已推进。
/// </para>
/// </summary>
public sealed class HostMovementChannelTests
{
    private static World NewWorld(int mainJarCapacity = 7) =>
        new(TestData.MainWorkbench(jarCapacity: mainJarCapacity, storedLiquidCount: 0), TestData.Secondary());

    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yang,
        StoredLiquidCount: 0);

    private static OrderDemand Demand(params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(OrderType.A, counts);
    }

    [Fact]
    public void HostJarTransferRegistersFirstAndMovesOnChannelProcessing()
    {
        var world = NewWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        var registered = world.TryTransferJar(world.Resource, world.Main, jar);

        Assert.True(registered.Accepted, registered.Message);
        Assert.NotNull(registered.MovementRegistrationId);
        Assert.Equal(0, registered.MovementChannelPosition);
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Empty(world.Main.Jars);
        Assert.Equal(TransitionKind.MovementRegistered, world.LastCommit!.Kind);
        Assert.Contains(world.LastCommit.Facts, fact => fact.Kind == "MovementRegistered");
        var channel = world.MovementChannelFor(MovementBoundary.ResourceToMain);
        Assert.Equal(1, channel.Count);
        Assert.False(world.TryPeekMovementResult(
            MovementBoundary.ResourceToMain, registered.MovementRegistrationId!.Value, out _));

        var processed = TestData.ProcessHostMovement(world, world.Resource, world.Main);

        Assert.NotNull(processed);
        Assert.Equal(MovementOrigin.HostCommand, processed!.Origin);
        Assert.Same(jar, Assert.Single(world.Main.Jars));
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "MovementProcessed");
        Assert.Contains(world.LastCommit.Facts, fact => fact is JarTransferredFact transferred && transferred.JarId == jar.Id);
        Assert.Equal(0, channel.ResultCount);
        Assert.False(world.TryPeekMovementResult(
            MovementBoundary.ResourceToMain, registered.MovementRegistrationId.Value, out _));
    }

    [Fact]
    public void HostRegistrationsOnOneBoundaryAreProcessedInRegistrationOrder()
    {
        var world = NewWorld();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("圆");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        var firstRegistration = world.TryTransferJar(world.Resource, world.Main, first);
        var secondRegistration = world.TryTransferJar(world.Resource, world.Main, second);
        Assert.Equal(0, firstRegistration.MovementChannelPosition);
        Assert.Equal(1, secondRegistration.MovementChannelPosition);
        Assert.Equal(2, world.MovementChannelFor(MovementBoundary.ResourceToMain).Count);

        Assert.Same(first, Assert.Single(TestData.ProcessHostMovement(world, world.Resource, world.Main)!.Moves).Jar);
        Assert.Same(first, Assert.Single(world.Main.Jars));
        Assert.Same(second, Assert.Single(world.Resource.Jars));

        Assert.Same(second, Assert.Single(TestData.ProcessHostMovement(world, world.Resource, world.Main)!.Moves).Jar);
        Assert.Equal(2, world.Main.Jars.Count);
        Assert.Empty(world.Resource.Jars);
    }

    [Fact]
    public void HostTransferUsesNonRouteBoundaryWithoutABackdoor()
    {
        var world = NewWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        // Resource→Secondary 不是订单路线边界，但仍然是一条世界移动能力位。
        Assert.True(world.TryResolveMovementBoundary(world.Resource, world.Secondary, out var boundary));
        Assert.Equal(MovementBoundary.ResourceToSecondary, boundary);
        var registered = world.TryTransferJar(world.Resource, world.Secondary, jar);
        Assert.True(registered.Accepted, registered.Message);
        Assert.Empty(world.Secondary.Jars);

        var processed = world.ProcessMovementChannelHead(boundary);
        Assert.NotNull(processed);
        Assert.Same(jar, Assert.Single(world.Secondary.Jars));
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "JarTransferred");
    }

    [Fact]
    public void HostLiquidTransferPublishesWholeMoveFactAndDoesNotCacheResult()
    {
        var world = NewWorld();
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));

        var registered = world.TryTransferLiquid(world.Resource, world.Main, LiquidMark.Yang);
        Assert.True(registered.Accepted, registered.Message);
        Assert.NotNull(registered.MovementRegistrationId);
        Assert.Equal(2, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.StoredLiquidCount);

        var processed = TestData.ProcessHostMovement(world, world.Resource, world.Main);
        Assert.NotNull(processed);
        Assert.Equal(1, processed!.LiquidMoved);
        Assert.Equal(1, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, world.Main.StoredLiquidCount);
        var fact = Assert.Single(world.LastCommit!.Facts, item => item is LiquidTransferredFact);
        Assert.Equal(1, ((LiquidTransferredFact)fact).Count);
        Assert.Equal(0, world.MovementChannelFor(MovementBoundary.ResourceToMain).ResultCount);
    }

    [Fact]
    public void HostTransferAtCapacityStillPublishesAnEventAndMovesNothing()
    {
        var world = NewWorld(mainJarCapacity: 1);
        var blocker = TestData.Jar("方");
        var jar = TestData.Jar("圆");
        world.Main.AddJar(blocker);
        world.Resource.AddJar(jar);

        var registered = world.TryTransferJar(world.Resource, world.Main, jar);
        Assert.True(registered.Accepted, registered.Message);

        var processed = TestData.ProcessHostMovement(world, world.Resource, world.Main);
        Assert.NotNull(processed);
        Assert.True(processed!.NothingMoved);
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Same(blocker, Assert.Single(world.Main.Jars));
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "MovementProcessed");
        Assert.DoesNotContain(world.LastCommit.Facts, fact => fact.Kind == "JarTransferred");
        Assert.False(world.IsCommitFaulted);
    }

    [Fact]
    public void GateAndHostRegistrationsShareOneBoundaryFifo()
    {
        var world = NewWorld();
        var gateJar = TestData.Jar("圆");
        var hostJar = TestData.Jar("方");
        world.Resource.AddJar(gateJar);
        world.Resource.AddJar(hostJar);

        var execution = Execution.Create(world, Demand(("圆", LiquidMark.Empty, 1)));
        Assert.False(execution.Step());
        Assert.True(execution.HasPendingGate);
        var boundary = execution.PendingGateBoundary!.Value;
        Assert.Equal(MovementBoundary.ResourceToMain, boundary);

        var registered = world.TryTransferJar(world.Resource, world.Main, hostJar);
        Assert.True(registered.Accepted, registered.Message);
        Assert.Equal(1, registered.MovementChannelPosition);
        Assert.Equal(2, world.MovementChannelFor(boundary).Count);

        // 队首是放闸登记：执行取回后继续；宿主登记仍在通道里等待下一轮。
        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.Same(gateJar, Assert.Single(world.Main.Jars));
        Assert.Equal(1, world.MovementChannelFor(boundary).Count);
        Assert.Same(hostJar, Assert.Single(world.Resource.Jars));

        var processed = world.ProcessMovementChannelHead(boundary);
        Assert.NotNull(processed);
        Assert.Equal(2, world.Main.Jars.Count);
        Assert.Empty(world.Resource.Jars);
    }

    [Fact]
    public void SessionReturnsRegistrationAndAdvancesVersionForChannelCommands()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        Assert.True(session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out var jarId).Accepted);

        var registered = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(Assert.Single(session.CaptureSnapshot().Workbenches).Id),
            jarId);
        Assert.True(registered.Accepted, registered.Message);
        Assert.NotNull(registered.MovementRegistrationId);
        Assert.Equal(0, registered.MovementChannelPosition);
        Assert.Equal(jarId, Assert.Single(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource).Jars).Id);
        var registrationCommit = Assert.Single(session.GetCommits(), record => record.Transition == "MovementRegistered");
        var observed = Assert.Single(registrationCommit.MovementRegistrations!);
        Assert.Equal(registered.MovementRegistrationId, observed.RegistrationId);
        Assert.Equal(0, observed.Position);
        Assert.Equal("ResourceToMain", observed.Boundary);
        Assert.Equal("HostCommand", observed.Origin);
        Assert.Equal(V3Liquid.Empty, observed.LiquidType);

        session.AdvanceTick();
        Assert.Equal(jarId, Assert.Single(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main).Jars).Id);
        var processedCommit = Assert.Single(session.GetCommits(), record => record.Transition == "MovementProcessed");
        Assert.Empty(processedCommit.MovementRegistrations!);
        Assert.Equal("1.0.0-preview.25", V3WorldSession.ApiVersion);
    }
}

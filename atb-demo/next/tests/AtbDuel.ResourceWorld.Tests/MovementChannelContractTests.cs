using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0016 H1/H2 契约测试：世界能力目录（H1）与区域间移动通道（H2）。
/// <para>
/// 这些测试只使用 Core 内部入口，不经过宿主会话层：H2 的通道骨架尚未被任何驱动者
/// （订单放闸 H3、宿主命令 H4）使用，因此这里直接登记并驱动通道处理。
/// </para>
/// </summary>
public sealed class MovementChannelContractTests
{
    private static int _logicalActionCounter;

    private static World NewWorld(int mainJarCapacity = 7, int mainLiquidCapacity = 7) =>
        new(
            new Workbench(
                mainJarCapacity,
                mainLiquidCapacity,
                new[] { TestData.Shape("圆"), TestData.Shape("方") },
                Array.Empty<ShapeId>(),
                new[] { LiquidMark.Yang },
                LiquidMark.Yang,
                0),
            TestData.Secondary());

    private static MovementRegistrationOutcome Register(
        World world,
        MovementBoundary boundary,
        IReadOnlyList<Jar> jars,
        MovementOrigin origin = MovementOrigin.HostCommand,
        int? executionId = null,
        int? gateIndex = null,
        LiquidMark liquidType = LiquidMark.Empty,
        int liquidCount = 0,
        int? declaredJarCapacity = null,
        int? declaredLiquidCapacity = null,
        IReadOnlySet<LiquidMark>? declaredAcceptedLiquids = null,
        string? logicalActionId = null)
    {
        var target = world.BoundaryTarget(boundary);
        return world.RegisterMovement(
            boundary,
            origin,
            executionId,
            gateIndex,
            logicalActionId ?? $"test:movement:{++_logicalActionCounter}",
            jars,
            liquidType,
            liquidCount,
            declaredJarCapacity ?? target.JarCapacity,
            declaredLiquidCapacity ?? target.LiquidCapacity,
            declaredAcceptedLiquids ?? target.AcceptedLiquids);
    }

    // ---------- H1：能力目录 ----------

    [Fact]
    public void CatalogCoversEveryTransitionKindAndEveryIntentKind()
    {
        var kinds = Enum.GetValues<TransitionKind>();
        Assert.Equal(kinds.Length, WorldCapabilityCatalog.All.Count);

        foreach (var kind in kinds)
        {
            Assert.True(WorldCapabilityCatalog.TryGet(kind, out var capability), $"能力目录缺少 {kind}。");
            Assert.NotNull(capability);
            Assert.Equal(kind, capability!.Transition);
            Assert.False(string.IsNullOrWhiteSpace(capability.CapabilityId));
            Assert.False(string.IsNullOrWhiteSpace(capability.Precondition));
            Assert.NotEmpty(capability.ExpectedFactKinds);

            var intent = capability.ToIntent();
            Assert.Equal(capability.IntentKind, intent.Kind);
            Assert.Equal(capability.ExpectedFactKinds, intent.ExpectedFactKinds);
        }

        // 目录与业务意图一一对应：既不允许转移没有意图，也不允许意图无人使用。
        var catalogIntents = WorldCapabilityCatalog.All.Select(capability => capability.IntentKind).ToHashSet();
        Assert.Equal(Enum.GetValues<BusinessIntentKind>().Length, catalogIntents.Count);
        foreach (var intentKind in Enum.GetValues<BusinessIntentKind>())
        {
            Assert.Contains(intentKind, catalogIntents);
        }
    }

    [Fact]
    public void CatalogDeclaresWhoDoesAndWhoArrangesEachCapability()
    {
        // 移动相关能力位必须声明占用区边界通道，且由调度器安排。
        foreach (var kind in new[]
                 {
                     TransitionKind.MovementRegistered,
                     TransitionKind.MovementProcessed,
                     TransitionKind.GateOpened,
                     TransitionKind.JarTransfer,
                     TransitionKind.LiquidTransfer,
                 })
        {
            var capability = WorldCapabilityCatalog.For(kind);
            Assert.Equal(MovementChannelRequirement.ZoneBoundary, capability.Channel);
        }

        Assert.Equal(CapabilityArranger.Scheduler, WorldCapabilityCatalog.For(TransitionKind.MovementProcessed).ArrangedBy);
        Assert.Equal(CapabilityOwner.World, WorldCapabilityCatalog.For(TransitionKind.MovementRegistered).Owner);
        Assert.Equal(CapabilityAtomicity.Partial, WorldCapabilityCatalog.For(TransitionKind.MovementProcessed).Atomicity);
        Assert.Equal(CapabilityAtomicity.Atomic, WorldCapabilityCatalog.For(TransitionKind.JarTransfer).Atomicity);
    }

    // ---------- H2：登记与顺序 ----------

    [Fact]
    public void RegistrationOnlyQueuesAndReturnsItsChannelPosition()
    {
        var world = NewWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        var outcome = Register(world, MovementBoundary.ResourceToMain, [jar]);

        Assert.True(outcome.Accepted);
        Assert.NotNull(outcome.Registration);
        Assert.Equal(0, outcome.Position);
        Assert.NotNull(outcome.CommitId);
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "MovementRegistered");

        // 登记本身不移动任何个体：移动只发生在通道处理队首时。
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Empty(world.Main.Jars);
        Assert.Equal(1, world.MovementChannelFor(MovementBoundary.ResourceToMain).Count);
    }

    [Fact]
    public void ChannelProcessesRegistrationsInRegistrationOrder()
    {
        var world = NewWorld();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        var firstOutcome = Register(world, MovementBoundary.ResourceToMain, [first]);
        var secondOutcome = Register(world, MovementBoundary.ResourceToMain, [second]);
        Assert.Equal(0, firstOutcome.Position);
        Assert.Equal(1, secondOutcome.Position);

        var channel = world.MovementChannelFor(MovementBoundary.ResourceToMain);

        var firstResult = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(firstResult);
        Assert.Equal(firstOutcome.Registration!.RegistrationId, firstResult!.RegistrationId);
        Assert.Equal(1, firstResult.MovedJarCount);
        Assert.Same(first, Assert.Single(world.Main.Jars));
        Assert.Equal(secondOutcome.Registration!.RegistrationId, channel.Head!.RegistrationId);

        var secondResult = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(secondResult);
        Assert.Equal(secondOutcome.Registration!.RegistrationId, secondResult!.RegistrationId);
        Assert.Equal(2, world.Main.Jars.Count);

        // 队列耗尽后处理返回 null，不产生任何提交。
        Assert.Null(world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain));
        Assert.Equal(0, channel.Count);
    }

    [Fact]
    public void DifferentBoundariesDoNotBlockEachOther()
    {
        var world = NewWorld();
        var toMain = TestData.Jar("圆");
        var toSecondary = TestData.Jar("长");
        world.Resource.AddJar(toMain);
        world.Main.AddJar(toSecondary);

        Register(world, MovementBoundary.ResourceToMain, [toMain]);
        Register(world, MovementBoundary.MainToSecondary, [toSecondary]);

        var mainResult = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(mainResult);
        Assert.Equal(1, mainResult!.MovedJarCount);

        // 另一条边界不受影响，仍持有自己的队首。
        Assert.Equal(1, world.MovementChannelFor(MovementBoundary.MainToSecondary).Count);
        var secondaryResult = world.ProcessMovementChannelHead(MovementBoundary.MainToSecondary);
        Assert.NotNull(secondaryResult);
        Assert.Equal(1, secondaryResult!.MovedJarCount);
        Assert.Same(toSecondary, Assert.Single(world.Secondary.Jars));
    }

    [Fact]
    public void HostAndGateRegistrationsShareTheSameChannelOrder()
    {
        var world = NewWorld();
        var gateJar = TestData.Jar("圆");
        var hostJar = TestData.Jar("方");
        world.Resource.AddJar(gateJar);
        world.Resource.AddJar(hostJar);

        var gate = Register(
            world,
            MovementBoundary.ResourceToMain,
            [gateJar],
            origin: MovementOrigin.ExecutionGate,
            executionId: 1,
            gateIndex: 0);
        var host = Register(world, MovementBoundary.ResourceToMain, [hostJar]);

        var firstResult = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(firstResult);
        Assert.Equal(gate.Registration!.RegistrationId, firstResult!.RegistrationId);
        Assert.Equal(MovementOrigin.ExecutionGate, firstResult.Origin);

        var secondResult = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(secondResult);
        Assert.Equal(host.Registration!.RegistrationId, secondResult!.RegistrationId);
        Assert.Equal(MovementOrigin.HostCommand, secondResult.Origin);
    }

    // ---------- H2：个体顺序与前置条件 ----------

    [Fact]
    public void IndividualsMoveInStableOrderRegardlessOfPayloadOrder()
    {
        var world = NewWorld();
        var circle = TestData.Jar("圆");
        var square = TestData.Jar("方");
        world.Resource.AddJar(circle);
        world.Resource.AddJar(square);

        // 载荷顺序与稳定顺序相反：稳定顺序按类型编号 → 液性 → 源区槽位序。
        Register(world, MovementBoundary.ResourceToMain, [square, circle]);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.Equal(2, result!.MovedJarCount);
        Assert.Equal(
            new[] { circle.Id, square.Id },
            result.Moves.Select(move => move.Jar.Id).ToArray());
    }

    [Fact]
    public void SameTypeIndividualsFollowSourceSlotOrder()
    {
        var world = NewWorld();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("圆");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        Register(world, MovementBoundary.ResourceToMain, [second, first]);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        // 排序键用处理开始时的源区槽位序；移动记录里的 SourceIndex 是该个体真正移动那一刻的位置，
        // 因此第一只移走后第二只在源区的位置已经是 0。
        Assert.Equal(
            new[] { first.Id, second.Id },
            result!.Moves.Select(move => move.Jar.Id).ToArray());
        Assert.Equal(new[] { 0, 1 }, result.Moves.Select(move => move.TargetIndex).ToArray());
    }

    [Fact]
    public void ReplayingTheSameRegistrationsProducesTheSameMoveOrder()
    {
        static IReadOnlyList<JarId> Run()
        {
            var world = NewWorld();
            var jars = new[]
            {
                new Jar(new JarType(TestData.Shape("方"), LiquidMark.Empty),
                    new JarId(Guid.Parse("11111111-1111-1111-1111-111111111111"))),
                new Jar(new JarType(TestData.Shape("圆"), LiquidMark.Empty),
                    new JarId(Guid.Parse("22222222-2222-2222-2222-222222222222"))),
                new Jar(new JarType(TestData.Shape("圆"), LiquidMark.Empty),
                    new JarId(Guid.Parse("33333333-3333-3333-3333-333333333333"))),
            };
            foreach (var jar in jars)
            {
                world.Resource.AddJar(jar);
            }

            Register(world, MovementBoundary.ResourceToMain, [jars[2], jars[0], jars[1]],
                logicalActionId: "replay:movement:1");
            var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
            Assert.NotNull(result);
            return result!.Moves.Select(move => move.Jar.Id).ToArray();
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void IndividualPreconditionFailuresHaveDistinctCodes()
    {
        var world = NewWorld(mainJarCapacity: 1);
        var movable = TestData.Jar("圆");
        var foreign = TestData.Jar("方");
        var missing = TestData.Jar("长");
        foreign.ExecutionId = 9;
        world.Resource.AddJar(movable);
        world.Resource.AddJar(foreign);

        Register(world, MovementBoundary.ResourceToMain, [movable, foreign, missing]);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.Equal(3, result!.RequestedJarCount);
        Assert.Equal(1, result.MovedJarCount);
        Assert.True(result.Partial);

        var byJar = result.Outcomes
            .Where(outcome => outcome.JarId is not null)
            .ToDictionary(outcome => outcome.JarId!.Value, outcome => outcome);

        Assert.Equal(MovementOutcomeCodes.Moved, byJar[movable.Id].Code);
        Assert.Equal(MovementOutcomeCodes.NotOwned, byJar[foreign.Id].Code);
        Assert.Equal(MovementOutcomeCodes.SourceMissing, byJar[missing.Id].Code);
    }

    [Fact]
    public void TargetCapacityFailureIsReportedPerIndividual()
    {
        // 目标区实际只能再放一只：声明容量给足，隔离出"目标区当前放不下"这一条前置条件。
        var world = NewWorld(mainJarCapacity: 1);
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        Register(world, MovementBoundary.ResourceToMain, [first, second], declaredJarCapacity: 7);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.Equal(1, result!.MovedJarCount);
        Assert.Equal(2, result.RequestedJarCount);
        Assert.True(result.Partial);
        Assert.Equal(StopReason.TargetJarCapacityReached.ToString(), result.StopReason);
        Assert.Contains(result.Outcomes, outcome => outcome.Code == MovementOutcomeCodes.TargetCannotAcceptJar);
        Assert.Equal(0, world.MovementChannelFor(MovementBoundary.ResourceToMain).Count);
        Assert.Same(second, Assert.Single(world.Resource.Jars));
    }

    [Fact]
    public void DeclaredBoundaryCapacityIsAHonouredPrecondition()
    {
        var world = NewWorld(mainJarCapacity: 7);
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        // 登记时声明的边界容量只允许放一只，即使目标区实际还有空位。
        Register(world, MovementBoundary.ResourceToMain, [first, second], declaredJarCapacity: 1);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.Equal(1, result!.MovedJarCount);
        Assert.Contains(result.Outcomes, outcome => outcome.Code == MovementOutcomeCodes.DeclaredJarCapacityReached);
        Assert.Single(world.Main.Jars);
    }

    [Fact]
    public void ZeroMovementStillConsumesTheRegistration()
    {
        // 目标槽位没有装配工作台：任何个体都移不动，事件仍然发生并如实记录。
        var world = new World(null, TestData.Secondary());
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        // 结果缓存只服务订单放闸；这里用放闸来源验证 Q1 的零移动语义。
        Register(
            world,
            MovementBoundary.ResourceToMain,
            [jar],
            origin: MovementOrigin.ExecutionGate,
            executionId: 1,
            gateIndex: 0);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.True(result!.NothingMoved);
        Assert.Equal(1, result.RequestedJarCount);
        Assert.Equal(0, result.MovedJarCount);
        Assert.True(result.Partial);
        Assert.Equal(0, world.MovementChannelFor(MovementBoundary.ResourceToMain).Count);
        Assert.Equal(1, world.MovementChannelFor(MovementBoundary.ResourceToMain).ResultCount);
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "MovementProcessed");
    }

    // ---------- H2：液体整批语义 ----------

    [Fact]
    public void LiquidBatchMovesWholeOrNotAtAll()
    {
        var world = NewWorld(mainLiquidCapacity: 1);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 5));

        // 目标区只能放一份：整批不移动，登记项仍然被消耗。
        Register(world, MovementBoundary.ResourceToMain, [], liquidType: LiquidMark.Yang, liquidCount: 2);

        var rejected = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(rejected);
        Assert.Equal(2, rejected!.LiquidRequested);
        Assert.Equal(0, rejected.LiquidMoved);
        Assert.Equal(StopReason.LiquidPreconditionFailed.ToString(), rejected.StopReason);
        Assert.Equal(5, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(0, world.Main.StoredLiquidCount);

        // 放得下时整批移动。
        Register(world, MovementBoundary.ResourceToMain, [], liquidType: LiquidMark.Yang, liquidCount: 1);
        var moved = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(moved);
        Assert.Equal(1, moved!.LiquidMoved);
        Assert.Equal(4, world.Resource.LiquidCount(LiquidMark.Yang));
        Assert.Equal(1, world.Main.StoredLiquidCount);
    }

    [Fact]
    public void ExecutionLiquidConsumesOwnedReservationFirst()
    {
        var world = NewWorld(mainLiquidCapacity: 7);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 3));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 1));

        Register(
            world,
            MovementBoundary.ResourceToMain,
            [],
            origin: MovementOrigin.ExecutionGate,
            executionId: 1,
            gateIndex: 0,
            liquidType: LiquidMark.Yang,
            liquidCount: 3);

        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);

        Assert.NotNull(result);
        Assert.Equal(3, result!.LiquidMoved);
        // 只有本执行自有的两份预留被消费，第三份走公共可用量。
        Assert.Equal(2, result.SourceReservedConsumed);
        Assert.Equal(0, world.Resource.ReservedLiquidCountFor(1, LiquidMark.Yang));
        Assert.Equal(3, world.Main.StoredLiquidCount);
    }

    // ---------- H2：结果取回、取消与调度 ----------

    [Fact]
    public void TakingAResultIsAnIndependentCommit()
    {
        var world = NewWorld();
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);

        Register(
            world,
            MovementBoundary.ResourceToMain,
            [jar],
            origin: MovementOrigin.ExecutionGate,
            executionId: 1,
            gateIndex: 0);
        var result = world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.NotNull(result);

        Assert.True(world.TryTakeMovementResult(
            MovementBoundary.ResourceToMain, result!.RegistrationId, out var taken));
        Assert.NotNull(taken);
        Assert.Equal(result.RegistrationId, taken!.RegistrationId);
        Assert.Contains(world.LastCommit!.Facts, fact => fact.Kind == "MovementResultConsumed");
        Assert.Equal(0, world.MovementChannelFor(MovementBoundary.ResourceToMain).ResultCount);

        // 结果只能被取走一次。
        Assert.False(world.TryTakeMovementResult(
            MovementBoundary.ResourceToMain, result.RegistrationId, out _));
    }

    [Fact]
    public void CancellingAnExecutionRemovesItsQueuedRegistrationsAndResults()
    {
        var world = NewWorld();
        var queued = TestData.Jar("圆");
        var processed = TestData.Jar("方");
        world.Resource.AddJar(queued);
        world.Resource.AddJar(processed);

        Register(
            world,
            MovementBoundary.ResourceToMain,
            [processed],
            origin: MovementOrigin.ExecutionGate,
            executionId: 4,
            gateIndex: 0);
        Register(
            world,
            MovementBoundary.ResourceToMain,
            [queued],
            origin: MovementOrigin.ExecutionGate,
            executionId: 4,
            gateIndex: 1);

        // 第一条已被处理但结果未取回，第二条仍在排队。
        world.ProcessMovementChannelHead(MovementBoundary.ResourceToMain);
        Assert.Equal(1, world.PendingMovementCountForExecution(4));
        Assert.Equal(1, world.MovementChannelFor(MovementBoundary.ResourceToMain).ResultCount);

        var removed = -1;
        var transition = world.RunTransition(TransitionKind.ExecutionAbort, 4, scope =>
        {
            removed = world.CancelMovementRegistrations(4, scope);
            return WorldCommandResult.Success();
        });

        Assert.True(transition.Accepted);
        Assert.Equal(2, removed);
        Assert.Equal(0, world.PendingMovementCountForExecution(4));
        Assert.Equal(0, world.MovementChannelFor(MovementBoundary.ResourceToMain).ResultCount);
    }

    [Fact]
    public void SchedulerProcessesAtMostOneRegistrationPerChannelPerTick()
    {
        var world = NewWorld();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);

        // 只有订单登记会缓存结果；这里用放闸来源验证"每 tick 每通道至多处理一项"。
        Register(
            world,
            MovementBoundary.ResourceToMain,
            [first],
            origin: MovementOrigin.ExecutionGate,
            executionId: 1,
            gateIndex: 0);
        Register(
            world,
            MovementBoundary.ResourceToMain,
            [second],
            origin: MovementOrigin.ExecutionGate,
            executionId: 2,
            gateIndex: 0);

        var scheduler = new WorldScheduler(world);
        var channel = world.MovementChannelFor(MovementBoundary.ResourceToMain);

        scheduler.Tick();
        Assert.Equal(1, channel.Count);
        Assert.Equal(1, channel.ResultCount);
        Assert.Same(first, Assert.Single(world.Main.Jars));

        scheduler.Tick();
        Assert.Equal(0, channel.Count);
        Assert.Equal(2, channel.ResultCount);
        Assert.Equal(2, world.Main.Jars.Count);
    }
}

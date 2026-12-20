using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 并发挤压的结果正确性：多个执行同时争用同一工作台槽位时，容量上界会让部分执行
/// 在放闸处被跳过（ActionSkipped）并进入 Failed。这是世界的正常物理响应，不是缺陷。
///
/// 但"失败不回滚"不等于"失败可以泄漏"：失败执行锁定的 Jar 与液体预留必须全部释放，
/// 世界不变式必须在终态后继续成立，且资源总量必须守恒（交付即销毁，其余仍在区内）。
/// </summary>
public sealed class ConcurrentSqueezeIntegrityTests
{
    private static (World World, WorldScheduler Scheduler, int InitialJars) BuildSqueezedWorld()
    {
        // 主工作台只放得下 2 只 Jar，却让 4 个执行同时争用，必然产生挤压。
        var main = new Workbench(
            jarCapacity: 2,
            liquidCapacity: 8,
            mainShapes: new[] { TestData.Shape("圆") },
            extraShapes: Array.Empty<ShapeId>(),
            acceptedLiquids: new[] { LiquidMark.Yin, LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yin,
            storedLiquidCount: 2);
        var secondary = TestData.Secondary();

        var world = new World(main, secondary);
        for (var i = 0; i < 5; i++)
            world.Resource.AddJar(TestData.Jar("圆"));

        return (world, new WorldScheduler(world), 5);
    }

    private static OrderDemand SingleCircle() => new(
        OrderType.A,
        new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1,
        });

    [Fact]
    public void SqueezedExecutionsLeaveTheWorldSelfConsistent()
    {
        var (world, scheduler, _) = BuildSqueezedWorld();

        var started = 0;
        for (var i = 0; i < 4; i++)
            if (scheduler.TryStart(SingleCircle(), out _))
                started++;

        Assert.Equal(4, started);
        scheduler.RunUntilIdle();

        // 终态后世界必须仍然自洽：无悬空锁、无残留预留、队列无孤儿项。
        var problems = WorldInvariants.Check(world, scheduler.Executions);
        Assert.Empty(problems);
    }

    [Fact]
    public void SqueezedExecutionsPreserveTotalResourceCount()
    {
        var (world, scheduler, initialJars) = BuildSqueezedWorld();

        for (var i = 0; i < 4; i++)
            scheduler.TryStart(SingleCircle(), out _);
        scheduler.RunUntilIdle();

        var delivered = scheduler.Executions
            .Where(e => e.State == ExecutionState.Delivered)
            .Sum(e => e.DeliveredJars);

        var inWorld = world.Resource.Jars.Count
                      + world.Main.Jars.Count
                      + world.Secondary.Jars.Count
                      + world.Order.Jars.Count;

        // 交付即销毁：世界内剩余 + 已交付 = 初始总量。不允许有 Jar 凭空消失或重复。
        Assert.Equal(initialJars, inWorld + delivered);
    }

    [Fact]
    public void FailedExecutionsHoldNoLocksOrReservations()
    {
        var (world, scheduler, _) = BuildSqueezedWorld();

        for (var i = 0; i < 4; i++)
            scheduler.TryStart(SingleCircle(), out _);
        scheduler.RunUntilIdle();

        var failed = scheduler.Executions
            .Where(e => e.State == ExecutionState.Failed)
            .ToList();

        // 挤压确实发生了（本配置下必然有执行失败），否则本测试失去意义。
        Assert.NotEmpty(failed);

        foreach (var execution in failed)
        {
            Assert.Empty(execution.LockedJars);
            Assert.Equal(0, world.Resource.ReservedLiquidCountFor(execution.ExecutionId!.Value));
            Assert.Equal(0, world.Main.ReservedLiquidCountFor(execution.ExecutionId!.Value));
            Assert.Equal(0, world.Secondary.ReservedLiquidCountFor(execution.ExecutionId!.Value));
        }

        // 没有任何 Jar 还挂着已失败执行的归属。
        var failedIds = failed.Select(e => e.ExecutionId!.Value).ToHashSet();
        foreach (var zone in new[] { world.Resource, world.Main, world.Secondary, world.Order })
            Assert.DoesNotContain(zone.Jars, jar => jar.ExecutionId is { } id && failedIds.Contains(id));
    }

    [Fact]
    public void TheSameOrdersAllDeliverWhenStartedOneAfterAnother()
    {
        // 对照组：同样的世界、同样的订单，错开启动则全部交付。
        // 这证明并发失败源于容量时序，而不是资源不足或求解器误判。
        var (world, scheduler, _) = BuildSqueezedWorld();

        for (var i = 0; i < 4; i++)
        {
            Assert.True(scheduler.TryStart(SingleCircle(), out _));
            scheduler.RunUntilIdle();
        }

        Assert.All(scheduler.Executions, e => Assert.Equal(ExecutionState.Delivered, e.State));
        Assert.Empty(WorldInvariants.Check(world, scheduler.Executions));
    }
}

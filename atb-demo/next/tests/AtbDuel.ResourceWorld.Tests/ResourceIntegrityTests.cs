using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 批次 E 的契约测试：资源唯一性与有界保留。
/// </summary>
public sealed class ResourceIntegrityTests
{
    // ---------- H-12：已卸载工作台的 jar 必须参与世界级唯一性检查 ----------

    [Fact]
    public void DetachedWorkbenchJarCannotBeAddedToAZone()
    {
        // 策略 B：卸载保留实例自带的 jar。这些 jar 不在任何 Zone.Jars 里，
        // 若不纳入唯一性检查，同一只 jar 可以同时属于已卸载工作台与一个区。
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Seal());

        var carried = TestData.Jar("圆");
        world.Main.AddJar(carried);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);
        Assert.Null(world.Main.Workbench);

        // 已卸载工作台仍持有它；加入任意区必须被拒。
        var result = world.TryAddJar(world.Resource, carried);

        Assert.False(result.Accepted);
        Assert.Equal(WorldCommandRejection.InvalidState, result.Rejection);
        Assert.DoesNotContain(carried, world.Resource.Jars);
    }

    [Fact]
    public void DetachedWorkbenchJarIdCannotBeReusedByAnotherJar()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.Seal());

        var carried = TestData.Jar("圆");
        world.Main.AddJar(carried);
        Assert.True(world.TryDetachWorkbench(world.Main).Accepted);

        // 另一只 jar 冒用同一 JarId：必须被身份检查拒绝。
        var impostor = new Jar(new JarType(TestData.Shape("方"), LiquidMark.Empty), carried.Id);
        var result = world.TryAddJar(world.Resource, impostor);

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.DuplicateIdentity, result.SlotCode);
    }

    // ---------- H-11：调度轨迹必须有界 ----------

    [Fact]
    public void SchedulerTraceStaysBoundedAcrossManyTicks()
    {
        // Trace 每 tick 每 execution 无条件追加一条；不设上限会单调增长。
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("方");
        world.Main.AddJar(jar);
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(
            new OrderDemand(OrderType.A,
                new Dictionary<JarType, int> { [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1 }),
            out _));

        for (var tick = 0; tick < 6000; tick++)
        {
            scheduler.Tick();
        }

        // 上限是 4096；6000 次 tick 至少产生 6000 条未裁剪记录。
        Assert.True(scheduler.Trace.Count <= 4096,
            $"调度轨迹增长到 {scheduler.Trace.Count} 条，超过上限。");
    }

    [Fact]
    public void SchedulerTraceKeepsTheMostRecentSteps()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("方");
        world.Main.AddJar(jar);
        var scheduler = new WorldScheduler(world);

        Assert.True(scheduler.TryStart(
            new OrderDemand(OrderType.A,
                new Dictionary<JarType, int> { [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1 }),
            out var execution));

        for (var tick = 0; tick < 6000; tick++)
        {
            scheduler.Tick();
        }

        // 裁剪丢弃最旧的记录，保留最新的——最近一步仍应是最后一个 tick 的记录。
        var last = scheduler.Trace[^1];
        Assert.Equal(execution!.ExecutionId ?? 0, last.ExecutionId);
    }
}

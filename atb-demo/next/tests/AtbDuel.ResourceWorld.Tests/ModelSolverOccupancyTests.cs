using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// H-18：数量求解器的容量剪枝必须与 <see cref="ModelFeasibilityPathEvaluator.Matches"/> 的最终判定同口径。
///
/// 最终判定用「区内现有全部 Jar（含被其它执行锁定的）+ 上游进入数」对比容量。
/// 剪枝若只数本订单自己规划的 Jar，就会把实际不可行的分支一路保留到完整候选，
/// 再由兜底判定丢弃——结果仍然正确，但搜索做了无用功。
/// </summary>
public sealed class ModelSolverOccupancyTests
{
    [Fact]
    public void CapacityPruningCountsJarsLockedByOtherExecutionsInTheWorkbenchZone()
    {
        // 主工作台两个槽位，其中一个被其它执行锁定；订单需要两只来自资源区的 Jar。
        // 现有 1 + 上游进入 2 = 3 > 2，最终判定必然拒绝。
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0));

        var locked = TestData.Jar("长", LiquidMark.Yin);
        locked.ExecutionId = 1;
        world.Main.AddJar(locked);

        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1,
            [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1,
        });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPathByQuantity(
            world, demand, rules, out var metrics);

        Assert.Null(selected);
        Assert.True(metrics.CapacityPruned > 0,
            $"锁定 Jar 占用的槽位必须进入容量剪枝；metrics={metrics}。");
        Assert.Equal(0, metrics.CompleteCandidates);
    }

    [Fact]
    public void CapacityPruningCountsUnusedJarsAlreadySittingInTheWorkbenchZone()
    {
        // 主工作台两个槽位都被本订单用不到的 Jar 占满；订单需要两只来自资源区的 Jar。
        // 现有 2 + 上游进入 2 = 4 > 2。锁定与否不影响结论：占槽就是占槽。
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0));

        // 阴液罐不是本工作台（存量液性为阳液）的合法改形/倒出来源，不会被选为来源。
        world.Main.AddJar(TestData.Jar("长", LiquidMark.Yin));
        world.Main.AddJar(TestData.Jar("长", LiquidMark.Yin));

        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1,
            [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1,
        });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPathByQuantity(
            world, demand, rules, out var metrics);

        Assert.Null(selected);
        Assert.True(metrics.CapacityPruned > 0,
            $"工作台区内已占用的槽位必须进入容量剪枝；metrics={metrics}。");
        Assert.Equal(0, metrics.CompleteCandidates);
    }

    [Fact]
    public void HelperSourcedFromTheWorkbenchZoneDoesNotConsumeAnExtraSlot()
    {
        // 主工作台已有 1 只阳液罐（占 1 槽），订单的倒入需要 1 份存量液，
        // 只能靠这只已在槽内的罐子倒出。来源等于本区的辅助 Jar 不新增占位：
        // 现有 1 + 上游进入 1 = 2 ≤ 2，可行。
        // 若把本区来源再计一次占位，辅助 Jar 会被误剪，订单变成无解。
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0));

        world.Main.AddJar(TestData.Jar("圆", LiquidMark.Yang));
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("方"), LiquidMark.Yang)] = 1,
        });

        var expected = OracleBest(world, demand);
        Assert.NotNull(expected);

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var quantity = ModelPlanner.FindBestMatchingPathByQuantity(world, demand, rules, out _);

        Assert.Equal(expected!.Signature, quantity?.Signature);
        Assert.Contains(quantity!.Jars, jar =>
            jar.IsHelper && jar.SourceZone == ModelState.Main);
    }

    [Fact]
    public void LockedJarsDoNotMakeTheSolverOverPruneAFeasibleOrder()
    {
        // 主工作台三个槽位，其中一个被其它执行锁定；订单需要两只来自资源区的 Jar。
        // 现有 1 + 上游进入 2 = 3 ≤ 3，可行。剪枝收紧后仍必须选出与完整枚举一致的最优路径。
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 2, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 3, liquidCapacity: 2, storedLiquidCount: 0));

        var locked = TestData.Jar("长", LiquidMark.Yin);
        locked.ExecutionId = 1;
        world.Main.AddJar(locked);

        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));

        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1,
            [new JarType(TestData.Shape("方"), LiquidMark.Empty)] = 1,
        });

        var expected = OracleBest(world, demand);
        Assert.NotNull(expected);

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var quantity = ModelPlanner.FindBestMatchingPathByQuantity(world, demand, rules, out _);

        Assert.Equal(expected!.Signature, quantity?.Signature);
    }

    private static ModelFeasibilityPath? OracleBest(World world, OrderDemand demand)
    {
        var oracle = ModelPlanner.Solve(world, demand, maxPaths: 100_000);
        Assert.True(oracle.IsComplete, "对照枚举被截断，不能当作 Oracle。");
        return oracle.Paths
            .Where(path => path.MatchesOrder(demand) && path.Matches(world))
            .OrderBy(path => path.PredictedCost(world))
            .ThenBy(path => path.Signature, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}

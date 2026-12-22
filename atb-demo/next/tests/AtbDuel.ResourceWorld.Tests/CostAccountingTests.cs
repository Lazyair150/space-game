using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;
using Monitor = AtbDuel.ResourceWorld.Core.Solving.Monitor;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// PROC-04（ADR-0008 V8）：预测代价与实际代价必须分成两套口径，
/// UI 才能分别标「预计」与「实际」，不得用 <see cref="V3OrderPreview.PlannerCost"/> 冒充已发生的消耗。
/// 本文件锁定三件事：预览只报预测且读它不改变事实；实际代价随执行推进而累积；
/// 读取实际代价不会回写或覆盖预测值。
/// </summary>
public sealed class CostAccountingTests
{
    private static readonly V3JarType RoundEmpty = new("圆", V3Liquid.Empty);

    private static V3WorkbenchDefinition MainBench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static V3ResourceAddress ResourceZone => V3ResourceAddress.InZone(V3Zone.Resource);

    private static V3WorldSession NewSessionWithTwoJars()
    {
        var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        for (var i = 0; i < 2; i++)
        {
            Assert.True(session.AddJar(ResourceZone, RoundEmpty, out _).Accepted);
        }

        return session;
    }

    private static V3ExecutionSnapshot SnapshotOf(V3WorldSession session, V3ExecutionHandle handle)
    {
        Assert.True(session.TryGetExecution(handle, out var snapshot));
        return snapshot!;
    }

    [Fact]
    public void PreviewReportsPredictedCostWithoutProducingActualCost()
    {
        using var session = NewSessionWithTwoJars();

        var preview = session.PreviewOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }));

        Assert.True(preview.Feasible);
        Assert.True(preview.PlannerCost > 0);
        // 预览只读：此刻世界里没有任何执行，也就没有任何"实际代价"。
        Assert.Empty(session.CaptureSnapshot().Executions);
    }

    [Fact]
    public void ActualCostIsCarriedSeparatelyFromPredictedCost()
    {
        using var session = NewSessionWithTwoJars();

        var preview = session.PreviewOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }));
        Assert.True(preview.Feasible);

        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }),
            out var handle).Accepted);
        var started = SnapshotOf(session, handle);
        session.RunUntilIdle(32);
        var finished = SnapshotOf(session, handle);

        // 实际代价是执行事实的累计，起点为零、随推进增长，且必须由快照显式给出。
        Assert.Equal(0, started.ActualCost);
        Assert.True(finished.ActualCost > 0);
        Assert.Equal(V3ExecutionState.Delivered, finished.State);
    }

    [Fact]
    public void ReadingActualCostNeverOverwritesPredictedCost()
    {
        using var session = NewSessionWithTwoJars();
        var request = new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 });

        var previewBefore = session.PreviewOrder(request);

        Assert.True(session.StartOrder(request, out var handle).Accepted);
        session.RunUntilIdle(32);
        var actual = SnapshotOf(session, handle).ActualCost;

        var previewAfter = session.PreviewOrder(request);

        // 同一请求的预测口径稳定：实际代价发生过后，预测值不被实际值覆盖。
        Assert.Equal(previewBefore.PlannerCost, previewAfter.PlannerCost);
        // 两套口径各自独立可读；若恰好相等也必须来自各自的来源，而非互相赋值。
        Assert.True(actual > 0);
        Assert.True(previewAfter.PlannerCost > 0);
    }

    [Fact]
    public void MonitorReadoutExposesPredictedCostSeparateFromActualCost()
    {
        // 预计代价来自计划本身（预测口径）；实际代价来自执行事件（事实口径）。
        // 二者必须各自可读，界面才能分别标「预计 / 实际」（ADR-0008 V8）。
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        Assert.True(world.TryAddJar(world.Resource, TestData.Jar("圆")).Accepted);
        var order = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1 });

        var monitor = new Monitor(world, new[] { order });
        monitor.RunTick();
        var readout = monitor.Readout(order);

        Assert.True(readout.Feasible);
        Assert.True(readout.PredictedCost > 0);

        // 不可行时不得给出虚假的预计代价。
        var emptyWorld = new World(TestData.MainWorkbench(), TestData.Secondary());
        var starved = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1 });
        var starvedMonitor = new Monitor(emptyWorld, new[] { starved });
        starvedMonitor.RunTick();

        Assert.False(starvedMonitor.Readout(starved).Feasible);
        Assert.Equal(0, starvedMonitor.Readout(starved).PredictedCost);
    }

    [Fact]
    public void AbortedExecutionKeepsTheCostActuallySpentBeforeFailure()
    {
        using var session = NewSessionWithTwoJars();
        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }),
            out var handle).Accepted);

        // 推进到中途后终止：已发生的事件代价必须留在账上，不因终止被抹成零。
        session.AdvanceTicks(1);
        var mid = SnapshotOf(session, handle);
        session.AbortExecution(handle, "测试终止");
        var aborted = SnapshotOf(session, handle);

        Assert.Equal(V3ExecutionState.Aborted, aborted.State);
        Assert.True(aborted.EventCount >= mid.EventCount);
        Assert.True(aborted.ActualCost >= mid.ActualCost);
    }

    [Fact]
    public void StartOrderRejectsAnOrderOutsideTheOneToNineJarRule()
    {
        using var session = NewSessionWithTwoJars();
        var tooMany = session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 10 }),
            out _);
        Assert.False(tooMany.Accepted);
        Assert.Equal(V3ErrorCode.InvalidArgument, tooMany.ErrorCode);
        Assert.Empty(session.CaptureSnapshot().Executions);
    }
}

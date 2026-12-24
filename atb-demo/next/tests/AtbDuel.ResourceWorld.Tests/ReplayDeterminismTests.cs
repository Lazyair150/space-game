using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// PERSIST-001 重放恢复验收：V3 承诺"同一契约版本内，重放同一命令序列产生相同世界状态"。
/// 宿主存档/恢复的标准策略：种子 + 命令日志 + 推进计数 → 重建会话 → 重放 → 规则状态等价。
/// 等价语义：规则状态（资源、液性、推进计数、执行结果）一致；实例标识（WorldId/JarId/WorkbenchId/
/// ExecutionHandle）是会话内句柄，不参与重放等价比较；推进（AdvanceTicks/RunUntilIdle）只改变时间，
/// 不改变资源状态。
/// </summary>
public sealed class ReplayDeterminismTests
{
    private static V3WorkbenchDefinition MainWorkbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: ["方"],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static V3WorkbenchDefinition SecondaryWorkbench() => new(
        JarCapacity: 4,
        LiquidCapacity: 4,
        MainShapes: ["方"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    /// <summary>宿主的"命令日志"：一个确定性的会话构造与操作脚本（不含墙钟、随机数与并行）。</summary>
    private static void RunScript(V3WorldSession session)
    {
        var main = session.CreateWorkbench(MainWorkbench());
        Assert.True(session.AttachWorkbench(V3Zone.Main, main).Accepted);
        var secondary = session.CreateWorkbench(SecondaryWorkbench());
        Assert.True(session.AttachWorkbench(V3Zone.Secondary, secondary).Accepted);

        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out var firstRound).Accepted);
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out _).Accepted);
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("方", V3Liquid.Empty), out var square).Accepted);

        Assert.True(session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 2).Accepted);
        Assert.True(session.TransferLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3ResourceAddress.InWorkbench(main), V3Liquid.Yin).Accepted);

        Assert.True(session.TransferJar(V3ResourceAddress.InZone(V3Zone.Resource), V3ResourceAddress.InWorkbench(main), firstRound).Accepted);
        Assert.True(session.TransferJar(V3ResourceAddress.InZone(V3Zone.Resource), V3ResourceAddress.InWorkbench(secondary), square).Accepted);

        var started = session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out _);
        Assert.True(started.Accepted);

        session.RunUntilIdle(32);
        session.AdvanceTicks(2);
    }

    [Fact]
    public void ReplayOfSameCommandSequenceProducesEquivalentRuleState()
    {
        var first = RunOnce();
        var second = RunOnce();

        Assert.Equal(first.RuleState.SchedulerTick, second.RuleState.SchedulerTick);
        AssertSameRuleState(first.RuleState, second.RuleState);
    }

    [Fact]
    public void ReplayAcrossSessionRebuildMatchesOriginalRun()
    {
        // "原局"：完整脚本跑一次；"重建+重放"：在新会话按同一脚本重放，再多推进 3 拍。
        var original = RunOnce();
        var rebuilt = RunOnce();
        rebuilt.Session.AdvanceTicks(3);
        var after = Normalize(rebuilt.Session.CaptureSnapshot());

        Assert.Equal(original.RuleState.SchedulerTick + 3, after.SchedulerTick);
        AssertSameRuleState(original.RuleState, after);
    }

    [Fact]
    public void AdvancingTimeDoesNotChangeRuleResources()
    {
        var run = RunOnce();
        var before = run.RuleState;

        run.Session.AdvanceTicks(5);
        var after = Normalize(run.Session.CaptureSnapshot());

        Assert.Equal(before.SchedulerTick + 5, after.SchedulerTick);
        AssertSameRuleState(before, after);
    }

    private static (V3WorldSession Session, NormalizedState RuleState) RunOnce()
    {
        var session = V3WorldSession.Create();
        RunScript(session);
        return (session, Normalize(session.CaptureSnapshot()));
    }

    /// <summary>把快照归一化为可比较的规则状态：剔除所有实例标识，保留结构与数值。</summary>
    private static NormalizedState Normalize(V3WorldSnapshot snapshot)
    {
        var zones = snapshot.Zones
            .Select(zone => new ZoneState(
                zone.Zone,
                zone.StoredLiquidType,
                zone.StoredLiquidCount,
                zone.Jars.Select(jar => jar.Type).ToArray(),
                zone.WorkbenchId is null))
            .ToArray();

        var benches = snapshot.Workbenches
            .OrderBy(b => b.InstalledAt)
            .Select(b => (b.JarCapacity, b.LiquidCapacity, b.StoredLiquidType, b.StoredLiquidCount, b.QueueCount))
            .ToArray();

        var executions = snapshot.Executions
            .OrderBy(e => e.State)
            .Select(e => (e.State, e.DeliveredJars, e.TotalJars))
            .ToArray();

        return new NormalizedState(
            snapshot.SchedulerTick,
            snapshot.Version,
            snapshot.IsSealed,
            snapshot.IsFaulted,
            zones,
            benches,
            executions);
    }

    /// <summary>显式逐字段比较：record 的合成相等对数组字段做引用比较，不能用于整体断言。</summary>
    private static void AssertSameRuleState(NormalizedState expected, NormalizedState actual)
    {
        Assert.Equal(expected.Version, actual.Version);
        Assert.Equal(expected.IsSealed, actual.IsSealed);
        Assert.Equal(expected.IsFaulted, actual.IsFaulted);

        Assert.Equal(expected.Zones.Length, actual.Zones.Length);
        for (var i = 0; i < expected.Zones.Length; i++)
        {
            var e = expected.Zones[i];
            var a = actual.Zones[i];
            Assert.Equal(e.Zone, a.Zone);
            Assert.Equal(e.LiquidType, a.LiquidType);
            Assert.Equal(e.LiquidCount, a.LiquidCount);
            Assert.Equal(e.Jars, a.Jars);
            Assert.Equal(e.IsEmptySlot, a.IsEmptySlot);
        }

        Assert.Equal(expected.Workbenches.Length, actual.Workbenches.Length);
        for (var i = 0; i < expected.Workbenches.Length; i++)
        {
            Assert.Equal(expected.Workbenches[i], actual.Workbenches[i]);
        }

        Assert.Equal(expected.Executions.Length, actual.Executions.Length);
        for (var i = 0; i < expected.Executions.Length; i++)
        {
            Assert.Equal(expected.Executions[i], actual.Executions[i]);
        }
    }

    private sealed record NormalizedState(
        int SchedulerTick,
        int Version,
        bool IsSealed,
        bool IsFaulted,
        ZoneState[] Zones,
        (int, int, V3Liquid, int, int)[] Workbenches,
        (V3ExecutionState, int, int)[] Executions);

    private sealed record ZoneState(
        V3Zone Zone,
        V3Liquid LiquidType,
        int LiquidCount,
        V3JarType[] Jars,
        bool IsEmptySlot);
}

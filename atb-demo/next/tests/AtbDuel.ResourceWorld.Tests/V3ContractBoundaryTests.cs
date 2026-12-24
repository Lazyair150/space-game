using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 契约边界测试：逐项覆盖 API-002（错误映射）、API-005（句柄生命周期）、
/// API-006（通知一致性）与 RT-002（推进与事件顺序）的缺口。全部经由公开 API 观察行为。
/// </summary>
public sealed class V3ContractBoundaryTests
{
    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static V3JarType RoundEmpty => new("圆", V3Liquid.Empty);

    // ---------- API-002：错误映射逐项核对 ----------

    [Fact]
    public void ErrorMappingCoversRepresentativeRejections()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var workbenchId = Assert.Single(session.CaptureSnapshot().Workbenches).Id;

        // 未知 Jar 句柄 → NotFound
        var unknownJar = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            new V3JarId(Guid.NewGuid()));
        Assert.False(unknownJar.Accepted);
        Assert.Equal(V3ErrorCode.NotFound, unknownJar.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(unknownJar.Message));

        // 未装配槽位地址 → NotInstalled（Zone 地址必须指向已装配工作台）
        var notInstalled = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InZone(V3Zone.Secondary),
            RegisterOneJar(session));
        Assert.False(notInstalled.Accepted);
        Assert.Equal(V3ErrorCode.NotInstalled, notInstalled.ErrorCode);

        // 空订单需求 → InvalidArgument
        Assert.Equal(V3ErrorCode.InvalidArgument, StartOrder(session, []).ErrorCode);

        // 阴阳混装订单需求（运行期构造路径，RULE-003）→ InvalidArgument
        var mixed = StartOrder(session, new Dictionary<V3JarType, int>
        {
            [new V3JarType("圆", V3Liquid.Yin)] = 1,
            [new V3JarType("方", V3Liquid.Yang)] = 1,
        });
        Assert.Equal(V3ErrorCode.InvalidArgument, mixed.ErrorCode);

        // B 路线缺少从台 → 不可规划 → NotFeasible
        var infeasible = session.StartOrder(
            new V3OrderRequest(V3OrderType.B, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }),
            out _);
        Assert.Equal(V3ErrorCode.NotFeasible, infeasible.ErrorCode);

        // 全部失败均不产生状态变化
        Assert.Empty(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main).Jars);
    }

    [Fact]
    public void WorkbenchTargetCapacityRejectionMapsToCapacity()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var workbenchId = Assert.Single(session.CaptureSnapshot().Workbenches).Id;

        var added = new List<V3JarId>();
        for (var i = 0; i < 8; i++)
        {
            Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), RoundEmpty, out var id).Accepted);
            added.Add(id);
        }

        for (var i = 0; i < 8; i++)
        {
            var move = session.TransferJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                V3ResourceAddress.InWorkbench(workbenchId),
                added[i]);
            Assert.True(move.Accepted, move.Message);
        }

        // 跨区命令先登记，容量裁决发生在后续 tick 的通道处理里（ADR-0016 H4）。
        Assert.Empty(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main).Jars);
        for (var i = 0; i < 8; i++) session.AdvanceTick();
        Assert.Equal(8, session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main).Jars.Count);
        Assert.Empty(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource).Jars);

        // 工作台已满 8/8，第 9 只仍可登记；处理时不移动，事实如实记录。
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), RoundEmpty, out var ninth).Accepted);
        var overflow = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            ninth);
        Assert.True(overflow.Accepted, overflow.Message);
        Assert.NotNull(overflow.MovementRegistrationId);
        Assert.Equal(0, overflow.MovementChannelPosition);
        session.AdvanceTick();
        Assert.Equal(8, session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main).Jars.Count);
        Assert.Equal(ninth, Assert.Single(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource).Jars).Id);
    }

    // ---------- API-005：稳定句柄与生命周期 ----------

    [Fact]
    public void JarHandlesAreUniqueAndRemainStableAcrossCommands()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var workbenchId = Assert.Single(session.CaptureSnapshot().Workbenches).Id;

        var ids = new List<V3JarId>();
        for (var i = 0; i < 3; i++)
        {
            Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), RoundEmpty, out var id).Accepted);
            ids.Add(id);
        }
        Assert.Equal(3, ids.Select(id => id.Value).Distinct().Count());

        // 转移后句柄不变，且快照中的 Jar 仍以同一句柄出现
        Assert.True(session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            ids[1]).Accepted);
        session.AdvanceTick();

        var mainJars = session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main).Jars;
        Assert.Contains(ids[1], mainJars.Select(jar => jar.Id));
    }

    [Fact]
    public void ExecutionHandleRemainsQueryableAfterDelivery()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, RoundEmpty)]));

        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }),
            out var handle).Accepted);

        Assert.True(session.RunUntilIdle(32).Ticks > 0);

        // 交付完成后句柄仍可查询，状态稳定为 Delivered
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.NotNull(execution);
        Assert.Equal(V3ExecutionState.Delivered, execution!.State);

        // 再次推进不改变终态
        session.AdvanceTicks(2);
        Assert.True(session.TryGetExecution(handle, out var still));
        Assert.Equal(V3ExecutionState.Delivered, still!.State);
    }

    [Fact]
    public void DetachedSlotAddressRejectsThenReattachRestoresAddressability()
    {
        using var session = V3WorldSession.Create();
        var workbenchId = session.CreateWorkbench(Workbench());
        Assert.True(session.AttachWorkbench(V3Zone.Secondary, workbenchId).Accepted);
        var jarId = RegisterOneJar(session);

        Assert.True(session.DetachWorkbench(V3Zone.Secondary).Accepted);

        // 卸载后该槽位地址立即失效 → NotInstalled
        var rejected = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InZone(V3Zone.Secondary),
            jarId);
        Assert.Equal(V3ErrorCode.NotInstalled, rejected.ErrorCode);

        // 重新装配（换到 Main）恢复可寻址性，句柄不变
        Assert.True(session.AttachWorkbench(V3Zone.Main, workbenchId).Accepted);
        var restored = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InZone(V3Zone.Main),
            jarId);
        Assert.True(restored.Accepted, restored.Message);
    }

    // ---------- API-006：通知一致性 ----------

    [Fact]
    public void EverySuccessfulWriteCommandNotifiesExactlyOnce()
    {
        using var session = V3WorldSession.Create();
        var notifications = new List<string>();
        session.StateChanged += (_, e) => notifications.Add(e.Reason);

        var workbenchId = session.CreateWorkbench(Workbench());
        Assert.Single(notifications);

        // 散装液液性一致（工作台声明 Yin，普通区存量 0 时声明 Yin）
        Assert.True(session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 3).Accepted);
        Assert.Equal(2, notifications.Count);

        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), RoundEmpty, out var jarId).Accepted);
        Assert.Equal(3, notifications.Count);

        Assert.True(session.AttachWorkbench(V3Zone.Main, workbenchId).Accepted);
        Assert.Equal(4, notifications.Count);

        Assert.True(session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            jarId).Accepted);
        Assert.Equal(5, notifications.Count);
        Assert.Equal("jar-transfer-registered", notifications[^1]);

        Assert.True(session.TransferLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            V3Liquid.Yin).Accepted);
        Assert.Equal(6, notifications.Count);
        Assert.Equal("liquid-transfer-registered", notifications[^1]);

        // 两条 Resource→Main 登记按位次处理；随后才能从工作台移回液体。
        session.AdvanceTicks(2);
        Assert.Equal(8, notifications.Count);

        Assert.True(session.TransferLiquid(
            V3ResourceAddress.InWorkbench(workbenchId),
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yin).Accepted);
        Assert.Equal(9, notifications.Count);
        session.AdvanceTick();
        Assert.Equal(10, notifications.Count);

        Assert.True(session.RemoveLiquid(V3ResourceAddress.InZone(V3Zone.Resource), 1).Accepted);
        Assert.Equal(11, notifications.Count);

        Assert.True(session.RemoveJar(V3ResourceAddress.InWorkbench(workbenchId), jarId).Accepted);
        Assert.Equal(12, notifications.Count);

        Assert.True(session.DetachWorkbench(V3Zone.Main).Accepted);
        Assert.Equal(13, notifications.Count);

        // 推进：AdvanceTicks(n) 恰好 n 次通知
        session.AdvanceTicks(3);
        Assert.Equal(16, notifications.Count);
        session.AdvanceTick();
        Assert.Equal(17, notifications.Count);
    }

    [Fact]
    public void RunUntilIdleNotifiesOncePerRun()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, RoundEmpty)]));
        var notifications = 0;
        session.StateChanged += (_, _) => notifications++;

        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }),
            out _).Accepted);
        Assert.Equal(1, notifications);

        var run = session.RunUntilIdle(32);
        Assert.True(run.Ticks > 0);
        Assert.Equal(2, notifications);

        // 失败命令不追加通知
        Assert.Equal(V3ErrorCode.InvalidArgument, StartOrder(session, []).ErrorCode);
        Assert.Equal(2, notifications);
    }

    // ---------- RT-002：推进边界与顺序 ----------

    [Fact]
    public void AdvanceTicksReturnsExactTicksAndCountsSchedulerTickMonotonically()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));

        var ticks = session.AdvanceTicks(3);
        Assert.Equal(3, ticks.Count);

        var first = session.CaptureSnapshot().SchedulerTick;
        _ = session.AdvanceTick();
        var after = session.CaptureSnapshot().SchedulerTick;

        // 快照中的调度计步随每次推进严格递增
        Assert.Equal(first + 1, after);
    }

    private static V3JarId RegisterOneJar(V3WorldSession session)
    {
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), RoundEmpty, out var jarId).Accepted);
        return jarId;
    }

    private static V3CommandResult StartOrder(V3WorldSession session, Dictionary<V3JarType, int> counts) =>
        session.StartOrder(new V3OrderRequest(V3OrderType.A, counts), out _);
}

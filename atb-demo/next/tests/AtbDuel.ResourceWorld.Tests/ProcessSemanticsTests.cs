using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 批次 D 的契约测试：过程世界的语义缺口。
/// </summary>
public sealed class ProcessSemanticsTests
{
    // ---------- H-02：被拒绝的队列项不得永久阻塞队首 ----------

    [Fact]
    public void RejectedHeadIsDroppedWhenItsResultIsTaken()
    {
        // 队首被拒绝时保留（既有测试 FailedHeadReportsAndStaysUntilCanceled 断言这一点）。
        // 但执行取走这个 rejected 结果后，条目不再有人认领——取走即执行对取消范围的决定。
        var bench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 7;
        bench.AddJar(jar);

        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), jar);

        // 让队首被拒绝：jar 改属另一执行。
        jar.ExecutionId = 8;
        var rejected = queue.TryExecuteHead();
        Assert.False(rejected.Executed);
        Assert.Equal(1, queue.Count);

        // 执行取走结果：残留条目必须随之消失，否则它会永久占据队首。
        Assert.True(queue.TryTakeResult(7, jar, out var taken));
        Assert.False(taken!.Executed);
        Assert.Empty(queue.Entries);
        Assert.Equal(0, queue.PendingResultCount);
    }

    [Fact]
    public void DroppingRejectedHeadUnblocksTheNextExecution()
    {
        var bench = TestData.MainWorkbench();
        var blocker = TestData.Jar("圆");
        var next = TestData.Jar("方");
        blocker.ExecutionId = 7;
        next.ExecutionId = 9;
        bench.AddJar(blocker);
        bench.AddJar(next);

        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), blocker);
        queue.Enqueue(9, WorkbenchOperation.Fill(), next);

        // 队首被拒绝。
        blocker.ExecutionId = 8;
        Assert.False(queue.TryExecuteHead().Executed);
        Assert.Equal(2, queue.Count);

        // 队首执行取走自己的 rejected 结果。
        Assert.True(queue.TryTakeResult(7, blocker, out _));

        // 队列恢复服务：下一个执行的队首可以正常执行。
        Assert.Single(queue.Entries);
        Assert.Equal(9, queue.Head!.ExecutionId);
        Assert.True(queue.TryExecuteHead().Executed);
    }

    [Fact]
    public void AppliedResultDoesNotRemoveOtherEntriesOfSameExecution()
    {
        // 取走"已执行"的结果不应顺手删掉同执行的后续队列项。
        var bench = TestData.MainWorkbench();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方");
        first.ExecutionId = 7;
        second.ExecutionId = 7;
        bench.AddJar(first);
        bench.AddJar(second);

        var queue = bench.OperationQueue;
        queue.Enqueue(7, WorkbenchOperation.Fill(), first);
        queue.Enqueue(7, WorkbenchOperation.Fill(), second);

        Assert.True(queue.TryExecuteHead().Executed);
        Assert.Single(queue.Entries);

        Assert.True(queue.TryTakeResult(7, first, out var taken));
        Assert.True(taken!.Executed);
        Assert.Single(queue.Entries);
        Assert.Same(second, queue.Entries[0].Jar);
    }

    // ---------- H-01：闸门预留决策不得对同一状态重复求值 ----------

    [Fact]
    public void GateReportsOnlyTheReservationItActuallyConsumed()
    {
        // 源区自有预留 k < 请求搬 n，且公共可用量补足差额：
        // 只有前 k 份消费自有预留，SourceReservedConsumed 必须是 k 而不是 n。
        var world = new World(
            TestData.MainWorkbench(storedLiquidCount: 0),
            TestData.Secondary());

        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);

        // 资源区存 2 份液：执行预留 1 份后，仍有 1 份公共可用。
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 1));

        var execution = Execution.Create(world, new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Yang)] = 1 }));

        execution.Run();

        // A 路线有两段闸门；取真正搬液的那一段。
        var gate = Assert.Single(execution.Events,
            item => item.Kind == ExecutionEventKind.GateOpened && item.Liquid is { Moved: > 0 });
        Assert.Equal(1, gate.Liquid!.Moved);

        // 后置条件必须成立：修正前 SourceReservedConsumed 被高估，这里会误报 ObservedMismatch。
        Assert.NotEqual("ObservedMismatch", gate.StepStatus);
    }

    [Fact]
    public void GateReservationsFollowPostconditionHoldsWhenOwnReservationIsPartial()
    {
        // 直接在物理层验证"逐份消费"的语义：自有预留 1、请求 2。
        var source = new Zone("源", liquidCapacity: 4);
        var target = new Zone("目标", liquidCapacity: 4);
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(source.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 5));

        var owned = source.ReservedLiquidCountFor(5, LiquidMark.Yang);
        Assert.Equal(1, owned);

        // 逐份判定：前 owned 份消费自有预留，其余走公共可用量。
        var decisions = Enumerable.Range(0, 2).Select(index => index < owned).ToArray();
        Assert.Equal(new[] { true, false }, decisions);

        // 真实消费后源区预留归零、公共液被用掉 1 份——数值正确。
        for (var index = 0; index < 2; index++)
        {
            Assert.True(source.ApplyTransferReservedLiquidTo(target, LiquidMark.Yang, 5, decisions[index]));
        }

        Assert.Equal(0, source.ReservedLiquidCountFor(5, LiquidMark.Yang));
        Assert.Equal(0, source.AvailableLiquidCount);
        Assert.Equal(2, target.StoredLiquidCount);
    }
}

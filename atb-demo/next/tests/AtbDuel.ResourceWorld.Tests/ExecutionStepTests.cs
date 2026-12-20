using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ExecutionStepTests
{
    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var item in items)
        {
            counts[new JarType(TestData.Shape(item.Shape), item.Liquid)] = item.Count;
        }

        return new OrderDemand(type, counts);
    }

    private static World UserExampleWorld()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));
        return world;
    }

    private static OrderDemand UserExampleDemand() =>
        Demand(OrderType.B, ("长", LiquidMark.Empty, 1), ("三角", LiquidMark.Empty, 1));

    /// <summary>
    /// 单执行便利：让工作台执行一个队首操作。真实调度器由 M11 提供，
    /// 这里只是按模块职责模拟“工作台执行自己的队列”。
    /// </summary>
    private static bool PumpOne(World world)
    {
        foreach (var zone in new[] { world.Main, world.Secondary })
        {
            var queue = zone.Workbench?.OperationQueue;
            if (queue is null || queue.Count == 0)
            {
                continue;
            }

            queue.TryExecuteHead();
            return true;
        }

        return false;
    }

    [Fact]
    public void StepAdvancesExactlyOneEvent()
    {
        var world = UserExampleWorld();
        var execution = Execution.Create(world, UserExampleDemand());

        Assert.Equal(ExecutionState.Locked, execution.State);
        Assert.Single(execution.Events);

        var waitingSteps = 0;
        while (execution.State != ExecutionState.Delivered)
        {
            var before = execution.Events.Count;
            // 放闸跨两步：登记 → 世界处理 → 取回结果（ADR-0016 H3）。
            var advanced = TestData.StepThroughGate(world, execution);

            if (advanced)
            {
                Assert.Equal(before + 1, execution.Events.Count);
                continue;
            }

            if (execution.State == ExecutionState.WaitingBench)
            {
                waitingSteps++;
                Assert.True(PumpOne(world));
                continue;
            }

            break;
        }

        Assert.Equal(ExecutionState.Delivered, execution.State);
        Assert.Equal(2, execution.DeliveredJars);
        Assert.True(waitingSteps >= 1);
        var gateEvents = execution.Events.Where(e => e.Kind == ExecutionEventKind.GateOpened).ToArray();
        Assert.NotEmpty(gateEvents);
        Assert.All(gateEvents, gateEvent =>
        {
            Assert.Equal("Succeeded", gateEvent.StepStatus);
            Assert.False(gateEvent.CanRetry);
            Assert.NotEmpty(gateEvent.StepChecks!);
            Assert.All(gateEvent.StepChecks!, check => Assert.True(check.Passed, check.FailureReason));
        });
        var waitingEvent = Assert.Single(execution.Events, e => e.Kind == ExecutionEventKind.OperationWaiting);
        Assert.Equal("Waiting", waitingEvent.StepStatus);
        Assert.True(waitingEvent.CanRetry);
        Assert.Contains(waitingEvent.StepChecks!, check => check.Code == "WorkbenchResultReady" && !check.Passed);
        var operationEvent = Assert.Single(execution.Events, e => e.Kind == ExecutionEventKind.OperationApplied);
        Assert.Equal("Succeeded", operationEvent.StepStatus);
        Assert.False(operationEvent.CanRetry);
        Assert.All(operationEvent.StepChecks!, check => Assert.True(check.Passed, check.FailureReason));
        Assert.Equal(waitingEvent.ActionIndex, operationEvent.ActionIndex);
        var deliveredEvent = Assert.Single(execution.Events, e => e.Kind == ExecutionEventKind.Delivered);
        Assert.Equal("Succeeded", deliveredEvent.StepStatus);
        Assert.All(deliveredEvent.StepChecks!, check => Assert.True(check.Passed, check.FailureReason));
        Assert.Empty(world.Main.Workbench!.OperationQueue.Entries);
        Assert.Empty(world.Secondary.Workbench!.OperationQueue.Entries);
    }

    [Fact]
    public void GateNotificationSeesCommittedStateAndCannotSplitTheBatch()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var first = TestData.Jar("方");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);
        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 2));
        var execution = Execution.Create(world, demand);

        var originalChanged = world.Resource.Changed;
        var observedSourceCount = -1;
        world.Resource.Changed = () =>
        {
            observedSourceCount = world.Resource.Jars.Count;
            originalChanged?.Invoke();

            // 通知发生在整次闸门转移提交之后：即使观察者还能拿到内部区对象，
            // 也只能看到已经移动完成的源区，无法把一次闸门拆成两个可见状态。
            if (world.Resource.Jars.Contains(second))
            {
                world.Resource.RemoveJar(second, execution.ExecutionId);
            }
        };

        Assert.True(TestData.StepThroughGate(world, execution));
        Assert.Equal(0, observedSourceCount);
        Assert.Equal(2, world.Main.Jars.Count);
        var gate = Assert.Single(execution.Events, e => e.Kind == ExecutionEventKind.GateOpened);
        Assert.Equal(2, gate.JarTransfer!.Requested);
        Assert.Equal(2, gate.JarTransfer.Moved);
        Assert.Equal(0, gate.JarTransfer.Remaining);
        Assert.Equal(2, gate.JarCount);
        Assert.Equal(10, gate.SchemaVersion);
    }

    [Fact]
    public void UnexpectedWorkbenchResultIsRecordedAndOrderVerdictIsDeferredToDelivery()
    {
        var world = UserExampleWorld();
        var execution = Execution.Create(world, UserExampleDemand());

        while (execution.State != ExecutionState.WaitingBench)
        {
            if (!TestData.StepThroughGate(world, execution))
                break;
        }

        Assert.Equal(ExecutionState.WaitingBench, execution.State);
        var completedStepsBeforeWait = execution.StepCount;
        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.WaitingBench, execution.State);
        Assert.Equal(completedStepsBeforeWait, execution.StepCount);

        var queued = world.Main.Workbench!.OperationQueue.Head
                     ?? world.Secondary.Workbench!.OperationQueue.Head;
        Assert.NotNull(queued);
        Assert.True(PumpOne(world));

        // 工作台提交后、执行器取回结果前，外部改变 Jar 当前类型。
        queued!.Jar.Type = TestData.Jar("圆").Type;

        Assert.True(execution.Step());
        Assert.Equal(ExecutionState.Ready, execution.State);
        Assert.Equal(completedStepsBeforeWait + 1, execution.StepCount);
        Assert.DoesNotContain(execution.Events, item => item.Kind == ExecutionEventKind.Failed);

        var applied = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.OperationApplied);
        Assert.Equal("ObservedMismatch", applied.StepStatus);
        Assert.Contains(applied.StepChecks!, check => check.Code == "JarCurrentType" && !check.Passed);

        Assert.Equal(ExecutionState.Failed, execution.Run());
        var failed = Assert.Single(execution.Events, item => item.Kind == ExecutionEventKind.Failed);
        Assert.StartsWith("最终验收未通过", failed.Description, StringComparison.Ordinal);
        Assert.Contains(failed.StepChecks!, check => check.Code == "DeliveryJarCount" && !check.Passed);
    }

    [Fact]
    public void RunEqualsSteppingToCompletion()
    {
        var steppedWorld = UserExampleWorld();
        var stepped = Execution.Create(steppedWorld, UserExampleDemand());
        var ran = Execution.Create(UserExampleWorld(), UserExampleDemand());

        while (stepped.State != ExecutionState.Delivered)
        {
            if (TestData.StepThroughGate(steppedWorld, stepped))
            {
                continue;
            }

            if (stepped.State == ExecutionState.WaitingBench && PumpOne(steppedWorld))
            {
                continue;
            }

            break;
        }

        Assert.Equal(ExecutionState.Delivered, ran.Run());
        Assert.Equal(ran.State, stepped.State);
        Assert.Equal(ran.DeliveredJars, stepped.DeliveredJars);
        Assert.Equal(ran.Events.Select(e => e.Kind), stepped.Events.Select(e => e.Kind));
    }

    [Fact]
    public void StepAfterTerminalReturnsFalse()
    {
        var execution = Execution.Create(UserExampleWorld(), UserExampleDemand());
        Assert.Equal(ExecutionState.Delivered, execution.Run());

        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Delivered, execution.State);
        Assert.Equal(ExecutionState.Delivered, execution.Abort("已经结束。"));
    }
}

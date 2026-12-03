using System.Linq;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using Xunit;

namespace JarSystem.V3.Tests;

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
            var advanced = execution.Step();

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
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.GateOpened);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.OperationApplied);
        Assert.Contains(execution.Events, e => e.Kind == ExecutionEventKind.Delivered);
        Assert.Empty(world.Main.Workbench!.OperationQueue.Entries);
        Assert.Empty(world.Secondary.Workbench!.OperationQueue.Entries);
    }

    [Fact]
    public void PartialGateEventRecordsRequestedMovedAndRemainingJarCounts()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var first = TestData.Jar("方");
        var second = TestData.Jar("方");
        world.Resource.AddJar(first);
        world.Resource.AddJar(second);
        var demand = Demand(OrderType.A, ("方", LiquidMark.Empty, 2));
        var execution = Execution.Create(world, demand);

        var originalChanged = world.Resource.Changed;
        var injected = false;
        world.Resource.Changed = () =>
        {
            originalChanged?.Invoke();
            if (injected || !world.Resource.Jars.Contains(second)) return;
            injected = true;
            world.Resource.RemoveJar(second, execution.ExecutionId);
        };

        Assert.False(execution.Step());
        Assert.Equal(ExecutionState.Aborted, execution.State);
        var partial = Assert.Single(execution.Events, e =>
            e.Kind == ExecutionEventKind.GateOpened && e.JarTransfer is { Remaining: > 0 });
        Assert.Equal(2, partial.JarTransfer!.Requested);
        Assert.Equal(1, partial.JarTransfer.Moved);
        Assert.Equal(1, partial.JarTransfer.Remaining);
        Assert.Single(partial.JarMoves!);
        Assert.Equal(1, partial.JarCount);
        Assert.Equal(2, partial.SchemaVersion);
    }

    [Fact]
    public void RunEqualsSteppingToCompletion()
    {
        var steppedWorld = UserExampleWorld();
        var stepped = Execution.Create(steppedWorld, UserExampleDemand());
        var ran = Execution.Create(UserExampleWorld(), UserExampleDemand());

        while (stepped.State != ExecutionState.Delivered)
        {
            if (stepped.Step())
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

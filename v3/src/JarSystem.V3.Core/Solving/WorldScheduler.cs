using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

public sealed record SchedulerStep(
    int ExecutionId,
    ExecutionState Before,
    ExecutionState After,
    bool Advanced,
    int EventCount,
    string? Description);

public sealed record SchedulerTick(int Events, int Waiting, int Pumped, bool Blocked);

public sealed record SchedulerRun(int Ticks, int Events, bool Blocked);

/// <summary>
/// 多执行实例的协调者过程：按固定顺序给每个活跃执行一次
/// <see cref="Execution.Step"/>，并记录状态变化。工作台排队、等待、
/// 失败与取消都由执行实例/工作台队列自己完成，调度器不做业务判断。
/// 它是运行时协调者，不是世界实体；见 09-求解器与执行器。
/// </summary>
public sealed class WorldScheduler
{
    private readonly World _world;
    private readonly List<Execution> _executions = new();
    private readonly ReadOnlyCollection<Execution> _executionsView;
    private readonly List<SchedulerStep> _trace = new();
    private readonly ReadOnlyCollection<SchedulerStep> _traceView;

    public WorldScheduler(World world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _executionsView = _executions.AsReadOnly();
        _traceView = _trace.AsReadOnly();
    }

    public IReadOnlyList<Execution> Executions => _executionsView;
    public IReadOnlyList<SchedulerStep> Trace => _traceView;
    public int ActiveCount => _executions.Count(e => !IsTerminal(e.State));

    public bool TryStart(OrderDemand order, out Execution? execution)
    {
        ArgumentNullException.ThrowIfNull(order);

        try
        {
            execution = Execution.Create(_world, order);
        }
        catch (InvalidOperationException)
        {
            execution = null;
            return false;
        }

        _executions.Add(execution);
        return true;
    }

    /// <summary>
    /// 一轮：每个活跃执行实例各走一步。返回本轮真正发生的事件数、
    /// 正在等待工作台的实例数，以及是否卡住（有活跃实例但没有任何事件）。
    /// </summary>
    public SchedulerTick Tick()
    {
        var events = 0;
        var waiting = 0;

        // 每个工作台先获得一次执行机会；FIFO 由工作台队列自己保证。
        // 调度器不判断操作是否允许，只把队首交给工作台模块。
        var pumped = 0;
        foreach (var zone in new[] { _world.Main, _world.Secondary })
        {
            var queue = zone.Workbench?.OperationQueue;
            if (queue is null || queue.Count == 0)
            {
                continue;
            }

            queue.TryExecuteHead();
            pumped++;
        }

        foreach (var execution in _executions.ToArray())
        {
            if (IsTerminal(execution.State))
            {
                continue;
            }

            var before = execution.State;
            var count = execution.Events.Count;
            var advanced = execution.Step();
            var after = execution.State;
            var emitted = execution.Events.Count - count;

            if (emitted > 0)
            {
                events += emitted;
            }
            else if (after == ExecutionState.WaitingBench)
            {
                waiting++;
            }

            _trace.Add(new SchedulerStep(
                execution.ExecutionId ?? 0,
                before,
                after,
                advanced && emitted > 0,
                execution.Events.Count,
                execution.Events.Count > count ? execution.Events[^1].Description : null));
        }

        var stillActive = _executions.Any(e => !IsTerminal(e.State));
        var queued = (_world.Main.Workbench?.OperationQueue.Count ?? 0)
            + (_world.Secondary.Workbench?.OperationQueue.Count ?? 0);
        var blocked = stillActive && events == 0 && pumped == 0 && queued == 0;
        return new SchedulerTick(events, waiting, pumped, blocked);
    }

    public SchedulerRun RunUntilIdle(int maxTicks = 10_000)
    {
        var ticks = 0;
        var events = 0;

        while (ActiveCount > 0)
        {
            ticks++;
            if (ticks > maxTicks)
            {
                throw new InvalidOperationException($"调度超过 {maxTicks} 轮仍未结束。");
            }

            var tick = Tick();
            events += tick.Events;
            if (tick.Blocked)
            {
                return new SchedulerRun(ticks, events, true);
            }
        }

        return new SchedulerRun(ticks, events, false);
    }

    private static bool IsTerminal(ExecutionState state) =>
        state is ExecutionState.Delivered or ExecutionState.Aborted;
}

using System.Collections.ObjectModel;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

internal sealed record SchedulerStep(
    int ExecutionId,
    ExecutionState Before,
    ExecutionState After,
    bool Advanced,
    int EventCount,
    string? Description);

internal sealed record SchedulerTick(int Events, int Waiting, int Pumped, bool Blocked)
{
    /// <summary>本轮没有推进时的可诊断阻塞原因；Pumped 仍表示尝试泵队首次数。</summary>
    public IReadOnlyList<string> BlockReasons { get; init; } = Array.Empty<string>();
}

internal sealed record SchedulerRun(int Ticks, int Events, bool Blocked);

/// <summary>
/// 多执行实例的协调者过程：按固定顺序给每个活跃执行一次
/// <see cref="Execution.Step"/>，并记录状态变化。工作台排队、等待、
/// 失败与取消都由执行实例/工作台队列自己完成，调度器不做业务判断。
/// 它是运行时协调者，不是世界实体。
/// </summary>
internal sealed class WorldScheduler
{
    /// <summary>
    /// 调度轨迹的保留上限。Trace 是纯诊断记录，每 tick 每 execution 无条件追加一条，
    /// 增长速率与 tick 数 × 执行数 成正比且与是否推进无关；不设上限会单调增长。
    /// 同类集合在本代码库中都是有界的（提交信封 256、观察者错误 16、供给记录 512）。
    /// </summary>
    private const int MaxTraceSteps = 4096;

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

    /// <summary>启动监视器读出中选中的那条规则路径，执行前仍会复核其有效性。</summary>
    public bool TryStart(
        OrderDemand order,
        ModelFeasibilityPath selectedPath,
        out Execution? execution)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(selectedPath);

        try
        {
            execution = Execution.CreateFromPath(_world, order, selectedPath);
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
    /// 从调度器中移除一个执行实例。用于宿主显式取消订单：
    /// 执行必须先自行终止并释放资源，调用方负责传入已终止的实例。
    /// 调度器只维护自己的执行集合，不替宿主决定谁能终止。
    /// </summary>
    public bool RemoveExecution(Execution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        return _executions.Remove(execution);
    }

    /// <summary>
    /// 一轮：每个活跃执行实例各走一步。返回本轮真正发生的事件数、
    /// 正在等待工作台的实例数，以及是否卡住（有活跃实例但本轮没有任何可观察进展）。
    /// </summary>
    public SchedulerTick Tick()
    {
        var events = 0;
        var waiting = 0;
        var progressed = false;

        // 区域间移动通道：每条边界每轮至多处理队首一条登记项，按边界声明顺序。
        // 通道不阻塞：登记项被处理后即消耗，无论移动了多少个体（ADR-0016 A4 / Q1）；
        // 世界没有处理成功时队首保持不变，留给后续 tick。
        foreach (var channel in _world.MovementChannels)
        {
            if (channel.Count == 0)
            {
                continue;
            }

            if (_world.ProcessMovementChannelHead(channel.Boundary) is not null)
            {
                progressed = true;
            }
        }

        // 每个已装配工作台先获得一次执行机会；FIFO 由工作台队列自己保证。
        // 调度器按 Workbench 身份遍历，不依赖固定槽位或 Zone 引用。
        var pumped = 0;
        foreach (var workbench in _world.InstalledWorkbenches)
        {
            var queue = workbench.OperationQueue;
            if (queue.Count == 0)
            {
                continue;
            }

            var beforeCount = queue.Count;
            var queueExecutionId = queue.Head?.ExecutionId;
            WorkbenchHeadResult? result = null;
            var transition = _world.RunTransition(
                TransitionKind.QueueExecute,
                executionId: queueExecutionId,
                scope =>
                {
                    // 调度器泵队首此前不登记业务意图，因此这条路径产出的 QueueResultProduced
                    // 不受事实契约校验覆盖（缺口 A）。现在按能力目录登记。
                    scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.QueueExecute).ToIntent());
                    result = queue.TryExecuteHead(scope);
                    return WorldCommandResult.Success();
                });

            pumped++;
            if (!transition.Accepted || result is null)
            {
                continue;
            }

            if (result.Executed || queue.Count != beforeCount)
            {
                progressed = true;
            }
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
                progressed = true;
            }
            if (after != before || advanced)
            {
                progressed = true;
            }
            if (after == ExecutionState.WaitingBench)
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

            // 有界保留：丢弃最旧的记录。裁剪是确定性的，不影响重放一致性。
            if (_trace.Count > MaxTraceSteps)
            {
                _trace.RemoveRange(0, _trace.Count - MaxTraceSteps);
            }
        }

        var stillActive = _executions.Any(e => !IsTerminal(e.State));
        var queued = _world.InstalledWorkbenches.Sum(workbench => workbench.OperationQueue.Count);
        var blocked = stillActive && !progressed;
        var blockReasons = blocked ? DescribeBlockedExecutions() : Array.Empty<string>();
        return new SchedulerTick(events, waiting, pumped, blocked)
        {
            BlockReasons = Array.AsReadOnly(blockReasons.ToArray()),
        };
    }

    private IReadOnlyList<string> DescribeBlockedExecutions()
    {
        var reasons = new List<string>();
        foreach (var execution in _executions.Where(e => !IsTerminal(e.State)))
        {
            var id = execution.ExecutionId ?? 0;
            if (execution.State == ExecutionState.Gate)
            {
                if (!execution.HasPendingGate || execution.PendingGateBoundary is not { } boundary)
                {
                    reasons.Add($"执行 #{id} 处于 Gate 状态，但没有待取回的放闸登记。");
                    continue;
                }

                var channel = _world.MovementChannelFor(boundary);
                if (channel.Head is { } gateHead && gateHead.RegistrationId == execution.PendingGateRegistrationId)
                {
                    reasons.Add($"执行 #{id} 的放闸登记已是边界 {boundary} 的队首，但本轮没有被世界处理。");
                    continue;
                }

                reasons.Add($"执行 #{id} 等待边界 {boundary} 的移动通道；当前队首不属于它的登记。");
                continue;
            }

            if (execution.State == ExecutionState.WaitingBench)
            {
                var zone = execution.PendingWorkbenchZone;
                var queue = zone?.Workbench?.OperationQueue;
                if (queue is null)
                {
                    reasons.Add($"执行 #{id} 等待工作台，但目标区或工作台不存在。");
                    continue;
                }

                if (queue.HasPendingResultForExecution(id))
                {
                    reasons.Add($"执行 #{id} 的工作台结果已产生，但本轮未被消费。");
                    continue;
                }

                if (queue.Head is { } head)
                {
                    if (!_executions.Any(candidate => candidate.ExecutionId == head.ExecutionId &&
                        !IsTerminal(candidate.State)))
                    {
                        reasons.Add($"执行 #{id} 的队列项缺失；当前队首引用的执行 #{head.ExecutionId} 不在当前活跃执行集合中。");
                    }
                    else
                    {
                        reasons.Add($"执行 #{id} 等待 FIFO 队列；当前队首属于执行 #{head.ExecutionId}。");
                    }
                    continue;
                }

                reasons.Add($"执行 #{id} 处于 WaitingBench，但队列中没有它的待处理项或结果。");
                continue;
            }

            reasons.Add($"执行 #{id} 处于 {execution.State}，本轮未产生状态变化；需检查其当前阶段前置条件。");
        }

        return reasons;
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
        state is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed or ExecutionState.Faulted;
}

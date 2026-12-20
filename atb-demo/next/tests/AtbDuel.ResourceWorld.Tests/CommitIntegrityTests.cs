using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 批次 C 的契约测试：提交完整性。
/// 判据是"状态与提交账本不得分叉"与"拒绝的转移不得留下幽灵锁"。
/// </summary>
public sealed class CommitIntegrityTests
{
    // ---------- H-10：提交后阶段异常必须进入 CommitFaulted ----------

    private sealed class ThrowingZoneChangedProbe
    {
        public bool Armed { get; set; }
    }

    [Fact]
    public void PostCommitStageFailurePutsWorldIntoFaultState()
    {
        // Publish 阶段的 zone.NotifyChanged 由 World 自己 Wire，正常路径不会抛。
        // 这里用 Zone.Changed 的可替换性验证：一旦它抛，状态已改但账本未落，
        // 世界必须进入故障态，而不是继续接受普通写命令。
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var zone = world.Resource;
        var original = zone.Changed;
        var probe = new ThrowingZoneChangedProbe();
        try
        {
            zone.Changed = () =>
            {
                original?.Invoke();
                if (probe.Armed) throw new InvalidOperationException("注入 Publish 阶段异常。");
            };
            probe.Armed = true;

            var result = world.TryAddJar(zone, TestData.Jar("圆"));

            Assert.False(result.Accepted);
            Assert.Equal(WorldCommandRejection.CommitFaulted, result.Rejection);
            Assert.True(world.IsCommitFaulted);
        }
        finally
        {
            zone.Changed = original;
        }

        // 世界已故障：后续普通写命令被拒绝（RunTransition 的 _commitFaulted 分支返回 InvalidState）。
        var after = world.TryAddJar(world.Main, TestData.Jar("方"));
        Assert.False(after.Accepted);
        Assert.Equal(WorldCommandRejection.InvalidState, after.Rejection);
    }

    [Fact]
    public void PostCommitFaultStillAppendsAFaultRecord()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var zone = world.Resource;
        var original = zone.Changed;
        try
        {
            zone.Changed = () =>
            {
                original?.Invoke();
                throw new InvalidOperationException("注入 Publish 阶段异常。");
            };

            world.TryAddJar(zone, TestData.Jar("圆"));

            var fault = Assert.Single(world.CommitFaults);
            Assert.Equal(CommitPhase.Publish, fault.Phase);
        }
        finally
        {
            zone.Changed = original;
        }
    }

    // ---------- H-09：ExecutionStampOp 必须登记 scope，不得留下幽灵锁 ----------

    [Fact]
    public void LockFailureLeavesNoUnrecordedJarStamp()
    {
        // 让锁定转移在已写 jar.ExecutionId 之后失败：候选已选好 jar 与预留计划，
        // 随后把工作台的可用液抽走，让 Lock 的 LiquidReserveOp 失败。
        //
        // 修正前：ExecutionStampOp 直接写字段而不登记 scope，RunTransition 的异常过滤器
        // （scope.ChangedZones.Count > 0）不匹配 → 异常逃出 → jar 被写上执行编号却
        // 没有任何区版本变化、没有事实、没有故障记录——即"幽灵锁"。
        //
        // 修正后：写入立即登记 scope，异常被过滤器捕获，世界进入故障态并留下故障记录。
        // jar 的 ExecutionId 残留属于"失败不回滚、故障冻结"，与 Faulted 执行的锁同性质。
        var main = new Workbench(
            4, 4,
            new[] { TestData.Shape("长") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            storedLiquidCount: 1);
        var world = new World(main, TestData.Secondary());
        var jar = TestData.Jar("长");
        world.Main.AddJar(jar);

        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1 });

        var candidate = Execution.PrepareForStart(world, demand);
        Assert.Equal(ExecutionState.Created, candidate.State);

        // 抽走工作台液体，让预留步骤失败。
        Assert.Equal(1, world.Main.Workbench!.RemoveLiquid(1));

        Assert.Throws<InvalidOperationException>(() => InvokeLock(candidate));

        // 关键：这次失败必须被世界记录下来，而不是静默逃出。
        Assert.True(world.IsCommitFaulted);
        var fault = Assert.Single(world.CommitFaults);
        Assert.Equal(TransitionKind.ExecutionLock, fault.Kind);
        Assert.Equal(CommitPhase.ResourceMutation, fault.Phase);
        // 写入 jar.ExecutionId 的区必须出现在故障记录的变更集里——修正前它是空的。
        Assert.Contains(world.Main.Name, fault.ChangedZones);
    }

    private static void InvokeLock(Execution execution)
    {
        var method = typeof(Execution).GetMethod(
            "Lock",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        try
        {
            method.Invoke(execution, null);
        }
        catch (System.Reflection.TargetInvocationException exception) when (exception.InnerException is not null)
        {
            throw exception.InnerException;
        }
    }

    // ---------- H-14：FactDraft.Kind 与 ICommitFact.Kind 必须同一套字符串 ----------

    [Fact]
    public void FactDraftKindMatchesCommitFactKind()
    {
        var facts = new ICommitFact[]
        {
            new ExecutionBoundFact(1, 1),
            new ExecutionDeliveredFact(1, 1),
            new AttemptSucceededFact(1),
            new OrderFulfilledFact(1),
            new GateOpenedFact(1, 0, 0, 0, false, "None"),
        };

        foreach (var fact in facts)
        {
            var draft = new FactDraft(fact.Kind, fact);
            Assert.Equal(fact.Kind, draft.Kind);
            // 草稿种类不得带 "Fact" 后缀——那是类型名，不是事实种类。
            Assert.DoesNotContain("Fact", draft.Kind, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LockRegistersFactDraftWithTheFactKind()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));

        var execution = Execution.Create(world, new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1 }));

        var commit = world.LastCommit;
        Assert.NotNull(commit);
        Assert.Contains(commit!.Facts, fact => fact.Kind == "ExecutionBound");
    }

    // ---------- H-08：会产出领域事实的转移必须登记意图 ----------

    [Fact]
    public void EveryFactProducingTransitionDeclaresItsIntent()
    {
        // 契约由转移体自己登记（scope.Ledger.Register），不由 World 按 kind 强制——
        // 合成转移体可以只验证参与者/版本语义而不声明业务意图。
        // 这张表回答"每种会产出事实的转移应当声明什么"，供转移体实现与测试共用。
        var declared = new Dictionary<TransitionKind, string>
        {
            [TransitionKind.ExecutionLock] = "ExecutionBound",
            [TransitionKind.GateOpened] = "GateOpened",
            [TransitionKind.ExecutionDeliver] = "ExecutionDelivered",
            [TransitionKind.ExecutionAbort] = "QueueCancelled",
            [TransitionKind.QueueEnqueue] = "QueueEnqueued",
            [TransitionKind.QueueExecute] = "QueueResultProduced",
            [TransitionKind.QueueResultConsume] = "QueueResultConsumed",
            [TransitionKind.WorkbenchOperation] = "WorkbenchOperationApplied",
            [TransitionKind.AttachWorkbench] = "WorkbenchAttached",
            [TransitionKind.DetachWorkbench] = "WorkbenchDetached",
        };

        // 每个声明的事实种类都必须真实存在，否则契约校验永远失败。
        var samples = new ICommitFact[]
        {
            new ExecutionBoundFact(1, 1),
            new ExecutionDeliveredFact(1, 1),
            new AttemptSucceededFact(1),
            new OrderFulfilledFact(1),
            new GateOpenedFact(1, 0, 0, 0, false, "None"),
            new QueueEnqueuedFact(1, 0, default, WorkbenchOperation.Fill()),
            new QueueResultProducedFact(1, default, WorkbenchOperation.Fill(), true, null, null, null, 0),
            new QueueResultConsumedFact(1, default, WorkbenchOperation.Fill()),
            new QueueCancelledFact(1, Array.Empty<QueueCancellation>()),
            new WorkbenchOperationAppliedFact(
                1, default, default, WorkbenchOperation.Fill(),
                default, default, 0),
            new WorkbenchAttachedFact(default, "Main", 0, 1, 1),
            new WorkbenchDetachedFact(default, "Main", 0),
        };
        var factKinds = samples.Select(fact => fact.Kind).ToHashSet(StringComparer.Ordinal);

        foreach (var (kind, factKind) in declared)
        {
            Assert.True(factKinds.Contains(factKind),
                $"转移 {kind} 声明的事实种类 {factKind} 在 Core 中不存在。");
        }
    }

    [Fact]
    public void AbortAlwaysPublishesQueueCancelledFact()
    {
        // QueueCancelledFact 由 ExecutionAbort 承载；此前只在有队列项被取消时产出，
        // "取消过"与"没取消过"在提交账本上不可区分，事实契约无法核对。
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));

        var execution = Execution.Create(world, new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Empty)] = 1 }));
        var id = execution.ExecutionId!.Value;

        execution.Abort("测试中止。");

        var fact = Assert.Single(world.LastCommit!.Facts, item => item is QueueCancelledFact);
        Assert.Equal(id, ((QueueCancelledFact)fact).ExecutionId);
    }
}

using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 批次 A 的契约测试：公开读数与内部实现解耦。
/// 每条对应 codeworld/hazards 中的一条隐患，测试先于实现写入。
/// </summary>
public sealed class ReadoutContractTests
{
    private static V3WorkbenchDefinition MainBench(int storedLiquidCount = 0) => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: ["方"],
        AcceptedLiquids: [V3Liquid.Yin],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: storedLiquidCount);

    // ---------- H-05：提交快照的工作台预留/可用量不得硬编码 ----------

    [Fact]
    public void CommitSnapshotWorkbenchReservationMatchesLiveSnapshot()
    {
        // 工作台自带存量液，订单的 Fill 动作会在工作台自身建立液体预留。
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: MainBench(storedLiquidCount: 3),
            InitialJars: [new V3InitialJar(V3Zone.Main, new V3JarType("圆", V3Liquid.Empty))]));

        var started = session.StartOrder(
            new V3OrderRequest(V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Yin)] = 1 }),
            out _);
        Assert.True(started.Accepted, started.Message);

        var live = Assert.Single(session.CaptureSnapshot().Workbenches);
        Assert.True(live.ReservedLiquidCount > 0, "前置：实时快照应能看到已建立的液体预留。");

        var commit = session.GetCommits()[^1];
        Assert.NotNull(commit.Workbenches);
        var fromCommit = Assert.Single(commit.Workbenches!);

        Assert.Equal(live.Id, fromCommit.Id);
        Assert.Equal(live.StoredLiquidCount, fromCommit.StoredLiquidCount);
        Assert.Equal(live.ReservedLiquidCount, fromCommit.ReservedLiquidCount);
        Assert.Equal(live.AvailableLiquidCount, fromCommit.AvailableLiquidCount);
    }

    // ---------- H-06：BeforeType/AfterType 不得来自 JarType.ToString() ----------

    [Fact]
    public void QueueResultTypeFieldsAreExplicitlyMappedNotToString()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: MainBench(storedLiquidCount: 1),
            InitialJars: [new V3InitialJar(V3Zone.Main, new V3JarType("圆", V3Liquid.Empty))]));

        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Yin)] = 1 }),
            out var handle).Accepted);
        session.RunUntilIdle();

        var produced = session.GetExecutionEvents(handle)
            .Select(item => item.QueueResultProduced)
            .Where(item => item is not null)
            .ToList();
        Assert.NotEmpty(produced);

        foreach (var item in produced)
        {
            // 契约字段必须由显式映射产出：形状取 ShapeCatalog 名称，不是 Core 的 TypeId 数字。
            // Core 的 JarType.ToString() 是 "{TypeId}/{Liquid}"，其中 TypeId 是内部编号；
            // 显式映射则给出 "{形状名}/{液性}"。两者在形状名不是数字时必然不同。
            Assert.Equal("圆/Empty", item!.BeforeType);
            Assert.Equal("圆/Yin", item.AfterType);
        }
    }

    // ---------- H-17：跨枚举映射必须显式且穷尽 ----------

    [Fact]
    public void ExecutionStateProjectionCoversEveryCoreState()
    {
        // 两侧枚举成员必须一一对应；显式映射让"新增成员未同步"变成编译期错误。
        var coreNames = Enum.GetNames<ExecutionState>();
        var contractNames = Enum.GetNames<V3ExecutionState>();
        Assert.Equal(coreNames.OrderBy(name => name, StringComparer.Ordinal),
                     contractNames.OrderBy(name => name, StringComparer.Ordinal));
    }

    // ---------- H-03：WorldInvariants 的终态判定必须包含 Faulted ----------

    private sealed class ThrowingWorkbenchApplyParticipant : ICommitParticipant
    {
        public IReadOnlyCollection<string> FactKinds { get; } = ["WorkbenchOperationApplied"];

        public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) =>
            WorldCommandResult.Success();

        public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts)
        {
            if (facts.Any(fact => fact is WorkbenchOperationAppliedFact))
                throw new InvalidOperationException("注入工作台 Apply 提交参与者故障。");
        }
    }

    [Fact]
    public void FaultedExecutionIsTreatedAsTerminalByInvariants()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.RegisterCommitParticipant(new ThrowingWorkbenchApplyParticipant());
        var source = TestData.Jar("圆");
        world.Resource.AddJar(source);
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

        var execution = Execution.Create(world, new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("圆"), LiquidMark.Yang)] = 1 }));
        Assert.Equal(ExecutionState.Faulted, execution.Run());

        // Faulted 是终态：它不经过终态清理，因此仍持有锁与预留。
        // 不变量检查不得把它当作"非终态执行仍在运行"来报告问题，
        // 也不得把它当作"终态执行残留资源"来报告问题——它是第三类：故障冻结。
        var problems = WorldInvariants.Check(world, new[] { execution });

        Assert.DoesNotContain(problems, problem => problem.Contains("终态执行", StringComparison.Ordinal));
        Assert.DoesNotContain(problems, problem => problem.Contains("仍残留", StringComparison.Ordinal));
    }

    // ---------- H-04：OrderStatus 必须能表达 Faulted ----------

    [Fact]
    public void FaultedExecutionMapsToADedicatedOrderStatus()
    {
        var status = OrderStatusMapper.Map(true, true, ExecutionState.Faulted);

        Assert.NotEqual(OrderStatus.Active, status);
        Assert.NotEqual(OrderStatus.Failed, status);
        Assert.False(string.IsNullOrWhiteSpace(OrderStatusMapper.Text(status)));
        Assert.DoesNotContain("执行中", OrderStatusMapper.Text(status), StringComparison.Ordinal);
    }

    [Fact]
    public void OrderStatusMapperHasNoSilentFallback()
    {
        // 兜底分支会把未覆盖的新枚举成员伪装成"执行中"；映射必须穷尽。
        foreach (var state in Enum.GetValues<ExecutionState>())
        {
            var status = OrderStatusMapper.Map(true, true, state);
            Assert.True(Enum.IsDefined(status), $"状态 {state} 映射到未定义的 OrderStatus。");
        }
    }
}

using System.Text;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// B6 内部重构（ADR-0023）的行为护栏：锁定两段确定性场景的提交序列与执行事件序列。
/// 断言的是外部可观察事实（CommitId / Transition / ExecutionId / Version / Facts /
/// 事件顺序与检查数），不绑定内部方法名或对象结构；任何内部拆分都必须逐字节保持本基线。
/// </summary>
public sealed class GoldenTraceTests
{
    private static V3WorkbenchDefinition MainWorkbench() => new(
        JarCapacity: 8, LiquidCapacity: 8, MainShapes: ["圆"], ExtraShapes: ["方"],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang], StoredLiquidType: V3Liquid.Yin, StoredLiquidCount: 0);

    private static V3WorkbenchDefinition SecondaryWorkbench() => new(
        JarCapacity: 4, LiquidCapacity: 4, MainShapes: ["方"], ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin], StoredLiquidType: V3Liquid.Yin, StoredLiquidCount: 0);

    [Fact]
    public void MovementAndDeliveryTraceMatchesGoldenBaseline()
    {
        using var session = V3WorldSession.Create();
        var main = session.CreateWorkbench(MainWorkbench());
        Assert.True(session.AttachWorkbench(V3Zone.Main, main).Accepted);
        var secondary = session.CreateWorkbench(SecondaryWorkbench());
        Assert.True(session.AttachWorkbench(V3Zone.Secondary, secondary).Accepted);
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out var round1).Accepted);
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out _).Accepted);
        Assert.True(session.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("方", V3Liquid.Empty), out var square).Accepted);
        Assert.True(session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 2).Accepted);
        Assert.True(session.TransferLiquid(V3ResourceAddress.InZone(V3Zone.Resource), V3ResourceAddress.InWorkbench(main), V3Liquid.Yin).Accepted);
        Assert.True(session.TransferJar(V3ResourceAddress.InZone(V3Zone.Resource), V3ResourceAddress.InWorkbench(main), round1).Accepted);
        Assert.True(session.TransferJar(V3ResourceAddress.InZone(V3Zone.Resource), V3ResourceAddress.InWorkbench(secondary), square).Accepted);

        var request = new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int>
        {
            [new V3JarType("圆", V3Liquid.Empty)] = 1
        });
        var preview = session.PreviewOrder(request);
        Assert.True(session.StartOrder(request, out var handle).Accepted);
        session.RunUntilIdle(32);
        session.AdvanceTicks(2);

        var trace = BuildTrace(session, handle, preview);
        Assert.Equal(GoldenScenario1.ReplaceLineEndings("\n"), trace.TrimEnd('\n'));
    }

    [Fact]
    public void WorkbenchOperationAndDeliveryTraceMatchesGoldenBaseline()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: new V3WorkbenchDefinition(8, 8, ["圆"], ["方"], [V3Liquid.Yin, V3Liquid.Yang], V3Liquid.Yin, 2),
            SecondaryWorkbench: new V3WorkbenchDefinition(4, 4, ["方"], [], [V3Liquid.Yin], V3Liquid.Yin, 0),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var request = new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int>
        {
            [new V3JarType("圆", V3Liquid.Yin)] = 1
        });
        var preview = session.PreviewOrder(request);
        Assert.True(session.StartOrder(request, out var handle).Accepted);
        session.RunUntilIdle(32);

        var trace = BuildTrace(session, handle, preview);
        Assert.Equal(GoldenScenario2.ReplaceLineEndings("\n"), trace.TrimEnd('\n'));
    }

    private static string BuildTrace(V3WorldSession session, V3ExecutionHandle handle, V3OrderPreview preview)
    {
        var sb = new StringBuilder();
        sb.Append($"preview:feasible={preview.Feasible};total={preview.TotalJars};cost={preview.PlannerCost};route={string.Join(">", preview.Route)};");
        sb.Append($"actions={string.Join("|", preview.Actions.Select(a => $"{a.Kind}:{a.Description}:{a.PlannerCost}:{a.FromZone}>{a.ToZone}:{a.LiquidType}:{a.LiquidCost}:{a.LiquidCount}:{a.FromPhase}:{a.ToPhase}:{a.JarPayload?.Count ?? 0}"))};");
        sb.Append($"jars={string.Join("|", preview.JarRequirements.Select(j => $"{j.Zone}:{j.Type.Shape}:{j.Type.Liquid}:{j.Count}:{j.Operated}"))};");
        sb.Append($"liquids={string.Join("|", preview.LiquidRequirements.Select(l => $"{l.Zone}:{l.Type}:{l.Count}"))};sum={preview.LiquidConsumed},{preview.LiquidRecovered},{preview.LiquidTransferred}\n");
        foreach (var c in session.GetCommits(0, 256))
        {
            sb.Append($"commit:{c.CommitId}:{c.Transition}:{c.ExecutionId}:v{c.WorldVersion}:facts={string.Join(",", c.Facts)}:zones={c.Zones?.Count}:moves={c.MovementRegistrations?.Count}\n");
        }
        foreach (var e in session.GetExecutionEvents(handle))
        {
            sb.Append($"event:{e.Sequence}:{e.Kind}:{e.ActionIndex}/{e.ActionCount}:{e.StageIndex}:{e.FromZone}>{e.ToZone}:{e.JarCount}:{e.LiquidCount}:{e.Cost}:{e.StepStatus}:del={e.DeliveredJars?.Count ?? 0}:jar={e.Jars?.Count ?? 0}:moves={e.JarMoves?.Count ?? 0}:checks={e.StepChecks?.Count ?? 0}:desc={e.Description}\n");
        }
        return sb.ToString();
    }

    private const string GoldenScenario1 =
        """
        preview:feasible=True;total=1;cost=2;route=Resource>Main>Order;actions=Gate:闸门1 资源区→主工作台区：1/Empty×1（代价 1）:1:Resource>Main:Empty:0:0:0:0:1|PhaseAdvance:推进阶段 1 → 2:0:>:Empty:0:0:1:2:0|Gate:闸门2 主工作台区→订单区：1/Empty×1（代价 1）:1:Main>Order:Empty:0:0:0:0:1;jars=Resource:圆:Empty:1:False;liquids=;sum=0,0,0
        commit:2:AttachWorkbench::v1:facts=WorkbenchAttached:zones=4:moves=0
        commit:3:AttachWorkbench::v2:facts=WorkbenchAttached:zones=4:moves=0
        commit:4:JarAdd::v3:facts=JarAdded:zones=4:moves=0
        commit:5:JarAdd::v4:facts=JarAdded:zones=4:moves=0
        commit:6:JarAdd::v5:facts=JarAdded:zones=4:moves=0
        commit:7:LiquidAdd::v6:facts=LiquidAdded:zones=4:moves=0
        commit:8:MovementRegistered::v6:facts=MovementRegistered:zones=4:moves=1
        commit:9:MovementRegistered::v6:facts=MovementRegistered:zones=4:moves=1
        commit:10:MovementRegistered::v6:facts=MovementRegistered:zones=4:moves=1
        commit:11:ExecutionLock:1:v7:facts=ExecutionBound:zones=4:moves=0
        commit:12:MovementProcessed::v9:facts=MovementProcessed,LiquidTransferred:zones=4:moves=0
        commit:13:MovementProcessed::v11:facts=MovementProcessed,JarTransferred:zones=4:moves=0
        commit:14:MovementRegistered:1:v11:facts=MovementRegistered:zones=4:moves=1
        commit:15:MovementProcessed::v11:facts=MovementProcessed:zones=4:moves=0
        commit:16:GateOpened:1:v13:facts=MovementProcessed,GateOpened:zones=4:moves=0
        commit:17:MovementResultConsume:1:v13:facts=MovementResultConsumed:zones=4:moves=0
        commit:18:MovementRegistered:1:v13:facts=MovementRegistered:zones=4:moves=1
        commit:19:GateOpened:1:v15:facts=MovementProcessed,GateOpened:zones=4:moves=0
        commit:20:MovementResultConsume:1:v15:facts=MovementResultConsumed:zones=4:moves=0
        commit:21:ExecutionDeliver:1:v16:facts=ExecutionDelivered,AttemptSucceeded,OrderFulfilled:zones=4:moves=0
        event:1:Locked:0/3:0:>:1:0:0::del=0:jar=1:moves=0:checks=0:desc=锁定 1 只 jar（执行 #1）：1/Empty
        event:2:GateOpened:0/3:0:资源区>主工作台区:1:0:1:Succeeded:del=0:jar=0:moves=1:checks=12:desc=闸门 资源区→主工作台区：请求 1 只 jar，接受 1 只、移动 1 只；0 份散装液（代价 1）
        event:3:GateOpened:2/3:1:主工作台区>订单区:1:0:1:Succeeded:del=0:jar=0:moves=1:checks=12:desc=闸门 主工作台区→订单区：请求 1 只 jar，接受 1 只、移动 1 只；0 份散装液（代价 1）
        event:4:Delivered:3/3:2:>:1:0:0:Succeeded:del=1:jar=1:moves=0:checks=6:desc=交付 1 只 jar；其余锁定 jar 留在原区并释放。
        """;

    private const string GoldenScenario2 =
        """
        preview:feasible=True;total=1;cost=3;route=Resource>Main>Order;actions=Gate:闸门1 资源区→主工作台区：1/Empty×1（代价 1）:1:Resource>Main:Empty:0:0:0:0:1|WorkbenchOperation:主工作台 Fill：1/Empty → 1/Yin*:1:>:Empty:1:0:0:0:0|PhaseAdvance:推进阶段 1 → 2:0:>:Empty:0:0:1:2:0|Gate:闸门2 主工作台区→订单区：1/Yin*×1（代价 1）:1:Main>Order:Empty:0:0:0:0:1;jars=Resource:圆:Empty:1:False;liquids=Main:Yin:1;sum=1,0,0
        commit:3:ExecutionLock:1:v3:facts=ExecutionBound:zones=4:moves=0
        commit:4:MovementRegistered:1:v3:facts=MovementRegistered:zones=4:moves=1
        commit:5:GateOpened:1:v5:facts=MovementProcessed,GateOpened:zones=4:moves=0
        commit:6:MovementResultConsume:1:v5:facts=MovementResultConsumed:zones=4:moves=0
        commit:7:QueueEnqueue:1:v5:facts=QueueEnqueued:zones=4:moves=0
        commit:8:QueueExecute:1:v6:facts=WorkbenchOperationApplied,QueueResultProduced:zones=4:moves=0
        commit:9:QueueResultConsume:1:v6:facts=QueueResultConsumed:zones=4:moves=0
        commit:10:MovementRegistered:1:v6:facts=MovementRegistered:zones=4:moves=1
        commit:11:GateOpened:1:v8:facts=MovementProcessed,GateOpened:zones=4:moves=0
        commit:12:MovementResultConsume:1:v8:facts=MovementResultConsumed:zones=4:moves=0
        commit:13:ExecutionDeliver:1:v9:facts=ExecutionDelivered,AttemptSucceeded,OrderFulfilled:zones=4:moves=0
        event:1:Locked:0/4:0:>:1:0:0::del=0:jar=1:moves=0:checks=0:desc=锁定 1 只 jar（执行 #1）：1/Empty
        event:2:GateOpened:0/4:0:资源区>主工作台区:1:0:1:Succeeded:del=0:jar=0:moves=1:checks=12:desc=闸门 资源区→主工作台区：请求 1 只 jar，接受 1 只、移动 1 只；0 份散装液（代价 1）
        event:3:OperationWaiting:1/4:1:主工作台区>主工作台区:1:0:0:Waiting:del=0:jar=0:moves=0:checks=5:desc=等待 主工作台区 工作台执行：Fill
        event:4:OperationApplied:1/4:1:主工作台区>主工作台区:1:0:1:Succeeded:del=0:jar=0:moves=0:checks=10:desc=Fill：1/Empty → 1/Yin
        event:5:GateOpened:3/4:2:主工作台区>订单区:1:0:1:Succeeded:del=0:jar=0:moves=1:checks=12:desc=闸门 主工作台区→订单区：请求 1 只 jar，接受 1 只、移动 1 只；0 份散装液（代价 1）
        event:6:Delivered:4/4:3:>:1:0:0:Succeeded:del=1:jar=1:moves=0:checks=6:desc=交付 1 只 jar；其余锁定 jar 留在原区并释放。
        """;
}

using System.Reflection;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0023 预览结果类型化：Runtime 预览只读取 Core 的只读规划结果，
/// 不再持有/接收候选 Execution；预览保持严格只读并与随后启动一致。
/// </summary>
public sealed class OrderPlanPreviewTests
{
    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8, LiquidCapacity: 8, MainShapes: ["圆"], ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang], StoredLiquidType: V3Liquid.Yin, StoredLiquidCount: 0);

    [Fact]
    public void PreviewOrderIsReadOnlyAndDoesNotCreateExecution()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var request = new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int>
        {
            [new V3JarType("圆", V3Liquid.Empty)] = 1
        });
        var before = session.CaptureSnapshot();

        var first = session.PreviewOrder(request);
        var second = session.PreviewOrder(request);
        var after = session.CaptureSnapshot();

        Assert.True(first.Feasible, first.Message);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.SessionRevision, after.SessionRevision);
        Assert.Empty(after.Executions);
        Assert.Equal(Description(first), Description(second));
        Assert.Equal(before.Zones.Select(zone => zone.Jars.Count), after.Zones.Select(zone => zone.Jars.Count));

        Assert.True(session.StartOrder(request, out var handle).Accepted);
        session.RunUntilIdle(32);
        Assert.True(session.TryGetExecution(handle, out var execution));
        Assert.Equal(V3ExecutionState.Delivered, execution!.State);
    }

    [Fact]
    public void CorePlanPreviewExposesReadOnlyNeedsWithoutMutatingWorld()
    {
        var main = new Workbench(
            4, 4,
            [TestData.Shape("长")], Array.Empty<ShapeId>(),
            [LiquidMark.Yang], LiquidMark.Yang, storedLiquidCount: 1);
        var world = new World(main, TestData.Secondary());
        var jar = TestData.Jar("长");
        world.Main.AddJar(jar);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1 });
        var versionBefore = world.Version;

        var preview = OrderPlanPreview.Prepare(world, demand);

        Assert.Equal(1, preview.TotalJars);
        Assert.NotEmpty(preview.Plan.Actions);
        var locked = Assert.Single(preview.LockedJars);
        Assert.Same(world.Main, locked.Zone);
        Assert.Equal(jar.Type, locked.Type);
        Assert.NotEmpty(preview.LiquidReservations);
        Assert.All(world.Main.Jars, item => Assert.Null(item.ExecutionId));
        Assert.Equal(versionBefore, world.Version);

        var execution = preview.CreateExecution();
        Assert.Equal(ExecutionState.Created, execution.State);
        Assert.Equal(versionBefore, world.Version);
    }

    [Fact]
    public void RuntimePreviewPathNoLongerDependsOnExecutionCandidate()
    {
        var executionPreviewMembers = typeof(Execution)
            .GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(member => member.Name is "PreviewModel" or "PreviewLockedJars" or "PreviewLiquidReservations")
            .ToArray();
        Assert.Empty(executionPreviewMembers);

        var projectorMethod = typeof(V3SnapshotProjector).GetMethod(nameof(V3SnapshotProjector.CaptureOrderPreview));
        Assert.NotNull(projectorMethod);
        var parameters = projectorMethod!.GetParameters();
        Assert.Equal(typeof(OrderPlanPreview), parameters[0].ParameterType);
        Assert.DoesNotContain(parameters, item => item.ParameterType == typeof(Execution));
    }

    private static string Description(V3OrderPreview preview) =>
        $"{preview.TotalJars}|{preview.PlannerCost}|{string.Join(",", preview.Route)}|" +
        $"{string.Join(";", preview.Actions.Select(action => $"{action.Kind}:{action.Description}:{action.PlannerCost}"))}|" +
        $"{string.Join(";", preview.JarRequirements.Select(item => $"{item.Zone}:{item.Type}:{item.Count}"))}|" +
        $"{string.Join(";", preview.LiquidRequirements.Select(item => $"{item.Zone}:{item.Type}:{item.Count}"))}";
}

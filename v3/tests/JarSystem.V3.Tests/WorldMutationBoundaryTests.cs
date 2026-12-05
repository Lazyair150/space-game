using System;
using System.Collections.Generic;
using System.Linq;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using JarSystem.V3.Core.Solving.Model;
using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class WorldMutationBoundaryTests
{
    private static World CreateWorld(int mainJarCapacity = 2) =>
        new(
            new Workbench(
                mainJarCapacity,
                4,
                new[] { TestData.Shape("圆") },
                Array.Empty<ShapeId>(),
                new[] { LiquidMark.Yang },
                LiquidMark.Yang,
                0),
            TestData.Secondary());

    [Fact]
    public void WorldRejectsJarWhenTargetCapacityIsFull()
    {
        var world = CreateWorld(mainJarCapacity: 1);
        Assert.True(world.TryAddJar(world.Main, TestData.Jar("圆")));
        Assert.False(world.TryAddJar(world.Main, TestData.Jar("圆")));
        Assert.Single(world.Main.Jars);
    }

    [Fact]
    public void WorldRejectsSameJarInAnotherZone()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");

        Assert.True(world.TryAddJar(world.Resource, jar));
        Assert.False(world.TryAddJar(world.Main, jar));
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
        Assert.Empty(world.Main.Jars);
    }

    [Fact]
    public void WorldRejectsJarAlreadyOwnedByExecution()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        jar.ExecutionId = 17;

        Assert.False(world.TryAddJar(world.Resource, jar));
        Assert.Empty(world.Resource.Jars);
    }

    [Fact]
    public void WorldRejectsRemovingExecutionOwnedJarWithoutThrowing()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        Assert.True(world.TryAddJar(world.Resource, jar));
        jar.ExecutionId = 17;

        Assert.False(world.TryRemoveJar(world.Resource, jar));
        Assert.Same(jar, Assert.Single(world.Resource.Jars));
    }

    [Fact]
    public void WorldRejectsForeignZone()
    {
        var world = CreateWorld();
        var other = CreateWorld();

        Assert.False(world.TryAddJar(other.Resource, TestData.Jar("圆")));
        Assert.False(world.TryAddLiquid(other.Resource, LiquidMark.Yang, 1));
    }

    [Fact]
    public void WorldEnforcesLiquidAcceptanceAndCapacity()
    {
        var world = CreateWorld();

        Assert.False(world.TryAddLiquid(world.Main, LiquidMark.Yin, 1));
        Assert.True(world.TryAddLiquid(world.Main, LiquidMark.Yang, 4));
        Assert.False(world.TryAddLiquid(world.Main, LiquidMark.Yang, 1));
        Assert.Equal(4, world.Main.StoredLiquidCount);
    }

    [Fact]
    public void WorldCannotRemoveReservedLiquid()
    {
        var world = CreateWorld();
        Assert.True(world.TryAddLiquid(world.Resource, LiquidMark.Yang, 2));
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 17));

        Assert.False(world.TryRemoveLiquid(world.Resource, 1));
        Assert.Equal(2, world.Resource.StoredLiquidCount);
        Assert.Equal(2, world.Resource.ReservedLiquidCount);
    }

    [Fact]
    public void PublicCollectionViewsCannotMutateWorldBackingCollections()
    {
        var world = CreateWorld();
        var jar = TestData.Jar("圆");
        Assert.True(world.TryAddJar(world.Resource, jar));

        var resourceJars = Assert.IsAssignableFrom<IList<Jar>>(world.Resource.Jars);
        Assert.True(resourceJars.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => resourceJars.Clear());
        Assert.Same(jar, Assert.Single(world.Resource.Jars));

        var workbench = world.Main.Workbench!;
        var benchJars = Assert.IsAssignableFrom<IList<Jar>>(workbench.Jars);
        Assert.True(benchJars.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => benchJars.Clear());

        var mainShapes = Assert.IsAssignableFrom<IList<ShapeId>>(workbench.MainShapes);
        Assert.True(mainShapes.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => mainShapes.Clear());
        Assert.False(workbench.AcceptedLiquids is HashSet<LiquidMark>);

        var route = Assert.IsAssignableFrom<IList<Zone>>(world.RouteA);
        Assert.True(route.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => route[0] = world.Secondary);

        var queueEntries = Assert.IsAssignableFrom<IList<WorkbenchQueueEntry>>(workbench.OperationQueue.Entries);
        Assert.True(queueEntries.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => queueEntries.Clear());

        var scheduler = new WorldScheduler(world);
        var executions = Assert.IsAssignableFrom<IList<Execution>>(scheduler.Executions);
        var trace = Assert.IsAssignableFrom<IList<SchedulerStep>>(scheduler.Trace);
        Assert.Throws<NotSupportedException>(() => executions.Clear());
        Assert.Throws<NotSupportedException>(() => trace.Clear());
    }

    [Fact]
    public void ModelAndMonitorSnapshotsCannotBeMutatedThroughCollectionCasts()
    {
        var world = CreateWorld();
        var jarType = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        var order = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [jarType] = 1 });

        Assert.Throws<NotSupportedException>(
            () => ((IDictionary<JarType, int>)order.Counts).Clear());

        var model = ModelWorld.From(world, order);
        var route = Assert.IsAssignableFrom<IList<ModelBoundary>>(model.Route);
        Assert.True(route.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => route.Clear());
        Assert.Throws<NotSupportedException>(
            () => ((IDictionary<JarType, int>)model.Demand).Clear());

        var initialCopy = model.Initial;
        initialCopy.AddJar(ModelState.Resource, new ModelJar(jarType, false), 1);
        Assert.Equal(0, model.Initial.JarCountOf(ModelState.Resource));

        var modelState = new ModelState();
        var modelJar = new ModelJar(jarType, false);
        modelState.AddJar(ModelState.Resource, modelJar, 1);
        Assert.Throws<NotSupportedException>(
            () => ((IDictionary<ModelJar, int>)modelState.JarsOf(ModelState.Resource)).Clear());

        var modelWorkbench = ModelWorkbench.From(world.Main.Workbench!);
        Assert.False(modelWorkbench.MainShapes is HashSet<ShapeId>);
        Assert.False(modelWorkbench.ExtraShapes is HashSet<ShapeId>);
        Assert.False(modelWorkbench.AcceptedLiquids is HashSet<LiquidMark>);

        var plan = new ModelPlan(new ModelAction[] { new PhaseAdvanceAction(0, 1) }, cost: 0);
        var actions = Assert.IsAssignableFrom<IList<ModelAction>>(plan.Actions);
        Assert.Throws<NotSupportedException>(() => actions.Clear());

        var gate = new GateAction(
            0,
            "资源区",
            "主工作台区",
            new Dictionary<ModelJar, int> { [modelJar] = 1 },
            LiquidMark.Empty,
            0);
        Assert.Throws<NotSupportedException>(
            () => ((IDictionary<ModelJar, int>)gate.Jars).Clear());

        var boundary = new ModelBoundary(
            0, 1, "资源区", "主工作台区", 2, 4,
            new HashSet<LiquidMark> { LiquidMark.Yang },
            toIsWorkbench: true);
        Assert.False(boundary.AcceptedLiquids is HashSet<LiquidMark>);

        var monitor = new JarSystem.V3.Core.Solving.Monitor(world, new[] { order });
        Assert.Throws<NotSupportedException>(
            (Action)(() => ((IList<OrderDemand>)monitor.Orders).Clear()));
        Assert.Throws<NotSupportedException>(
            (Action)(() => ((IList<OrderReadout>)monitor.Readouts).Clear()));
        Assert.Throws<NotSupportedException>(
            (Action)(() => ((IList<string>)monitor.Readouts[0].Missing).Clear()));
        Assert.Throws<NotSupportedException>(
            (Action)(() => ((IList<string>)monitor.Readouts[0].Sources).Clear()));
        var monitorSnapshot = monitor.Snapshot();
        Assert.Throws<NotSupportedException>(() => ((IList<MonitorEvent>)monitorSnapshot.Events).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<OrderReadout>)monitorSnapshot.Readouts).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<OrderDemand>)monitorSnapshot.FeasibleOrders).Clear());

        var captured = ScenarioBuilder.Capture(world);
        Assert.Throws<NotSupportedException>(() => ((IList<InitialJarDto>)captured.Jars).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<string>)captured.Main.MainShapes).Clear());
    }

    [Fact]
    public void WebScenarioCloneDetachesNestedCallerOwnedCollections()
    {
        var mainShapes = new List<string> { "圆", "方" };
        var extraShapes = new List<string> { "三角" };
        var acceptedLiquids = new List<string> { "阴", "阳" };
        var initialJars = new List<InitialJarDto> { new("resource", "圆", "空") };
        var config = new WorldConfigDto(
            new WorkbenchConfigDto(mainShapes, extraShapes, acceptedLiquids, "阳", 2, 8, 8),
            new WorkbenchConfigDto(new List<string> { "长" }, new List<string>(), new List<string> { "阴" }, "阴", 1, 8, 8),
            initialJars);

        var clone = ScenarioBuilder.Clone(config);
        var demandItems = new List<DemandConfigDto> { new("圆", "阳", 1) };
        var order = new OrderConfigDto("A", demandItems);
        var scenario = ScenarioBuilder.Clone(new ScenarioDto("测试", config, new[] { order }));

        mainShapes.Clear();
        extraShapes.Add("鼓");
        acceptedLiquids.Clear();
        initialJars.Clear();

        Assert.Equal(new[] { "圆", "方" }, clone.Main.MainShapes);
        Assert.Equal(new[] { "三角" }, clone.Main.ExtraShapes);
        Assert.Equal(new[] { "阴", "阳" }, clone.Main.AcceptedLiquids);
        Assert.Single(clone.Jars);
        Assert.Throws<NotSupportedException>(
            () => ((IList<string>)clone.Main.MainShapes).Clear());
        Assert.Throws<NotSupportedException>(
            () => ((IList<InitialJarDto>)clone.Jars).Clear());

        var orders = ScenarioBuilder.CloneOrders(new[] { order });
        demandItems.Clear();
        Assert.Single(orders[0].Demand);
        Assert.Throws<NotSupportedException>(
            () => ((IList<OrderConfigDto>)orders).Clear());
        Assert.Throws<NotSupportedException>(
            () => ((IList<DemandConfigDto>)orders[0].Demand).Clear());

        Assert.Single(scenario.World.Jars);
        Assert.Single(scenario.Orders[0].Demand);
    }

    [Fact]
    public void DirectMutationMethodsAreNotPublicApi()
    {
        Assert.Null(typeof(Zone).GetMethod("AddJar"));
        Assert.Null(typeof(Zone).GetMethod("TryAddLiquid"));
        Assert.Null(typeof(Zone).GetMethod("RemoveLiquid"));
        Assert.Null(typeof(Workbench).GetMethod("AddJar"));
        Assert.Null(typeof(Workbench).GetMethod("TryApply"));
        Assert.Null(typeof(WorkbenchOperationQueue).GetMethod("Enqueue"));
        Assert.Null(typeof(WorkbenchOperationQueue).GetMethod("TryExecuteHead"));
    }
}

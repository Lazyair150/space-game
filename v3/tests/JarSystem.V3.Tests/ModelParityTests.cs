using System.Linq;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using JarSystem.V3.Core.Solving.Model;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// Deterministic corpus: the direct executor must accept exactly the worlds the model
/// planner accepts, and its plan cost must equal the model's cost.
/// </summary>
public sealed class ModelParityTests
{
    private static readonly string[] AllShapes = { "圆", "方", "长", "三角" };

    [Fact]
    public void RandomSmallWorldsAgreeOnFeasibilityAndCost()
    {
        var rng = new Random(20261130);

        for (var i = 0; i < 250; i++)
        {
            var world = RandomWorld(rng);
            var demand = RandomDemand(rng, world);

            var plan = ModelPlanner.Solve(ModelWorld.From(world, demand));
            Execution? execution = null;
            try
            {
                execution = Execution.Create(world, demand);
            }
            catch (InvalidOperationException)
            {
                // 模型不可行时执行器应拒绝；模型可行时这里不应抛异常。
            }

            Assert.True(
                (plan is not null) == (execution is not null),
                $"executor/model disagree (case {i}): model={plan != null}, executor={execution != null}; {Describe(world, demand)}");

            if (plan is not null)
            {
                Assert.Equal(plan.Cost, execution!.Plan.Cost);
            }
        }
    }

    private static World RandomWorld(Random rng)
    {
        var mainShape = PickDistinct(AllShapes, rng.Next(1, 3));
        var mainExtra = PickExtra(AllShapes, mainShape, rng.Next(0, 2));
        var secondaryShape = PickDistinct(AllShapes, rng.Next(1, 3));
        var secondaryExtra = PickExtra(AllShapes, secondaryShape, rng.Next(0, 2));

        var mainCapacity = rng.Next(2, 4);
        var secondaryCapacity = rng.Next(2, 4);

        var main = new Workbench(
            mainCapacity,
            rng.Next(1, 3),
            mainShape.Select(s => new ShapeId(s)).ToArray(),
            mainExtra.Select(s => new ShapeId(s)).ToArray(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            rng.Next(0, 2)); // 0 or 1 stored

        var secondary = new Workbench(
            secondaryCapacity,
            rng.Next(1, 3),
            secondaryShape.Select(s => new ShapeId(s)).ToArray(),
            secondaryExtra.Select(s => new ShapeId(s)).ToArray(),
            new[] { LiquidMark.Yang },
            LiquidMark.Yang,
            rng.Next(0, 2));

        var world = new World(main, secondary);

        AddRandomJars(world.Resource, rng, 2);
        AddRandomJars(world.Main, rng, 1);
        AddRandomJars(world.Secondary, rng, 1);

        if (rng.Next(2) == 0)
        {
            world.Resource.TryAddLiquid(LiquidMark.Yang, 1);
        }

        if (rng.Next(2) == 0)
        {
            world.Secondary.TryAddLiquid(LiquidMark.Yang, 1);
        }

        return world;
    }

    private static void AddRandomJars(Zone zone, Random rng, int max)
    {
        var count = rng.Next(0, max + 1);
        for (var i = 0; i < count; i++)
        {
            var shape = AllShapes[rng.Next(AllShapes.Length)];
            var liquid = rng.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang;
            zone.AddJar(TestData.Jar(shape, liquid));
        }
    }

    private static OrderDemand RandomDemand(Random rng, World world)
    {
        var type = rng.Next(2) == 0 ? OrderType.A : OrderType.B;
        var lastCapacity = type == OrderType.A
            ? world.Main.Workbench!.JarCapacity
            : world.Secondary.Workbench!.JarCapacity;

        var total = rng.Next(1, Math.Min(3, lastCapacity) + 1);
        var counts = new Dictionary<JarType, int>();

        while (counts.Values.Sum() < total)
        {
            var shape = AllShapes[rng.Next(AllShapes.Length)];
            var liquid = rng.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang;
            var key = new JarType(new ShapeId(shape), liquid);
            counts.TryGetValue(key, out var existing);
            counts[key] = existing + 1;
        }

        return new OrderDemand(type, counts);
    }

    private static string[] PickDistinct(string[] shapes, int count) =>
        shapes.OrderBy(_ => 0).Take(count).ToArray();

    private static string[] PickExtra(string[] shapes, string[] main, int count)
    {
        var extra = shapes.Where(s => !main.Contains(s)).Take(count).ToArray();
        return extra;
    }

    private static string Describe(World world, OrderDemand demand)
    {
        string Workbench(Zone zone) =>
            $"M=[{string.Join(",", zone.Workbench!.MainShapes)}] " +
            $"X=[{string.Join(",", zone.Workbench.ExtraShapes)}] " +
            $"stored={zone.StoredLiquidType}:{zone.StoredLiquidCount} " +
            $"cap={zone.Workbench.JarCapacity}/{zone.Workbench.LiquidCapacity}";

        string Jars(Zone zone) =>
            string.Join(",", zone.Jars.Select(j => $"{j.Type.Shape}/{j.Type.Liquid}"));

        var demandText = string.Join(",", demand.Counts.Select(kv => $"{kv.Key.Shape}/{kv.Key.Liquid}×{kv.Value}"));

        return
            $"main {Workbench(world.Main)} | secondary {Workbench(world.Secondary)} | " +
            $"resource[{Jars(world.Resource)}] mainJars[{Jars(world.Main)}] secondaryJars[{Jars(world.Secondary)}] | " +
            $"demand {demand.Type} {demandText}";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ModelFeasibilityValidationTests
{
    [Fact]
    public void BuiltInTemplatesStayWithinTheTenJarStressBound()
    {
        Assert.NotEmpty(OrderLibrary.Templates);
        Assert.All(OrderLibrary.Templates, template =>
            Assert.InRange(template.Total, 1, 10));
        Assert.Equal(9, OrderLibrary.Templates.Max(template => template.Total));
    }

    [Theory]
    [InlineData("H1-02", 0)]
    [InlineData("H1-02", 1)]
    [InlineData("H1-01", 0)]
    [InlineData("H1-01", 1)]
    public void LargeTemplatesExposeTheEnumerationCeilingWithoutClaimingCompleteness(string templateId, int typeValue)
    {
        var type = (OrderType)typeValue;
        var template = Assert.Single(OrderLibrary.Templates, item => item.Id == templateId);
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));

        var result = ModelPlanner.Solve(world, template.ToDemand(type), maxPaths: 100_000);

        Assert.False(result.IsComplete,
            $"This stress case is expected to expose the current 100,000-path ceiling: {templateId}/{type}.");
        Assert.Equal(100_000, result.Paths.Count);
        Assert.Equal(
            result.Paths.Count,
            result.Paths.Select(path => path.Signature).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void FactorizedMatcherPredictedCostEqualsConcretePlanAndCompletedExecutionCost()
    {
        var scenarios = new[]
        {
            BuildUserScenario(),
            BuildSharedLiquidScenario(),
            BuildMainHelperToSecondaryScenario(),
            BuildTwoJarSecondaryHelperCompetitionScenario(),
            BuildMixedLiquidAndHelperScenario(),
        };

        foreach (var (world, demand) in scenarios)
        {
            var rules = ModelPlanner.BuildRuleSpace(world, demand);
            var selected = ModelPlanner.FindBestMatchingPathLegacy(world, demand, rules);
            var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
                world, demand, rules, out var quantityMetrics);
            Assert.Equal(selected?.Signature, quantity?.Signature);
            Assert.Equal(selected?.PredictedCost(world), quantity?.PredictedCost(world));
            Assert.True(quantityMetrics.VisitedNodes > 0);
            Assert.NotNull(selected);
            Assert.True(rules.ContainsPath(selected!));
            Assert.True(selected!.MatchesOrder(demand));

            var model = ModelWorld.From(world, demand);
            var plan = selected.BuildPlan(model, world);
            var predictedCost = selected.PredictedCost(world);
            Assert.Equal(predictedCost, plan.Cost);

            var execution = Execution.CreateFromPath(world, demand, selected);
            execution.Run();

            Assert.Equal(ExecutionState.Delivered, execution.State);
            Assert.Equal(predictedCost, execution.ActualCost);
        }
    }

    [Fact]
    public void FactorizedMatcherMatchesCompleteOracleAcrossDeterministicInventoryVariants()
    {
        var random = new Random(20261208);
        var shapes = new[] { "圆", "方", "三角", "长" };
        long totalVisitedNodes = 0;

        for (var scenario = 0; scenario < 48; scenario++)
        {
            var orderType = scenario % 2 == 0 ? OrderType.A : OrderType.B;
            var world = new World(
                TestData.MainWorkbench(jarCapacity: 6, liquidCapacity: 4, storedLiquidCount: scenario % 3),
                TestData.Secondary(jarCapacity: 6, liquidCapacity: 4, storedLiquidCount: (scenario / 3) % 3));

            AddRandomJars(world.Resource, random, shapes, random.Next(1, 5));
            AddRandomJars(world.Main, random, shapes, random.Next(0, 4));
            if (orderType == OrderType.B)
                AddRandomJars(world.Secondary, random, shapes, random.Next(0, 4));

            for (var liquid = 0; liquid < random.Next(0, 4); liquid++)
                Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

            var first = new JarType(TestData.Shape(shapes[random.Next(shapes.Length)]),
                random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            var second = new JarType(TestData.Shape(shapes[random.Next(shapes.Length)]),
                random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            while (second == first)
            {
                second = new JarType(TestData.Shape(shapes[random.Next(shapes.Length)]),
                    random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            }

            var demand = new OrderDemand(orderType, new Dictionary<JarType, int>
            {
                [first] = 1,
                [second] = 1,
            });
            var oracle = ModelPlanner.Solve(world, demand, maxPaths: 100_000);
            Assert.True(oracle.IsComplete,
                $"Oracle unexpectedly truncated in deterministic scenario {scenario}.");

            var expected = oracle.Paths
                .Where(path => path.MatchesOrder(demand) && path.Matches(world))
                .OrderBy(path => path.PredictedCost(world))
                .ThenBy(path => path.Signature, StringComparer.Ordinal)
                .FirstOrDefault();
            var rules = ModelPlanner.BuildRuleSpace(world, demand);
            var actual = ModelPlanner.FindBestMatchingPathLegacy(
                world, demand, rules, out var metrics);
            var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
                world, demand, rules, out var quantityMetrics);

            Assert.Equal(actual?.Signature, quantity?.Signature);
            Assert.Equal(actual?.PredictedCost(world), quantity?.PredictedCost(world));
            Assert.True(quantityMetrics.VisitedNodes > 0 || quantity is null);
            Assert.True(metrics.VisitedNodes > 0 || expected is null && actual is null,
                $"Matcher returned no path without either searching or proving an empty inventory branch in scenario {scenario}.");
            if (metrics.VisitedNodes == 0)
                Assert.True(metrics.InventoryPruned > 0,
                    $"Early inventory rejection was not included in diagnostics for scenario {scenario}.");
            Assert.Equal(
                metrics.InventoryPruned + metrics.SharedInventoryPruned +
                metrics.CapacityPruned + metrics.CostBoundPruned,
                metrics.TotalPruned);
            totalVisitedNodes += metrics.VisitedNodes;
            Assert.Equal(expected?.Signature, actual?.Signature);
        }

        Assert.True(totalVisitedNodes >= 48);
    }

    [Fact]
    public void FactorizedMatcherMatchesOracleForThreeJarAOrdersAcrossInventoryVariants()
    {
        var random = new Random(20261209);
        var shapes = new[] { "圆", "方", "三角", "长" };

        for (var scenario = 0; scenario < 64; scenario++)
        {
            // 三 Jar Oracle 对照先限定 A 路线：B 路线双工作台的旧枚举器在
            // 高分支库存下会先触及 100,000 上限，不能把截断结果当作 Oracle。
            var orderType = OrderType.A;
            var mainCapacity = random.Next(4, 7);
            var secondaryCapacity = random.Next(4, 7);
            var mainLiquidCapacity = random.Next(1, 5);
            var secondaryLiquidCapacity = random.Next(1, 5);
            var world = new World(
                TestData.MainWorkbench(
                    jarCapacity: mainCapacity,
                    liquidCapacity: mainLiquidCapacity,
                    storedLiquidCount: random.Next(mainLiquidCapacity + 1)),
                TestData.Secondary(
                    jarCapacity: secondaryCapacity,
                    liquidCapacity: secondaryLiquidCapacity,
                    storedLiquidCount: random.Next(secondaryLiquidCapacity + 1)));

            AddRandomJars(world.Resource, random, shapes, random.Next(1, 6));
            AddRandomJars(world.Main, random, shapes, random.Next(0, 5));
            for (var liquid = 0; liquid < random.Next(0, 4); liquid++)
                Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

            var first = new JarType(
                TestData.Shape(shapes[random.Next(shapes.Length)]),
                random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            var second = new JarType(
                TestData.Shape(shapes[random.Next(shapes.Length)]),
                random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            while (second == first)
            {
                second = new JarType(
                    TestData.Shape(shapes[random.Next(shapes.Length)]),
                    random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            }

            var demand = new OrderDemand(orderType, new Dictionary<JarType, int>
            {
                [first] = 2,
                [second] = 1,
            });
            var oracle = ModelPlanner.Solve(world, demand, maxPaths: 100_000);
            Assert.True(oracle.IsComplete,
                $"Three-jar A-route oracle unexpectedly truncated in scenario {scenario}.");

            var expected = oracle.Paths
                .Where(path => path.MatchesOrder(demand) && path.Matches(world))
                .OrderBy(path => path.PredictedCost(world))
                .ThenBy(path => path.Signature, StringComparer.Ordinal)
                .FirstOrDefault();
            var ruleSpace = ModelPlanner.BuildRuleSpace(world, demand);
            var actual = ModelPlanner.FindBestMatchingPathLegacy(
                world, demand, ruleSpace, out var metrics);
            var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
                world, demand, ruleSpace, out var quantityMetrics);

            Assert.Equal(expected?.Signature, actual?.Signature);
            Assert.Equal(actual?.Signature, quantity?.Signature);
            Assert.Equal(actual?.PredictedCost(world), quantity?.PredictedCost(world));
            Assert.True(metrics.VisitedNodes > 0 || expected is null && actual is null);
            Assert.True(quantityMetrics.VisitedNodes > 0 || quantity is null);
        }
    }

    [Fact]
    public void QuantitySolverMatchesLegacyAndCompleteOracleForThreeJarBOrders()
    {
        var random = new Random(20261210);
        var shapes = new[] { "圆", "方", "三角", "长" };

        for (var scenario = 0; scenario < 24; scenario++)
        {
            var mainLiquidCapacity = random.Next(1, 4);
            var secondaryLiquidCapacity = random.Next(1, 4);
            var world = new World(
                TestData.MainWorkbench(
                    jarCapacity: 5,
                    liquidCapacity: mainLiquidCapacity,
                    storedLiquidCount: random.Next(mainLiquidCapacity + 1)),
                TestData.Secondary(
                    jarCapacity: 5,
                    liquidCapacity: secondaryLiquidCapacity,
                    storedLiquidCount: random.Next(secondaryLiquidCapacity + 1)));

            AddRandomJars(world.Resource, random, shapes, random.Next(1, 4));
            AddRandomJars(world.Main, random, shapes, random.Next(0, 3));
            AddRandomJars(world.Secondary, random, shapes, random.Next(0, 3));

            for (var liquid = 0; liquid < random.Next(0, 3); liquid++)
                Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));

            var first = new JarType(
                TestData.Shape(shapes[random.Next(shapes.Length)]),
                random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            var second = new JarType(
                TestData.Shape(shapes[random.Next(shapes.Length)]),
                random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            while (second == first)
            {
                second = new JarType(
                    TestData.Shape(shapes[random.Next(shapes.Length)]),
                    random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang);
            }

            var demand = new OrderDemand(OrderType.B, new Dictionary<JarType, int>
            {
                [first] = 2,
                [second] = 1,
            });
            var oracle = ModelPlanner.Solve(world, demand, maxPaths: 100_000);
            Assert.True(oracle.IsComplete,
                $"Three-jar B-route oracle unexpectedly truncated in scenario {scenario}.");

            var expected = oracle.Paths
                .Where(path => path.MatchesOrder(demand) && path.Matches(world))
                .OrderBy(path => path.PredictedCost(world))
                .ThenBy(path => path.Signature, StringComparer.Ordinal)
                .FirstOrDefault();
            var rules = ModelPlanner.BuildRuleSpace(world, demand);
            var legacy = ModelPlanner.FindBestMatchingPathLegacy(
                world, demand, rules, out var legacyMetrics);
            var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
                world, demand, rules, out var quantityMetrics);

            Assert.Equal(expected?.Signature, legacy?.Signature);
            Assert.Equal(legacy?.Signature, quantity?.Signature);
            Assert.Equal(legacy?.PredictedCost(world), quantity?.PredictedCost(world));
            Assert.True(legacyMetrics.VisitedNodes > 0 || expected is null && legacy is null);
            Assert.True(quantityMetrics.VisitedNodes > 0 || quantity is null);
        }
    }

    [Fact]
    public void AllBuiltInTemplatesMatchFromFinalWorkbenchAcrossBothRoutesAndBenchCapacities()
    {
        foreach (var template in OrderLibrary.Templates)
        foreach (var orderType in new[] { OrderType.A, OrderType.B })
        foreach (var capacity in new[] { 9, 10 })
        {
            var liquidCapacity = 1 + template.Total % 4;
            var world = new World(
                TestData.MainWorkbench(
                    jarCapacity: capacity,
                    liquidCapacity: liquidCapacity,
                    storedLiquidCount: template.Total % (liquidCapacity + 1)),
                TestData.Secondary(
                    jarCapacity: capacity,
                    liquidCapacity: liquidCapacity,
                    storedLiquidCount: template.Total % (liquidCapacity + 1)));
            var demand = template.ToDemand(orderType);
            var finalZone = orderType == OrderType.A ? world.Main : world.Secondary;

            foreach (var (target, count) in demand.Counts)
            for (var copy = 0; copy < count; copy++)
                finalZone.AddJar(TestData.Jar(target.Shape.ToString(), target.Liquid));

            // 资源区同时放入每种形状/液性的候选来源，检查大量替代来源不会破坏
            // 最终工作台直供的最优选择，也不会让搜索重新膨胀到旧枚举上限。
            foreach (var shape in new[] { "圆", "方", "三角", "长" })
            foreach (var liquid in new[] { LiquidMark.Empty, LiquidMark.Yang })
            for (var copy = 0; copy < 2; copy++)
                world.Resource.AddJar(TestData.Jar(shape, liquid));

            var ruleSpace = ModelPlanner.BuildRuleSpace(world, demand);
            var selected = ModelPlanner.FindBestMatchingPathLegacy(
                world, demand, ruleSpace, out var metrics);
            var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
                world, demand, ruleSpace, out var quantityMetrics);

            Assert.Equal(selected?.Signature, quantity?.Signature);
            Assert.Equal(selected?.PredictedCost(world), quantity?.PredictedCost(world));
            Assert.True(quantityMetrics.VisitedNodes > 0);

            Assert.NotNull(selected);
            Assert.True(selected!.MatchesOrder(demand));
            Assert.True(selected.Matches(world));
            Assert.Equal(demand.TotalJars, selected.Jars.Count(jar => !jar.IsHelper));
            Assert.All(selected.Jars.Where(jar => !jar.IsHelper), jar =>
            {
                Assert.Equal(orderType == OrderType.A ? ModelState.Main : ModelState.Secondary, jar.SourceZone);
                Assert.Null(jar.OperationZone);
            });
            Assert.True(metrics.CompleteCandidates > 0);
            Assert.InRange(metrics.VisitedNodes, 1, 99_999);
            if (template.Total > 1)
                Assert.True(metrics.CostBoundPruned > 0,
                    $"Expected cost-bound pruning for {template.Id}/{orderType}; metrics={metrics}.");
        }
    }

    private static void AddRandomJars(
        Zone zone,
        Random random,
        IReadOnlyList<string> shapes,
        int count)
    {
        for (var index = 0; index < count; index++)
        {
            var shape = shapes[random.Next(shapes.Count)];
            var liquid = random.Next(2) == 0 ? LiquidMark.Empty : LiquidMark.Yang;
            zone.AddJar(TestData.Jar(shape, liquid));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void NineJarTemplateSearchStaysBelowEnumerationCeilingWithManyAlternativeSources(int typeValue)
    {
        var type = (OrderType)typeValue;
        var template = Assert.Single(OrderLibrary.Templates, item => item.Id == "H1-02");
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10),
            TestData.Secondary(jarCapacity: 10, liquidCapacity: 10));
        var demand = template.ToDemand(type);
        var finalZone = type == OrderType.A ? world.Main : world.Secondary;

        foreach (var (target, count) in demand.Counts)
        {
            for (var index = 0; index < count; index++)
                finalZone.AddJar(TestData.Jar(target.Shape.ToString(), target.Liquid));
        }

        foreach (var shape in new[] { "圆", "方", "三角", "长" })
        foreach (var liquid in new[] { LiquidMark.Empty, LiquidMark.Yang })
        for (var copy = 0; copy < 2; copy++)
            world.Resource.AddJar(TestData.Jar(shape, liquid));

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPathLegacy(
            world, demand, rules, out var metrics);
        var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
            world, demand, rules, out var quantityMetrics);

        Assert.Equal(selected?.Signature, quantity?.Signature);
        Assert.Equal(selected?.PredictedCost(world), quantity?.PredictedCost(world));
        Assert.True(quantityMetrics.VisitedNodes > 0);
        Assert.True(quantityMetrics.VisitedNodes <= metrics.VisitedNodes,
            $"Quantity-state search should not visit more nodes than the legacy matcher for {type}; " +
            $"quantity={quantityMetrics.VisitedNodes}, legacy={metrics.VisitedNodes}.");

        Assert.NotNull(selected);
        Assert.True(metrics.CompleteCandidates > 0);
        Assert.True(metrics.CostBoundPruned > 0,
            $"Expected cost-bound pruning for {type}; metrics={metrics}.");
        Assert.InRange(metrics.VisitedNodes, 1, 99_999);
    }

    [Fact]
    public void MatcherPrunesDemandGroupWhenDistinctAvailableSourcesAreInsufficient()
    {
        var world = new World(TestData.MainWorkbench(jarCapacity: 2), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        var target = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [target] = 2,
        });

        var selected = ModelPlanner.FindBestMatchingPathLegacy(
            world, demand, ModelPlanner.BuildRuleSpace(world, demand), out var metrics);

        Assert.Null(selected);
        Assert.Equal(0, metrics.VisitedNodes);
        Assert.True(metrics.InventoryPruned > 0);
    }

    [Fact]
    public void SharedInventoryMatchingKeepsLaterUniqueSourceKeysAfterAnAbundantSource()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 2, storedLiquidCount: 1),
            TestData.Secondary());
        for (var copy = 0; copy < 3; copy++)
            world.Resource.AddJar(TestData.Jar("圆"));
        world.Main.AddJar(TestData.Jar("长"));

        var demand = Demand(
            OrderType.A,
            ("三角", LiquidMark.Empty, 1),
            ("长", LiquidMark.Empty, 1));

        var selected = ModelPlanner.FindBestMatchingPathLegacy(
            world, demand, ModelPlanner.BuildRuleSpace(world, demand));

        Assert.NotNull(selected);
        Assert.True(selected!.Matches(world));
        Assert.Equal(2, selected.Jars.Count(jar => !jar.IsHelper));
    }

    [Fact]
    public void MatcherPrunesWhenDistinctDemandGroupsCompeteForTheSamePhysicalSourceJar()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 1),
            TestData.Secondary());
        // 主形圆可分别改成主形方或附加形三角；但世界里只有这一只来源 Jar。
        world.Resource.AddJar(TestData.Jar("圆"));
        var demand = Demand(
            OrderType.A,
            ("方", LiquidMark.Empty, 1),
            ("三角", LiquidMark.Empty, 1));

        var selected = ModelPlanner.FindBestMatchingPathLegacy(
            world, demand, ModelPlanner.BuildRuleSpace(world, demand), out var metrics);

        Assert.Null(selected);
        Assert.Equal(1, metrics.VisitedNodes);
        Assert.True(metrics.SharedInventoryPruned > 0);
        Assert.Equal(
            metrics.InventoryPruned + metrics.SharedInventoryPruned +
            metrics.CapacityPruned + metrics.CostBoundPruned,
            metrics.TotalPruned);
    }

    [Fact]
    public void LiquidSchedulerIsCompleteForEveryOperationMultisetUpToTen()
    {
        for (var total = 0; total <= 10; total++)
        {
            for (var fills = 0; fills <= total; fills++)
            {
                for (var drains = 0; drains <= total - fills; drains++)
                {
                    var neutral = total - fills - drains;
                    var operations = Enumerable.Repeat(1, fills)
                        .Concat(Enumerable.Repeat(-1, drains))
                        .Concat(Enumerable.Repeat(0, neutral))
                        .Select(delta => new ModelJarLineage(
                            ModelState.Resource,
                            new JarType(TestData.Shape("圆"), LiquidMark.Empty),
                            ModelState.Main,
                            new JarType(TestData.Shape("圆"), LiquidMark.Empty),
                            delta switch
                            {
                                1 => WorkbenchOperationKind.Fill,
                                -1 => WorkbenchOperationKind.Drain,
                                _ => WorkbenchOperationKind.Reshape,
                            },
                            delta == 1 ? 1 : 0,
                            delta))
                        .ToArray();

                    for (var capacity = 1; capacity <= 10; capacity++)
                    {
                        for (var occupancy = 0; occupancy <= capacity; occupancy++)
                        {
                            for (var available = 0; available <= occupancy; available++)
                            {
                                var expected = ReferenceCanSchedule(
                                    fills, drains, available, occupancy, capacity);
                                var actual = ModelWorkbenchLiquidScheduler.TrySchedule(
                                    operations,
                                    available,
                                    occupancy,
                                    capacity,
                                    out var ordered,
                                    out _);

                                Assert.Equal(expected, actual);
                                if (actual)
                                {
                                    Assert.Equal(total, ordered.Count);
                                    Assert.Equal(fills, ordered.Count(item => item.LiquidDelta == 1));
                                    Assert.Equal(drains, ordered.Count(item => item.LiquidDelta == -1));
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private static (World World, OrderDemand Demand) BuildUserScenario()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));
        var demand = Demand(OrderType.B,
            ("长", LiquidMark.Empty, 1),
            ("三角", LiquidMark.Empty, 1));
        return (world, demand);
    }

    private static (World World, OrderDemand Demand) BuildSharedLiquidScenario()
    {
        var world = new World(TestData.MainWorkbench(storedLiquidCount: 1), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var demand = Demand(OrderType.A,
            ("圆", LiquidMark.Yang, 1),
            ("方", LiquidMark.Yang, 1));
        return (world, demand);
    }

    private static (World World, OrderDemand Demand) BuildMainHelperToSecondaryScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0));
        world.Main.AddJar(TestData.Jar("长"));
        world.Main.AddJar(TestData.Jar("方", LiquidMark.Yang));
        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 1));
        return (world, demand);
    }


    private static (World World, OrderDemand Demand) BuildTwoJarSecondaryHelperCompetitionScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 4, liquidCapacity: 2, storedLiquidCount: 0));
        world.Secondary.AddJar(TestData.Jar("长"));
        world.Secondary.AddJar(TestData.Jar("长"));
        world.Secondary.AddJar(TestData.Jar("圆", LiquidMark.Yang));
        world.Secondary.AddJar(TestData.Jar("方", LiquidMark.Yang));
        var demand = Demand(OrderType.B, ("长", LiquidMark.Yang, 2));
        return (world, demand);
    }


    private static (World World, OrderDemand Demand) BuildMixedLiquidAndHelperScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 2, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0));
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.AddJar(TestData.Jar("三角", LiquidMark.Yang));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var demand = Demand(
            OrderType.A,
            ("圆", LiquidMark.Yang, 1),
            ("方", LiquidMark.Yang, 1));
        return (world, demand);
    }

    private static bool ReferenceCanSchedule(
        int fills,
        int drains,
        int available,
        int occupancy,
        int capacity)
    {
        var pending = new Queue<(int Fills, int Drains, int Available, int Occupancy)>();
        var visited = new HashSet<(int, int, int, int)>();
        pending.Enqueue((fills, drains, available, occupancy));

        while (pending.Count > 0)
        {
            var state = pending.Dequeue();
            if (state.Fills == 0 && state.Drains == 0)
                return true;
            if (!visited.Add(state))
                continue;

            if (state.Fills > 0 && state.Available > 0)
                pending.Enqueue((state.Fills - 1, state.Drains, state.Available - 1, state.Occupancy - 1));
            if (state.Drains > 0 && state.Occupancy < capacity)
                pending.Enqueue((state.Fills, state.Drains - 1, state.Available + 1, state.Occupancy + 1));
        }

        return false;
    }

    private static OrderDemand Demand(
        OrderType type,
        params (string Shape, LiquidMark Liquid, int Count)[] items)
    {
        var counts = new Dictionary<JarType, int>();
        foreach (var (shape, liquid, count) in items)
            counts[new JarType(TestData.Shape(shape), liquid)] = count;
        return new OrderDemand(type, counts);
    }
    [Fact]
    public void MatcherSchedulesHelperDrainBeforeDemandFillWhenWorkbenchStartsWithoutLiquid()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0));

        // The order's Fill consumes the only workbench liquid, while the helper Drain
        // must happen first to create that liquid. Both jars enter the main workbench
        // through the same route boundary and compete for its two physical slots.
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方", LiquidMark.Yang));

        var target = new JarType(TestData.Shape("圆"), LiquidMark.Yang);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [target] = 1 });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPathLegacy(world, demand, rules);
        var quantity = ModelPlanner.FindBestMatchingPathByQuantity(
            world, demand, rules, out var quantityMetrics);

        Assert.Equal(selected?.Signature, quantity?.Signature);
        Assert.Equal(selected?.PredictedCost(world), quantity?.PredictedCost(world));
        Assert.True(quantityMetrics.VisitedNodes > 0);

        Assert.NotNull(selected);
        Assert.True(selected!.Matches(world));
        Assert.True(selected.MatchesOrder(demand));
        Assert.Contains(selected.Jars, lineage => lineage.IsHelper);
        Assert.Contains(selected.Jars, lineage =>
            !lineage.IsHelper &&
            lineage.OperationKind == WorkbenchOperationKind.Fill &&
            lineage.TargetType == target);
        Assert.NotEqual(int.MaxValue, selected.PredictedCost(world));
    }

    [Fact]
    public void LiquidSchedulerAppliesDrainTransitionBeforeBlockedFillTransition()
    {
        var helperSource = new JarType(new JarTypeId(20), LiquidMark.Yang);
        var helperTarget = new JarType(new JarTypeId(20), LiquidMark.Empty);
        var demandSource = new JarType(new JarTypeId(10), LiquidMark.Empty);
        var demandTarget = new JarType(new JarTypeId(10), LiquidMark.Yang);
        var operations = new[]
        {
            new ModelJarLineage(
                ModelState.Resource,
                demandSource,
                ModelState.Main,
                demandTarget,
                WorkbenchOperationKind.Fill,
                1,
                1),
            new ModelJarLineage(
                ModelState.Resource,
                helperSource,
                ModelState.Main,
                helperTarget,
                WorkbenchOperationKind.Drain,
                0,
                -1,
                IsHelper: true),
        };

        var canSchedule = ModelWorkbenchLiquidScheduler.TrySchedule(
            operations,
            initialAvailable: 0,
            initialOccupancy: 0,
            capacity: 1,
            out var ordered,
            out var finalAvailable);

        Assert.True(canSchedule);
        Assert.Equal(2, ordered.Count);
        Assert.Equal(WorkbenchOperationKind.Drain, ordered[0].OperationKind);
        Assert.Equal(WorkbenchOperationKind.Fill, ordered[1].OperationKind);
        Assert.Equal(0, finalAvailable);
    }

}

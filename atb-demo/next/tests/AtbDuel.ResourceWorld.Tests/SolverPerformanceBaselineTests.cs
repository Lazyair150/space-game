using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 可重复的性能观测，不对耗时设 CI 阈值。
/// 每个场景固定规则空间与库存，只测新旧匹配器本身。
/// </summary>
public sealed class SolverPerformanceBaselineTests(ITestOutputHelper output)
{
    private const int WarmupIterations = 2;
    private const int MeasurementIterations = 15;

    [Fact]
    public void CompareLegacyAndQuantitySolverAcrossRepresentativeScenarios()
    {
        var scenarios = new[]
        {
            BuildNineJarScenario(OrderType.A),
            BuildNineJarScenario(OrderType.B),
            BuildHelperDrainFillScenario(),
            BuildMainHelperToSecondaryScenario(),
            BuildMixedLiquidScenario(),
        };

        foreach (var scenario in scenarios)
            Measure(scenario);
    }

    private void Measure((string Name, World World, OrderDemand Demand) scenario)
    {
        var rules = ModelPlanner.BuildRuleSpace(scenario.World, scenario.Demand);

        // 预热 JIT 和两条代码路径；预热阶段同样验证路径等价。
        for (var index = 0; index < WarmupIterations; index++)
            AssertEquivalent(scenario.World, scenario.Demand, rules);

        var legacyTimes = new long[MeasurementIterations];
        var quantityTimes = new long[MeasurementIterations];
        long legacyAllocated = 0;
        long quantityAllocated = 0;
        ModelFeasibilitySearchMetrics legacyMetrics = new(0, 0, 0, 0, 0, 0);
        ModelFeasibilitySearchMetrics quantityMetrics = new(0, 0, 0, 0, 0, 0);

        for (var index = 0; index < MeasurementIterations; index++)
        {
            ModelFeasibilityPath? legacy;
            ModelFeasibilityPath? quantity;

            // Alternate execution order to reduce systematic first/second-run bias.
            if (index % 2 == 0)
            {
                legacy = MeasureLegacy(scenario, rules, legacyTimes, index,
                    ref legacyAllocated, out legacyMetrics);
                quantity = MeasureQuantity(scenario, rules, quantityTimes, index,
                    ref quantityAllocated, out quantityMetrics);
            }
            else
            {
                quantity = MeasureQuantity(scenario, rules, quantityTimes, index,
                    ref quantityAllocated, out quantityMetrics);
                legacy = MeasureLegacy(scenario, rules, legacyTimes, index,
                    ref legacyAllocated, out legacyMetrics);
            }

            Assert.True(legacy is not null, $"{scenario.Name}: legacy matcher returned no complete path.");
            Assert.True(quantity is not null, $"{scenario.Name}: quantity solver returned no complete path.");
            Assert.True(legacyMetrics.CompleteCandidates > 0,
                $"{scenario.Name}: legacy matcher did not evaluate a complete candidate.");
            Assert.True(quantityMetrics.CompleteCandidates > 0,
                $"{scenario.Name}: quantity solver did not evaluate a complete candidate.");
            Assert.Equal(legacy!.Signature, quantity!.Signature);
            Assert.Equal(
                legacy.PredictedCost(scenario.World),
                quantity.PredictedCost(scenario.World));
        }

        var legacyMedian = MedianMilliseconds(legacyTimes);
        var quantityMedian = MedianMilliseconds(quantityTimes);
        var legacyNodes = legacyMetrics.VisitedNodes;
        var quantityNodes = quantityMetrics.VisitedNodes;

        output.WriteLine(
            $"{scenario.Name}: " +
            $"legacy median={legacyMedian:F3} ms, nodes={legacyNodes}, " +
            $"alloc/sample={legacyAllocated / MeasurementIterations:N0} B, " +
            $"pruned={legacyMetrics.TotalPruned}, complete={legacyMetrics.CompleteCandidates}");
        output.WriteLine(
            $"{scenario.Name}: " +
            $"quantity median={quantityMedian:F3} ms, nodes={quantityNodes}, " +
            $"alloc/sample={quantityAllocated / MeasurementIterations:N0} B, " +
            $"pruned={quantityMetrics.TotalPruned}, complete={quantityMetrics.CompleteCandidates}");
        output.WriteLine(
            $"{scenario.Name}: node ratio={(legacyNodes == 0 ? 0 : (double)quantityNodes / legacyNodes):F3}, " +
            $"time ratio={(legacyMedian == 0 ? 0 : quantityMedian / legacyMedian):F3}");
    }

    private static ModelFeasibilityPath? MeasureLegacy(
        (string Name, World World, OrderDemand Demand) scenario,
        ModelFeasibilityRuleSpace rules,
        long[] times,
        int index,
        ref long allocated,
        out ModelFeasibilitySearchMetrics metrics)
    {
        var beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var result = ModelPlanner.FindBestMatchingPathLegacy(
            scenario.World, scenario.Demand, rules, out metrics);
        times[index] = Stopwatch.GetTimestamp() - start;
        allocated += GC.GetAllocatedBytesForCurrentThread() - beforeAllocation;
        return result;
    }

    private static ModelFeasibilityPath? MeasureQuantity(
        (string Name, World World, OrderDemand Demand) scenario,
        ModelFeasibilityRuleSpace rules,
        long[] times,
        int index,
        ref long allocated,
        out ModelFeasibilitySearchMetrics metrics)
    {
        var beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var result = ModelPlanner.FindBestMatchingPathByQuantity(
            scenario.World, scenario.Demand, rules, out metrics);
        times[index] = Stopwatch.GetTimestamp() - start;
        allocated += GC.GetAllocatedBytesForCurrentThread() - beforeAllocation;
        return result;
    }

    private static void AssertEquivalent(
        World world,
        OrderDemand demand,
        ModelFeasibilityRuleSpace rules)
    {
        var legacy = ModelPlanner.FindBestMatchingPathLegacy(world, demand, rules);
        var quantity = ModelPlanner.FindBestMatchingPathByQuantity(world, demand, rules, out _);
        Assert.Equal(legacy?.Signature, quantity?.Signature);
        Assert.Equal(legacy?.PredictedCost(world), quantity?.PredictedCost(world));
    }

    private static double MedianMilliseconds(long[] timestampSamples)
    {
        var ordered = timestampSamples
            .Select(ticks => Stopwatch.GetElapsedTime(ticks))
            .Select(elapsed => elapsed.TotalMilliseconds)
            .OrderBy(value => value)
            .ToArray();
        return ordered[ordered.Length / 2];
    }

    private static (string Name, World World, OrderDemand Demand) BuildNineJarScenario(OrderType type)
    {
        var template = Assert.Single(OrderLibrary.Templates, item => item.Id == "H1-02");
        var demand = template.ToDemand(type);
        var configuredShapes = new[] { "圆", "方", "三角", "长" }
            .Select(TestData.Shape)
            .ToArray();
        // H1-02 has five Yin-filled Triangle/Long jars and four Empty
        // Circle/Square jars. Filling requires the target shape to be a main
        // type, while Empty jars can be delivered directly from Resource.
        // Keep the two filled target shapes as main types; the two empty-only
        // shapes remain reshape targets. This makes the nine-jar A route
        // feasible without violating the two-main-type Workbench invariant.
        var mainShapes = new[] { TestData.Shape("三角"), TestData.Shape("长") };
        var extraShapes = new[] { TestData.Shape("圆"), TestData.Shape("方") };
        var main = new Workbench(
            jarCapacity: 10,
            liquidCapacity: 10,
            mainShapes: mainShapes,
            extraShapes: extraShapes,
            acceptedLiquids: new[] { LiquidMark.Yin },
            storedLiquidType: LiquidMark.Yin,
            storedLiquidCount: 9);
        var secondary = new Workbench(
            jarCapacity: 10,
            liquidCapacity: 10,
            mainShapes: mainShapes,
            extraShapes: extraShapes,
            acceptedLiquids: new[] { LiquidMark.Yin },
            storedLiquidType: LiquidMark.Yin,
            storedLiquidCount: 0);
        var world = new World(main, secondary);

        // 九只需求 Jar 从资源区以空 Jar 进入路线，必须经过真实 Fill；
        // B 路线同时具备主/从工作台候选，由求解器比较路线代价。
        foreach (var (target, count) in demand.Counts)
        for (var copy = 0; copy < count; copy++)
            world.Resource.AddJar(TestData.Jar(target.Shape.Value, LiquidMark.Empty));

        return ($"nine-jar-{type}", world, demand);
    }

    private static (string Name, World World, OrderDemand Demand) BuildHelperDrainFillScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0));
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方", LiquidMark.Yang));

        var target = new JarType(TestData.Shape("圆"), LiquidMark.Yang);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [target] = 1 });
        return ("helper-drain-before-fill", world, demand);
    }

    private static (string Name, World World, OrderDemand Demand) BuildMainHelperToSecondaryScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0));
        world.Main.AddJar(TestData.Jar("长"));
        world.Main.AddJar(TestData.Jar("方", LiquidMark.Yang));

        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1,
            });
        return ("main-helper-drain-to-secondary-fill", world, demand);
    }

    private static (string Name, World World, OrderDemand Demand) BuildMixedLiquidScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 3, liquidCapacity: 2, storedLiquidCount: 1),
            TestData.Secondary(jarCapacity: 2, liquidCapacity: 2, storedLiquidCount: 0));
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Resource.AddJar(TestData.Jar("方"));
        world.Resource.AddJar(TestData.Jar("三角", LiquidMark.Yang));
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int>
            {
                [new JarType(TestData.Shape("圆"), LiquidMark.Yang)] = 1,
                [new JarType(TestData.Shape("方"), LiquidMark.Yang)] = 1,
            });
        return ("mixed-liquid-and-helper", world, demand);
    }
}

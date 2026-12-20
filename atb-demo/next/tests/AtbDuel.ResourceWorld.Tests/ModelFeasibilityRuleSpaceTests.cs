using System;
using System.Linq;
using System.Collections.Generic;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using AtbDuel.ResourceWorld.Core.Solving.Model;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ModelFeasibilityRuleSpaceTests
{
    [Theory]
    [InlineData("H1-02", 0)]
    [InlineData("H1-02", 1)]
    [InlineData("H1-01", 0)]
    [InlineData("H1-01", 1)]
    public void RuleSpaceKeepsLargeDemandAsPerJarFactorsInsteadOfCartesianPaths(
        string templateId,
        int typeValue)
    {
        var type = (OrderType)typeValue;
        var template = Assert.Single(OrderLibrary.Templates, item => item.Id == templateId);
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));

        var rules = ModelPlanner.BuildRuleSpace(world, template.ToDemand(type));

        Assert.True(rules.IsStructurallyFeasible, rules.Rejection);
        Assert.Equal(template.Total, rules.RequiredJarCount);
        Assert.Equal(type == OrderType.A ? 1 : 2, rules.Workbenches.Count);
        Assert.Equal(template.ToDemand(type).Counts.Count, rules.DemandGroups.Count);
        Assert.All(rules.DemandGroups, group =>
        {
            Assert.True(group.Count > 0);
            Assert.NotEmpty(group.Alternatives);
            Assert.All(group.Alternatives, option => Assert.False(option.IsHelper));
        });
        Assert.All(rules.Workbenches, bench =>
        {
            Assert.True(bench.MaximumHelperCount >= 0);
            Assert.NotEmpty(bench.HelperDrainAlternatives);
            Assert.All(bench.HelperDrainAlternatives, helper =>
            {
                Assert.True(helper.IsHelper);
                Assert.Equal(WorkbenchOperationKind.Drain, helper.OperationKind);
            });
        });

        // 因子空间的规模是各组单 Jar 选项之和，而不是每只 Jar 选项数的乘积。
        var factorCount = rules.DemandGroups.Sum(group => group.Alternatives.Count) +
                          rules.Workbenches.Sum(bench => bench.HelperDrainAlternatives.Count);
        Assert.True(factorCount < 10_000);
    }

    [Fact]
    public void RuleSpaceDoesNotDependOnCurrentJarOrBulkLiquidInventory()
    {
        var emptyWorld = new World(
            TestData.MainWorkbench(jarCapacity: 6, liquidCapacity: 6, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 6, liquidCapacity: 6, storedLiquidCount: 0));
        var stockedWorld = new World(
            TestData.MainWorkbench(jarCapacity: 6, liquidCapacity: 6, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 6, liquidCapacity: 6, storedLiquidCount: 0));
        stockedWorld.Resource.AddJar(TestData.Jar("圆"));
        stockedWorld.Main.AddJar(TestData.Jar("方", LiquidMark.Yang));
        Assert.True(stockedWorld.Resource.TryAddLiquid(LiquidMark.Yang, 3));

        var demand = OrderLibrary.Templates.Single(item => item.Id == "H1-02").ToDemand(OrderType.B);
        var emptyRules = ModelPlanner.BuildRuleSpace(emptyWorld, demand);
        var stockedRules = ModelPlanner.BuildRuleSpace(stockedWorld, demand);

        Assert.Equal(emptyRules.RequiredJarCount, stockedRules.RequiredJarCount);
        Assert.Equal(emptyRules.DemandGroups.Count, stockedRules.DemandGroups.Count);
        for (var index = 0; index < emptyRules.DemandGroups.Count; index++)
        {
            var expected = emptyRules.DemandGroups[index];
            var actual = stockedRules.DemandGroups[index];
            Assert.Equal(expected.Target, actual.Target);
            Assert.Equal(expected.Count, actual.Count);
            Assert.Equal(
                expected.Alternatives.Select(item => item.ToString()),
                actual.Alternatives.Select(item => item.ToString()));
        }

        Assert.Equal(
            emptyRules.Workbenches.Select(bench => bench.HelperDrainAlternatives.Count),
            stockedRules.Workbenches.Select(bench => bench.HelperDrainAlternatives.Count));
    }
    [Fact]
    public void RuleSpaceRemainsInventoryIndependentForEveryBuiltInTemplateAndRoute()
    {
        foreach (var template in OrderLibrary.Templates)
        foreach (var type in new[] { OrderType.A, OrderType.B })
        {
            var emptyWorld = new World(
                TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
                TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));
            var stockedWorld = new World(
                TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
                TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));

            stockedWorld.Resource.AddJar(TestData.Jar("圆"));
            stockedWorld.Resource.AddJar(TestData.Jar("方", LiquidMark.Yang));
            stockedWorld.Main.AddJar(TestData.Jar("三角"));
            stockedWorld.Main.AddJar(TestData.Jar("长", LiquidMark.Yang));
            stockedWorld.Secondary.AddJar(TestData.Jar("圆", LiquidMark.Yang));
            Assert.True(stockedWorld.Resource.TryAddLiquid(LiquidMark.Yang, 3));
            Assert.True(stockedWorld.Main.TryAddLiquid(LiquidMark.Yang, 2));
            Assert.True(stockedWorld.Secondary.TryAddLiquid(LiquidMark.Yang, 1));

            var demand = template.ToDemand(type);
            var emptyRules = ModelPlanner.BuildRuleSpace(emptyWorld, demand);
            var stockedRules = ModelPlanner.BuildRuleSpace(stockedWorld, demand);

            Assert.Equal(emptyRules.IsStructurallyFeasible, stockedRules.IsStructurallyFeasible);
            Assert.Equal(emptyRules.FinalWorkbenchZone, stockedRules.FinalWorkbenchZone);
            Assert.Equal(emptyRules.RequiredJarCount, stockedRules.RequiredJarCount);
            Assert.Equal(emptyRules.DemandGroups.Count, stockedRules.DemandGroups.Count);
            for (var index = 0; index < emptyRules.DemandGroups.Count; index++)
            {
                var expected = emptyRules.DemandGroups[index];
                var actual = stockedRules.DemandGroups[index];
                Assert.Equal(expected.Target, actual.Target);
                Assert.Equal(expected.Count, actual.Count);
                Assert.Equal(
                    expected.Alternatives.Select(item => item.ToString()),
                    actual.Alternatives.Select(item => item.ToString()));
            }

            Assert.Equal(emptyRules.Workbenches.Count, stockedRules.Workbenches.Count);
            for (var index = 0; index < emptyRules.Workbenches.Count; index++)
            {
                var expected = emptyRules.Workbenches[index];
                var actual = stockedRules.Workbenches[index];
                Assert.Equal(expected.Zone, actual.Zone);
                Assert.Equal(expected.JarCapacity, actual.JarCapacity);
                Assert.Equal(expected.LiquidCapacity, actual.LiquidCapacity);
                Assert.Equal(expected.StoredLiquidType, actual.StoredLiquidType);
                Assert.Equal(expected.AcceptedLiquids.OrderBy(item => item),
                    actual.AcceptedLiquids.OrderBy(item => item));
                Assert.Equal(
                    expected.HelperDrainAlternatives.Select(item => item.ToString()),
                    actual.HelperDrainAlternatives.Select(item => item.ToString()));
            }
        }
    }


    [Fact]
    public void RuleSpaceUsesConfiguredNumericTypeCatalogInsteadOfClosedShapeEnum()
    {
        var configuredTypes = new[]
        {
            new ShapeId(101),
            new ShapeId(102),
            new ShapeId(103),
            new ShapeId(104),
            new ShapeId(105),
        };
        var main = new Workbench(
            jarCapacity: 8,
            liquidCapacity: 8,
            mainShapes: configuredTypes.Take(2),
            extraShapes: configuredTypes.Skip(2),
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0);
        var secondary = new Workbench(
            jarCapacity: 8,
            liquidCapacity: 8,
            mainShapes: new[] { new ShapeId(201) },
            extraShapes: new[] { new ShapeId(202), new ShapeId(203) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0);
        var world = new World(main, secondary, new[] { new ShapeId(301) });
        var target = new JarType(new ShapeId(105), LiquidMark.Empty);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [target] = 1 });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);

        Assert.True(rules.IsStructurallyFeasible, rules.Rejection);
        var group = Assert.Single(rules.DemandGroups);
        Assert.Contains(group.Alternatives, option =>
            option.SourceType.Shape.Id == 101 &&
            option.OperationZone == ModelState.Main &&
            option.TargetType == target);
        var helperRules = rules.Workbenches.Single().HelperDrainAlternatives;
        Assert.Equal(2, helperRules.Count); // Resource 与 Main 两种来源区域
        Assert.All(helperRules, helper =>
        {
            Assert.Equal(0, helper.SourceType.Shape.Id); // 0 是“任意类型”的符号哨兵
            Assert.Equal(LiquidMark.Yang, helper.SourceType.Liquid);
            Assert.Equal(WorkbenchOperationKind.Drain, helper.OperationKind);
        });

        // 从台配置声明的 201 号类型也是世界已知类型；A 路线主台可按其规则接收非主类型来源。
        var mainTarget = new JarType(new ShapeId(101), LiquidMark.Empty);
        var mainDemand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [mainTarget] = 1 });
        var mainRules = ModelPlanner.BuildRuleSpace(world, mainDemand);
        Assert.Contains(
            Assert.Single(mainRules.DemandGroups).Alternatives,
            option => option.SourceType.Shape.Id == 201 &&
                      option.OperationZone == ModelState.Main &&
                      option.TargetType == mainTarget);
        Assert.Contains(
            Assert.Single(mainRules.DemandGroups).Alternatives,
            option => option.SourceType.Shape.Id == 301 &&
                      option.OperationZone == ModelState.Main &&
                      option.TargetType == mainTarget);
        Assert.Contains(new JarTypeId(301), world.KnownJarTypeIds);
        Assert.Contains(new ShapeId(301), world.KnownShapeIds);
    }


    [Fact]
    public void MatcherBindsTypeAgnosticHelperDrainToAnUncataloguedNumericJarId()
    {
        var main = new Workbench(
            jarCapacity: 2,
            liquidCapacity: 1,
            mainShapes: new[] { new ShapeId(101) },
            extraShapes: new[] { new ShapeId(102) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0);
        var secondary = new Workbench(
            jarCapacity: 2,
            liquidCapacity: 1,
            mainShapes: new[] { new ShapeId(201) },
            extraShapes: new[] { new ShapeId(202) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 0);
        var world = new World(main, secondary);
        world.Resource.AddJar(new Jar(new JarType(new ShapeId(101), LiquidMark.Empty)));
        world.Main.AddJar(new Jar(new JarType(new ShapeId(9999), LiquidMark.Yang)));
        var demandType = new JarType(new ShapeId(101), LiquidMark.Yang);
        var demand = new OrderDemand(
            OrderType.A,
            new Dictionary<JarType, int> { [demandType] = 1 });

        var rules = ModelPlanner.BuildRuleSpace(world, demand);
        var selected = ModelPlanner.FindBestMatchingPath(world, demand, rules);

        Assert.NotNull(selected);
        var helper = Assert.Single(selected!.Jars, item => item.IsHelper);
        Assert.Equal(9999, helper.SourceType.Shape.Id);
        Assert.Equal(LiquidMark.Yang, helper.SourceType.Liquid);
        Assert.Equal(new JarType(new ShapeId(9999), LiquidMark.Empty), helper.TargetType);
    }

    [Fact]
    public void ExecutionAcceptsConcreteSelectedPathWithoutReenumeratingRulePaths()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var target = new JarType(TestData.Shape("方"), LiquidMark.Empty);
        world.Secondary.AddJar(TestData.Jar("方"));
        var demand = new OrderDemand(OrderType.B, new Dictionary<JarType, int> { [target] = 1 });
        var selected = new ModelFeasibilityPath(
            new[]
            {
                new ModelJarLineage(
                    ModelState.Secondary, target, null, null, null, 0, 0),
            },
            ModelState.Secondary);

        var execution = Execution.CreateFromPath(world, demand, selected);
        execution.Run();

        Assert.Equal(ExecutionState.Delivered, execution.State);
        Assert.Equal(1, execution.ActualCost);
    }

    [Fact]
    public void ExecutionRejectsSelectedPathForDifferentOrderDemand()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var selectedType = new JarType(TestData.Shape("方"), LiquidMark.Empty);
        var requestedType = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        world.Secondary.AddJar(TestData.Jar("方"));
        var demand = new OrderDemand(
            OrderType.B,
            new Dictionary<JarType, int> { [requestedType] = 1 });
        var selected = new ModelFeasibilityPath(
            new[]
            {
                new ModelJarLineage(
                    ModelState.Secondary, selectedType, null, null, null, 0, 0),
            },
            ModelState.Secondary);

        Assert.Throws<InvalidOperationException>(() =>
            Execution.CreateFromPath(world, demand, selected));
    }

    [Fact]
    public void InventoryMatcherAgreesWithExhaustiveOracleForRepresentativeSmallWorlds()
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
            var exhaustive = ModelPlanner.Solve(world, demand);
            Assert.True(exhaustive.IsComplete, $"The small-world oracle unexpectedly truncated: {demand.Type}/{demand.TotalJars}.");
            var expected = exhaustive.Paths
                .Where(path => path.Matches(world))
                .OrderBy(path => path.PredictedCost(world))
                .ThenBy(path => path.Signature, StringComparer.Ordinal)
                .FirstOrDefault();
            var rules = ModelPlanner.BuildRuleSpace(world, demand);
            var actual = ModelPlanner.FindBestMatchingPath(world, demand, rules);

            Assert.Equal(expected?.PredictedCost(world), actual?.PredictedCost(world));
            Assert.Equal(expected?.Signature, actual?.Signature);
        }
    }

    private static (World World, OrderDemand Demand) BuildUserScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0));
        world.Secondary.AddJar(TestData.Jar("三角"));
        var demand = new OrderDemand(OrderType.B, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("三角"), LiquidMark.Empty)] = 1,
        });
        return (world, demand);
    }

    private static (World World, OrderDemand Demand) BuildSharedLiquidScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1));
        world.Resource.AddJar(TestData.Jar("圆"));
        Assert.True(world.Resource.TryAddLiquid(LiquidMark.Yang, 1));
        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("圆"), LiquidMark.Yang)] = 1,
        });
        return (world, demand);
    }

    private static (World World, OrderDemand Demand) BuildMainHelperToSecondaryScenario()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 2, liquidCapacity: 1, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 1, liquidCapacity: 1, storedLiquidCount: 0));
        world.Main.AddJar(TestData.Jar("长"));
        world.Main.AddJar(TestData.Jar("方", LiquidMark.Yang));
        var demand = new OrderDemand(OrderType.B, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 1,
        });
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
        var demand = new OrderDemand(OrderType.B, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("长"), LiquidMark.Yang)] = 2,
        });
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
        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [new JarType(TestData.Shape("圆"), LiquidMark.Yang)] = 1,
            [new JarType(TestData.Shape("方"), LiquidMark.Yang)] = 1,
        });
        return (world, demand);
    }

    [Fact]
    public void WorkbenchExposesCanonicalTypeIdCatalogAlongsideLegacyShapeViews()
    {
        var workbench = TestData.MainWorkbench();

        Assert.Equal(
            new[] { new JarTypeId(1), new JarTypeId(2) },
            workbench.MainTypeIds);
        Assert.Equal(
            new[] { new JarTypeId(4) },
            workbench.ExtraTypeIds);
        Assert.Equal(
            workbench.MainShapes.Select(shape => shape.Id),
            workbench.MainTypeIds.Select(typeId => typeId.Value));
        Assert.Equal(
            workbench.ExtraShapes.Select(shape => shape.Id),
            workbench.ExtraTypeIds.Select(typeId => typeId.Value));

        var canonicalWorkbench = new Workbench(
            jarCapacity: 4,
            liquidCapacity: 4,
            mainTypeIds: new[] { new JarTypeId(301), new JarTypeId(302) },
            extraTypeIds: new[] { new JarTypeId(303) },
            acceptedLiquids: new[] { LiquidMark.Yang },
            storedLiquidType: LiquidMark.Yang,
            storedLiquidCount: 2);
        var canonicalWorld = new World(
            canonicalWorkbench,
            secondary: null,
            additionalTypeIds: new[] { new JarTypeId(9999) });

        Assert.Equal(new[] { 301, 302 }, canonicalWorkbench.MainTypeIds.Select(id => id.Value));
        Assert.Equal(new[] { 303 }, canonicalWorkbench.ExtraTypeIds.Select(id => id.Value));
        Assert.Contains(new JarTypeId(9999), canonicalWorld.KnownJarTypeIds);

        var operation = WorkbenchOperation.Reshape(new JarTypeId(303));
        Assert.Equal(new JarTypeId(303), operation.TargetTypeId);
        Assert.Equal(new ShapeId(303), operation.TargetShape);
    }

    [Fact]
    public void BRouteThreeJarMatcherAgreesWithCompleteExhaustiveOracle()
    {
        var random = new Random(20261208);
        var typeIds = new[] { 11, 12, 13 };
        var inventoryLiquids = new[] { LiquidMark.Empty, LiquidMark.Yin, LiquidMark.Yang };

        for (var scenario = 0; scenario < 60; scenario++)
        {
            var storedLiquidType = random.Next(2) == 0 ? LiquidMark.Yin : LiquidMark.Yang;
            var demandLiquids = new[] { LiquidMark.Empty, storedLiquidType };
            var main = new Workbench(
                jarCapacity: 3,
                liquidCapacity: 3,
                mainTypeIds: new[] { new JarTypeId(11), new JarTypeId(12) },
                extraTypeIds: new[] { new JarTypeId(13) },
                acceptedLiquids: new[] { LiquidMark.Yin, LiquidMark.Yang },
                storedLiquidType: storedLiquidType,
                storedLiquidCount: random.Next(0, 3));
            var secondary = new Workbench(
                jarCapacity: 3,
                liquidCapacity: 3,
                mainTypeIds: new[] { new JarTypeId(13) },
                extraTypeIds: new[] { new JarTypeId(11) },
                acceptedLiquids: new[] { LiquidMark.Yin, LiquidMark.Yang },
                storedLiquidType: storedLiquidType,
                storedLiquidCount: random.Next(0, 3));
            var world = new World(main, secondary);

            AddInventory(world.Resource, random.Next(0, 4));
            AddInventory(world.Main, random.Next(0, 3));
            AddInventory(world.Secondary, random.Next(0, 3));
            if (random.Next(2) == 0)
                Assert.True(world.Resource.TryAddLiquid(storedLiquidType, random.Next(1, 3)));
            if (random.Next(2) == 0)
                Assert.True(world.Main.TryAddLiquid(storedLiquidType, 1));
            if (random.Next(2) == 0)
                Assert.True(world.Secondary.TryAddLiquid(storedLiquidType, 1));

            var counts = new Dictionary<JarType, int>();
            for (var copy = 0; copy < 3; copy++)
            {
                var target = new JarType(
                    new JarTypeId(typeIds[random.Next(typeIds.Length)]),
                    demandLiquids[random.Next(demandLiquids.Length)]);
                counts[target] = counts.GetValueOrDefault(target) + 1;
            }
            var demand = new OrderDemand(OrderType.B, counts);

            // 仅将旧枚举器完整返回的场景作为 Oracle；截断结果绝不参与对照。
            var exhaustive = ModelPlanner.Solve(world, demand, maxPaths: 100_000);
            Assert.True(
                exhaustive.IsComplete,
                $"B route oracle truncated in deterministic scenario {scenario}.");
            var expected = exhaustive.Paths
                .Where(path => path.Matches(world))
                .OrderBy(path => path.PredictedCost(world))
                .ThenBy(path => path.Signature, StringComparer.Ordinal)
                .FirstOrDefault();

            var rules = ModelPlanner.BuildRuleSpace(world, demand);
            var actual = ModelPlanner.FindBestMatchingPath(world, demand, rules);

            Assert.Equal(expected?.PredictedCost(world), actual?.PredictedCost(world));
            Assert.Equal(expected?.Signature, actual?.Signature);

            void AddInventory(Zone zone, int count)
            {
                for (var index = 0; index < count; index++)
                {
                    var typeId = typeIds[random.Next(typeIds.Length)];
                    var liquid = inventoryLiquids[random.Next(inventoryLiquids.Length)];
                    zone.AddJar(new Jar(new JarType(new JarTypeId(typeId), liquid)));
                }
            }
        }
    }

    [Fact]
    public void BRouteFourJarMatcherAgreesWithCompleteExhaustiveOracle()
    {
        var random = new Random(20261209);
        var typeIds = new[] { 21, 22, 23 };
        var inventoryLiquids = new[] { LiquidMark.Empty, LiquidMark.Yin, LiquidMark.Yang };

        for (var scenario = 0; scenario < 16; scenario++)
        {
            var storedLiquidType = random.Next(2) == 0 ? LiquidMark.Yin : LiquidMark.Yang;
            var demandLiquids = new[] { LiquidMark.Empty, storedLiquidType };
            var main = new Workbench(
                jarCapacity: 4,
                liquidCapacity: 4,
                mainTypeIds: new[] { new JarTypeId(21), new JarTypeId(22) },
                extraTypeIds: new[] { new JarTypeId(23) },
                acceptedLiquids: new[] { LiquidMark.Yin, LiquidMark.Yang },
                storedLiquidType: storedLiquidType,
                storedLiquidCount: random.Next(0, 3));
            var secondary = new Workbench(
                jarCapacity: 4,
                liquidCapacity: 4,
                mainTypeIds: new[] { new JarTypeId(23) },
                extraTypeIds: new[] { new JarTypeId(21) },
                acceptedLiquids: new[] { LiquidMark.Yin, LiquidMark.Yang },
                storedLiquidType: storedLiquidType,
                storedLiquidCount: random.Next(0, 3));
            var world = new World(main, secondary);

            AddInventory(world.Resource, random.Next(0, 4));
            AddInventory(world.Main, random.Next(0, 3));
            AddInventory(world.Secondary, random.Next(0, 3));
            if (random.Next(2) == 0)
                Assert.True(world.Resource.TryAddLiquid(storedLiquidType, 1));
            if (random.Next(2) == 0)
                Assert.True(world.Main.TryAddLiquid(storedLiquidType, 1));
            if (random.Next(2) == 0)
                Assert.True(world.Secondary.TryAddLiquid(storedLiquidType, 1));

            // Keep four physical demand copies but only two distinct target groups.
            // The unrestricted four-group corpus can exceed the legacy enumerator ceiling;
            // these bounded cases remain a complete, independent Oracle.
            var firstTypeIndex = random.Next(typeIds.Length);
            var secondTypeIndex = (firstTypeIndex + 1 + random.Next(typeIds.Length - 1)) % typeIds.Length;
            var firstTarget = new JarType(
                new JarTypeId(typeIds[firstTypeIndex]),
                demandLiquids[random.Next(demandLiquids.Length)]);
            var secondTarget = new JarType(
                new JarTypeId(typeIds[secondTypeIndex]),
                demandLiquids[random.Next(demandLiquids.Length)]);
            var counts = new Dictionary<JarType, int>
            {
                [firstTarget] = 2,
                [secondTarget] = 2,
            };
            var demand = new OrderDemand(OrderType.B, counts);

            var exhaustive = ModelPlanner.Solve(world, demand, maxPaths: 100_000);
            Assert.True(
                exhaustive.IsComplete,
                $"Four-Jar B route oracle truncated in deterministic scenario {scenario}.");
            var expected = exhaustive.Paths
                .Where(path => path.Matches(world))
                .OrderBy(path => path.PredictedCost(world))
                .ThenBy(path => path.Signature, StringComparer.Ordinal)
                .FirstOrDefault();

            var rules = ModelPlanner.BuildRuleSpace(world, demand);
            var actual = ModelPlanner.FindBestMatchingPath(world, demand, rules);

            Assert.Equal(expected?.PredictedCost(world), actual?.PredictedCost(world));
            Assert.Equal(expected?.Signature, actual?.Signature);

            void AddInventory(Zone zone, int count)
            {
                for (var index = 0; index < count; index++)
                {
                    var typeId = typeIds[random.Next(typeIds.Length)];
                    var liquid = inventoryLiquids[random.Next(inventoryLiquids.Length)];
                    zone.AddJar(new Jar(new JarType(new JarTypeId(typeId), liquid)));
                }
            }
        }
    }

    [Fact]
    public void MatcherHandlesEveryBuiltInTemplateAndTenJarStressWithDirectFinalBenchStock()
    {
        foreach (var template in OrderLibrary.Templates)
        {
            foreach (var type in new[] { OrderType.A, OrderType.B })
            {
                var demand = template.ToDemand(type);
                var world = new World(
                    TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
                    TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));
                var finalZone = type == OrderType.A ? world.Main : world.Secondary;
                foreach (var pair in demand.Counts)
                {
                    for (var index = 0; index < pair.Value; index++)
                        finalZone.AddJar(TestData.Jar(pair.Key.Shape.Value, pair.Key.Liquid));
                }

                var rules = ModelPlanner.BuildRuleSpace(world, demand);
                var selected = ModelPlanner.FindBestMatchingPath(world, demand, rules);

                Assert.NotNull(selected);
                Assert.True(selected!.Matches(world));
                Assert.True(selected.MatchesOrder(demand));
                Assert.Equal(demand.TotalJars, selected.PredictedCost(world));
            }
        }

        var stressWorld = new World(
            TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));
        var round = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        var square = new JarType(TestData.Shape("方"), LiquidMark.Empty);
        var stressDemand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [round] = 5,
            [square] = 5,
        });
        for (var index = 0; index < 5; index++)
        {
            stressWorld.Main.AddJar(TestData.Jar("圆"));
            stressWorld.Main.AddJar(TestData.Jar("方"));
        }

        var stressRules = ModelPlanner.BuildRuleSpace(stressWorld, stressDemand);
        var stressSelected = ModelPlanner.FindBestMatchingPath(stressWorld, stressDemand, stressRules);

        Assert.NotNull(stressSelected);
        Assert.Equal(10, stressSelected!.PredictedCost(stressWorld));
    }

    [Fact]
    public void ExecutionRejectsPathOutsideCurrentWorkbenchRuleSpace()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var sourceType = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        var impossibleTarget = new JarType(TestData.Shape("长"), LiquidMark.Empty);
        world.Resource.AddJar(TestData.Jar("圆"));
        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [impossibleTarget] = 1,
        });
        var selected = new ModelFeasibilityPath(
            new[]
            {
                new ModelJarLineage(
                    ModelState.Resource,
                    sourceType,
                    ModelState.Main,
                    impossibleTarget,
                    WorkbenchOperationKind.Reshape,
                    0,
                    0),
            },
            ModelState.Main);

        Assert.Throws<InvalidOperationException>(() =>
            Execution.CreateFromPath(world, demand, selected));
    }

    [Fact]
    public void DefaultExecutionEntryPointUsesMatcherForTenJarOrder()
    {
        var world = new World(
            TestData.MainWorkbench(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0),
            TestData.Secondary(jarCapacity: 10, liquidCapacity: 10, storedLiquidCount: 0));
        var round = new JarType(TestData.Shape("圆"), LiquidMark.Empty);
        var square = new JarType(TestData.Shape("方"), LiquidMark.Empty);
        var demand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [round] = 5,
            [square] = 5,
        });
        for (var index = 0; index < 5; index++)
        {
            world.Main.AddJar(TestData.Jar("圆"));
            world.Main.AddJar(TestData.Jar("方"));
        }

        var execution = Execution.Create(world, demand);
        execution.Run();

        Assert.Equal(ExecutionState.Delivered, execution.State);
        Assert.Equal(10, execution.ActualCost);
    }

}

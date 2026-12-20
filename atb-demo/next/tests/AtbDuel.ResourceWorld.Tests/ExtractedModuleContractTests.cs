using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 验证从 World/Execution 大类提取出的领域模块的独立契约。
/// 这些模块是等价重构的产物，行为仍由现有集成测试整体保护；
/// 这里补充直接面向新模块入口的断言，防止职责边界回退。
/// </summary>
public sealed class ExtractedModuleContractTests
{
    [Fact]
    public void SealValidatorAcceptsCleanWorld()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.BootstrapAddJar(world.Resource, TestData.Jar("圆"));

        var problems = WorldSealValidator.Validate([world.Resource, world.Main, world.Secondary, world.Order]);

        Assert.Empty(problems);
    }

    [Fact]
    public void SealValidatorReportsUnreleasedReservation()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary(),
            additionalTypeIds: null, resourceAcceptedLiquids: [LiquidMark.Yang]);
        world.BootstrapAddLiquid(world.Resource, LiquidMark.Yang, 3);
        Assert.True(world.Resource.TryReserveLiquid(LiquidMark.Yang, 1, executionId: 7));

        var problems = WorldSealValidator.Validate([world.Resource, world.Main, world.Secondary, world.Order]);

        Assert.Contains(problems, p => p.Contains("预留未释放"));
    }

    [Fact]
    public void SealValidatorReportsPendingQueueEntries()
    {
        var bench = TestData.MainWorkbench();
        var world = new World(bench, TestData.Secondary());
        var source = TestData.Jar("圆");
        world.BootstrapAddJar(world.Resource, source);
        bench.OperationQueue.Enqueue(executionId: 1, WorkbenchOperation.Fill(), source);

        var problems = WorldSealValidator.Validate([world.Resource, world.Main, world.Secondary, world.Order]);

        Assert.Contains(problems, p => p.Contains("队列项尚未清空"));
    }
}

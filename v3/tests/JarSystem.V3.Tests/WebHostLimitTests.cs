using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;
using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// P1 宿主契约（2026-12-15）：
/// 批量入口的单次上界由 V3HostLimits 单一来源约束；
/// 生产器/来源账本使用结构化形状与液性，不依赖展示字符串反解析。
/// </summary>
public sealed class WebHostLimitTests
{
    [Fact]
    public void BatchValidatorsEnforceSingleSourceUpperBounds()
    {
        Assert.True(V3HostLimits.IsValidSimulationCycleCount(1));
        Assert.True(V3HostLimits.IsValidSimulationCycleCount(1000));
        Assert.False(V3HostLimits.IsValidSimulationCycleCount(0));
        Assert.False(V3HostLimits.IsValidSimulationCycleCount(1001));

        Assert.True(V3HostLimits.IsValidSchedulerTickCount(10000));
        Assert.False(V3HostLimits.IsValidSchedulerTickCount(10001));

        Assert.True(V3HostLimits.IsValidRunUntilIdleMaxTicks(10000));
        Assert.False(V3HostLimits.IsValidRunUntilIdleMaxTicks(10001));

        Assert.True(V3HostLimits.IsValidPreviewBatchOrderCount(100));
        Assert.False(V3HostLimits.IsValidPreviewBatchOrderCount(0));
        Assert.False(V3HostLimits.IsValidPreviewBatchOrderCount(101));
    }

    [Fact]
    public void HostLimitSnapshotPublishesTheSameBounds()
    {
        var snapshot = V3HostLimits.Snapshot();

        Assert.Equal(V3HostLimits.MaxSimulationCycles, snapshot.MaxSimulationCycles);
        Assert.Equal(V3HostLimits.MaxSchedulerTicks, snapshot.MaxSchedulerTicks);
        Assert.Equal(V3HostLimits.MaxRunUntilIdleTicks, snapshot.MaxRunUntilIdleTicks);
        Assert.Equal(V3HostLimits.MaxPreviewBatchOrders, snapshot.MaxPreviewBatchOrders);
    }

    [Fact]
    public void ProducerSnapshotCarriesStructuredShapeAndLiquidForDelimiterShapeNames()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog: [new V3ShapeDefinition(41, "甲 · 乙 / 丙", "◆")],
            ResourceJarCapacity: 20,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]));
        var engine = new ResourceSupplyEngine(session.CaptureSnapshot().ShapeCatalog, V3Liquid.Empty, 0);

        var jarProducer = engine.CreateJarProducer("甲 · 乙 / 丙", V3Liquid.Yang, 1, 1, 4, 1);
        var liquidProducer = engine.CreateLiquidProducer(V3Liquid.Yin, 1, 1, 4, 1);

        Assert.Equal(SupplyProducerKind.Jar, jarProducer.Kind);
        Assert.Equal("甲 · 乙 / 丙", jarProducer.Shape);
        Assert.Equal(V3Liquid.Yang, jarProducer.Liquid);
        Assert.Equal("Jar · 甲 · 乙 / 丙 / 阳液", jarProducer.ResourceType);

        Assert.Equal(SupplyProducerKind.Liquid, liquidProducer.Kind);
        Assert.Null(liquidProducer.Shape);
        Assert.Equal(V3Liquid.Yin, liquidProducer.Liquid);
    }

    [Fact]
    public void SourceLedgerKeepsDelimiterShapeNameIntactEndToEnd()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog: [new V3ShapeDefinition(41, "甲 · 乙 / 丙", "◆")],
            ResourceJarCapacity: 20,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]));
        var engine = new ResourceSupplyEngine(session.CaptureSnapshot().ShapeCatalog, V3Liquid.Empty, 0);
        engine.CreateJarProducer("甲 · 乙 / 丙", V3Liquid.Yang, 1, 1, 4, 1);

        engine.AdvanceSupplyCycle(session);
        var ledger = engine.GetSourceLedger(session.CaptureSnapshot());

        var entry = Assert.Single(ledger, item => item.ResourceType == "Jar · 甲 · 乙 / 丙 / 阳液");
        Assert.Equal(1, entry.ProducerDelivered);
        Assert.Equal(1, entry.CurrentStock);
    }
}

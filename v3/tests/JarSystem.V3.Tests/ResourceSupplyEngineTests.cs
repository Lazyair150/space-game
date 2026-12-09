using JarSystem.V3.Contracts;
using JarSystem.V3.Web;
using JarSystem.V3.Runtime;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class ResourceSupplyEngineTests
{
    [Fact]
    public void DefaultJarProducersUseTheActiveWorldShapeCatalog()
    {
        var engine = new ResourceSupplyEngine(
            [
                new V3ShapeDefinition(41, "六边形", "⬡"),
                new V3ShapeDefinition(72, "星形", "✦"),
            ],
            V3Liquid.Empty,
            0);

        var producers = engine.Snapshot().Producers;

        Assert.Contains(producers, item =>
            item.Kind == SupplyProducerKind.Jar && item.ResourceType == "Jar · 六边形 / 空");
        Assert.Contains(producers, item =>
            item.Kind == SupplyProducerKind.Jar && item.ResourceType == "Jar · 星形 / 阴液");
    }

    [Fact]
    public void CustomCatalogProducersDeliverJarTypesAcceptedByTheActiveWorld()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog:
            [
                new V3ShapeDefinition(41, "六边形", "⬡"),
                new V3ShapeDefinition(72, "星形", "✦"),
            ],
            ResourceJarCapacity: 20,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]));
        var engine = new ResourceSupplyEngine(
            session.CaptureSnapshot().ShapeCatalog,
            V3Liquid.Empty,
            0);

        for (var cycle = 0; cycle < 5; cycle++)
            engine.AdvanceSupplyCycle(session);

        var jars = session.CaptureSnapshot().Zones
            .Single(zone => zone.Zone == V3Zone.Resource)
            .Jars;

        Assert.Contains(jars, jar => jar.Type.Shape == "六边形" && jar.Type.Liquid == V3Liquid.Empty);
        Assert.Contains(jars, jar => jar.Type.Shape == "星形" && jar.Type.Liquid == V3Liquid.Yin);
    }

    [Fact]
    public void ProducersCanBeCreatedConfiguredAndDeletedWhenBufferIsEmpty()
    {
        var engine = new ResourceSupplyEngine(
            [new V3ShapeDefinition(41, "六边形", "⬡"), new V3ShapeDefinition(72, "星形", "✦")],
            V3Liquid.Empty, 0);

        var jar = engine.CreateJarProducer("星形", V3Liquid.Yang, 3, 2, 12, 2);
        var liquid = engine.CreateLiquidProducer(V3Liquid.Yang, 4, 5, 20, 3);

        Assert.Equal(SupplyProducerKind.Jar, jar.Kind);
        Assert.Equal("Jar · 星形 / 阳液", jar.ResourceType);
        Assert.Equal(SupplyProducerKind.Liquid, liquid.Kind);
        Assert.Equal("Liquid · 阳液", liquid.ResourceType);

        var updated = engine.UpdateProducer(jar.ProducerId, "星形", V3Liquid.Yang, 5, 4, 16, 4);
        Assert.Equal(5, updated.UnitsPerInterval);
        Assert.Equal(4, updated.IntervalCycles);
        Assert.Equal(16, updated.BufferCapacity);
        Assert.Equal(4, updated.DeliveryRate);

        engine.DeleteProducer(jar.ProducerId);
        Assert.DoesNotContain(engine.Snapshot().Producers, item => item.ProducerId == jar.ProducerId);
    }

    [Fact]
    public void ProducerCannotChangeResourceTypeOrBeDeletedWhileOldProductsRemainBuffered()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog:
            [
                new V3ShapeDefinition(41, "六边形", "⬡"),
                new V3ShapeDefinition(72, "星形", "✦"),
            ],
            ResourceJarCapacity: 100,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]));
        var engine = new ResourceSupplyEngine(session.CaptureSnapshot().ShapeCatalog, V3Liquid.Empty, 0);
        var producer = engine.CreateJarProducer("六边形", V3Liquid.Empty, 3, 1, 10, 1);

        engine.AdvanceSupplyCycle(session);

        Assert.True(producer.Buffered == 0);
        var current = Assert.Single(engine.Snapshot().Producers, item => item.ProducerId == producer.ProducerId);
        Assert.Equal(2, current.Buffered);
        Assert.Throws<InvalidOperationException>(() =>
            engine.UpdateProducer(producer.ProducerId, "星形", V3Liquid.Empty, 3, 1, 10, 1));
        Assert.Throws<InvalidOperationException>(() => engine.DeleteProducer(producer.ProducerId));

        var unchangedType = engine.UpdateProducer(
            producer.ProducerId, "六边形", V3Liquid.Empty, 2, 2, 10, 1);
        Assert.Equal(2, unchangedType.Buffered);
        Assert.Equal("Jar · 六边形 / 空", unchangedType.ResourceType);
    }

    [Fact]
    public void MissingProducerHasAStableNotFoundExceptionForEveryMutationEntryPoint()
    {
        var engine = new ResourceSupplyEngine(
            [new V3ShapeDefinition(41, "六边形", "⬡")], V3Liquid.Empty, 0);

        Assert.Throws<SupplyProducerNotFoundException>(() =>
            engine.UpdateProducer("missing", "六边形", V3Liquid.Empty, 1, 1, 8, 1));
        Assert.Throws<SupplyProducerNotFoundException>(() =>
            engine.DeleteProducer("missing"));
        Assert.Throws<SupplyProducerNotFoundException>(() =>
            engine.SetPaused("missing", true));
        Assert.Throws<SupplyProducerNotFoundException>(() =>
            engine.SetRate("missing", 1, 1));
    }

    [Fact]
    public void UpdatingJarProducerRejectsUndefinedLiquidEnumValues()
    {
        var engine = new ResourceSupplyEngine(
            [new V3ShapeDefinition(41, "六边形", "⬡")], V3Liquid.Empty, 0);
        var producer = engine.CreateJarProducer("六边形", V3Liquid.Empty, 1, 1, 8, 1);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.UpdateProducer(
                producer.ProducerId,
                "六边形",
                (V3Liquid)999,
                unitsPerInterval: 1,
                intervalCycles: 1,
                bufferCapacity: 8,
                deliveryRate: 1));

        var unchanged = Assert.Single(
            engine.Snapshot().Producers,
            item => item.ProducerId == producer.ProducerId);
        Assert.Equal("Jar · 六边形 / 空", unchanged.ResourceType);
    }

    [Fact]
    public void ProducerRejectsShapesOutsideTheActiveCatalog()
    {
        var engine = new ResourceSupplyEngine(
            [new V3ShapeDefinition(41, "六边形", "⬡")], V3Liquid.Empty, 0);

        Assert.Throws<ArgumentException>(() =>
            engine.CreateJarProducer("圆", V3Liquid.Empty, 1, 1, 8, 1));
    }

    [Fact]
    public void ProducerRatesUseIntegerAccumulationAndDeliverThroughRuntime()
    {
        using var host = new V3SessionDispatcher();

        for (var cycle = 0; cycle < 5; cycle++)
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));

        var snapshot = host.InvokeSupply((_, supply) => supply.Snapshot());
        var circle = Assert.Single(snapshot.Producers, item => item.ProducerId == "jar-circle-empty");
        var triangle = Assert.Single(snapshot.Producers, item => item.ProducerId == "jar-triangle-yin");
        var yin = Assert.Single(snapshot.Producers, item => item.ProducerId == "liquid-yin");

        Assert.Equal(1, circle.ProducedTotal);
        Assert.Equal(1, circle.DeliveredTotal);
        Assert.Equal(2, triangle.ProducedTotal);
        Assert.Equal(2, triangle.DeliveredTotal);
        Assert.Equal(2, yin.ProducedTotal);
        Assert.Equal(2, yin.DeliveredTotal);
        Assert.Equal(5, snapshot.SimulationCycle);
        var yinDeliveries = snapshot.RecentDeliveries
            .Where(item => item.ProducerId == "liquid-yin")
            .ToArray();
        Assert.Equal(2, yinDeliveries.Sum(item => item.Count));
        Assert.All(yinDeliveries, item => Assert.True(item.CommitId > 0));
    }

    [Fact]
    public void RateChangePreservesNormalizedAccumulatorProgress()
    {
        using var host = new V3SessionDispatcher();

        host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));
        var changed = host.InvokeSupply((_, supply) =>
            supply.SetRate("jar-circle-empty", unitsPerInterval: 1, intervalCycles: 6));
        Assert.Equal(2, changed.Accumulator);

        for (var cycle = 0; cycle < 4; cycle++)
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));

        var producer = Assert.Single(
            host.InvokeSupply((_, supply) => supply.Snapshot()).Producers,
            item => item.ProducerId == "jar-circle-empty");
        Assert.Equal(1, producer.ProducedTotal);
        Assert.Equal(1, producer.DeliveredTotal);
    }

    [Fact]
    public void ProducerAccumulatorUsesWideIntermediateForLargeValidRates()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ResourceJarCapacity: 10,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]));
        var engine = new ResourceSupplyEngine(
            session.CaptureSnapshot().ShapeCatalog,
            V3Liquid.Empty,
            0);
        var producer = engine.CreateJarProducer(
            "圆", V3Liquid.Empty,
            unitsPerInterval: 1_500_000_000,
            intervalCycles: 2_000_000_000,
            bufferCapacity: 1,
            deliveryRate: 1);

        engine.AdvanceSupplyCycle(session);
        engine.AdvanceSupplyCycle(session);

        var result = Assert.Single(engine.Snapshot().Producers, item => item.ProducerId == producer.ProducerId);
        Assert.Equal(1, result.ProducedTotal);
        Assert.Equal(1, result.DeliveredTotal);
        Assert.Equal(1_000_000_000, result.Accumulator);
    }

    [Fact]
    public void ProducerReportsBackpressureWhenProductionExceedsBufferThroughput()
    {
        using var host = new V3SessionDispatcher();

        host.InvokeSupply((_, supply) =>
            supply.SetRate("jar-circle-empty", unitsPerInterval: 5, intervalCycles: 1));
        for (var cycle = 0; cycle < 3; cycle++)
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));

        var producer = Assert.Single(
            host.InvokeSupply((_, supply) => supply.Snapshot()).Producers,
            item => item.ProducerId == "jar-circle-empty");

        Assert.Equal(SupplyProducerStatus.Backpressured, producer.Status);
        Assert.Equal(10, producer.ProducedTotal);
        Assert.Equal(3, producer.DeliveredTotal);
        Assert.Equal(5, producer.BlockedTotal);
        Assert.Equal(7, producer.Buffered);
        Assert.True(producer.Buffered <= producer.BufferCapacity);
    }

    [Fact]
    public void SchedulerTicksDoNotAdvanceSupplyProduction()
    {
        using var host = new V3SessionDispatcher();

        host.Invoke(session => session.AdvanceTicks(7));

        var supply = host.InvokeSupply((_, engine) => engine.Snapshot());
        Assert.Equal(0, supply.SimulationCycle);
        Assert.All(supply.Producers, producer => Assert.Equal(0, producer.ProducedTotal));
    }

    [Fact]
    public void PausedProducerDoesNotAccumulateAndJarIdentitiesRemainUnique()
    {
        using var host = new V3SessionDispatcher();

        host.InvokeSupply((_, supply) => supply.SetPaused("jar-circle-empty", true));
        for (var cycle = 0; cycle < 6; cycle++)
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));

        var paused = host.InvokeSupply((_, supply) => supply.Snapshot());
        var pausedCircle = Assert.Single(paused.Producers, item => item.ProducerId == "jar-circle-empty");
        Assert.Equal(0, pausedCircle.ProducedTotal);
        Assert.Equal(0, pausedCircle.Accumulator);

        host.InvokeSupply((_, supply) => supply.SetPaused("jar-circle-empty", false));
        for (var cycle = 0; cycle < 6; cycle++)
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));

        var jars = host.Invoke(session => session.CaptureSnapshot().Zones
            .Single(zone => zone.Zone == V3Zone.Resource)
            .Jars
            .Where(jar => jar.Type.Shape == "圆")
            .Select(jar => jar.Id.Value)
            .ToArray());

        Assert.Equal(2, jars.Length);
        Assert.Equal(2, jars.Distinct().Count());
    }

    [Fact]
    public void SourceLedgerSeparatesInitialProducerAndManualInjectionCounts()
    {
        using var host = new V3SessionDispatcher();

        var ledger = host.InvokeSupply((session, supply) =>
        {
            for (var cycle = 0; cycle < 5; cycle++)
                supply.AdvanceSupplyCycle(session);

            var jarType = new V3JarType("圆", V3Liquid.Empty);
            var jarResult = session.AddJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                jarType,
                out _);
            Assert.True(jarResult.Accepted);
            supply.RecordManualJarInjection(jarType);

            var liquidResult = session.AddLiquid(
                V3ResourceAddress.InZone(V3Zone.Resource),
                V3Liquid.Yin,
                3);
            Assert.True(liquidResult.Accepted);
            supply.RecordManualLiquidInjection(V3Liquid.Yin, 3);

            return supply.GetSourceLedger(session.CaptureSnapshot());
        });

        var jars = Assert.Single(ledger, item => item.ResourceType == "Jar · 圆 / 空");
        Assert.Equal(0, jars.InitialStock);
        Assert.Equal(1, jars.ProducerDelivered);
        Assert.Equal(1, jars.ManualInjected);
        Assert.Equal(2, jars.CurrentStock);

        var liquid = Assert.Single(ledger, item => item.ResourceType == "Liquid · 阴液");
        Assert.Equal(6, liquid.InitialStock);
        Assert.Equal(2, liquid.ProducerDelivered);
        Assert.Equal(3, liquid.ManualInjected);
        Assert.Equal(11, liquid.CurrentStock);
    }

    [Fact]
    public void SupplyCycleDoesNotAdvanceSchedulerButCombinedCycleDoes()
    {
        using var host = new V3SessionDispatcher();

        host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session));
        var afterSupplyOnly = host.Invoke(session => session.CaptureSnapshot());
        Assert.Equal(0, afterSupplyOnly.SchedulerTick);

        host.InvokeSupply((session, supply) => supply.AdvanceSimulationCycle(session));
        var afterCombined = host.Invoke(session => session.CaptureSnapshot());
        Assert.Equal(1, afterCombined.SchedulerTick);
    }

    [Fact]
    public void SourceLedgerKeepsProducerDeliveryUnderOriginalTypeAfterProducerTypeChanges()
    {
        using var host = new V3SessionDispatcher();
        var ledger = host.InvokeSupply((session, supply) =>
        {
            for (var cycle = 0; cycle < 5; cycle++)
                supply.AdvanceSupplyCycle(session);
            supply.UpdateProducer("jar-circle-empty", "方", V3Liquid.Empty, 1, 3, 8, 1);
            return supply.GetSourceLedger(session.CaptureSnapshot());
        });
        Assert.Equal(1, Assert.Single(ledger, item => item.ResourceType == "Jar · 圆 / 空").ProducerDelivered);
        Assert.Equal(0, ledger.SingleOrDefault(item => item.ResourceType == "Jar · 方 / 空")?.ProducerDelivered ?? 0);
    }

    [Fact]
    public void SourceLedgerKeepsProducerDeliveryAfterProducerIsDeleted()
    {
        using var host = new V3SessionDispatcher();
        var ledger = host.InvokeSupply((session, supply) =>
        {
            for (var cycle = 0; cycle < 5; cycle++)
                supply.AdvanceSupplyCycle(session);
            supply.DeleteProducer("jar-circle-empty");
            return supply.GetSourceLedger(session.CaptureSnapshot());
        });
        Assert.Equal(1, Assert.Single(ledger, item => item.ResourceType == "Jar · 圆 / 空").ProducerDelivered);
    }

    [Fact]
    public void SetRateAndUpdateProducerPreserveTheSameNormalizedAccumulatorProgress()
    {
        using var setRateHost = new V3SessionDispatcher();
        using var updateHost = new V3SessionDispatcher();
        setRateHost.InvokeSupply((session, supply) =>
        {
            supply.SetRate("jar-circle-empty", 2, 4);
            supply.AdvanceSupplyCycle(session);
            return supply.Snapshot();
        });
        updateHost.InvokeSupply((session, supply) =>
        {
            supply.UpdateProducer("jar-circle-empty", "圆", V3Liquid.Empty, 2, 4, 8, 1);
            supply.AdvanceSupplyCycle(session);
            return supply.Snapshot();
        });
        var setRate = setRateHost.InvokeSupply((_, supply) => supply.SetRate("jar-circle-empty", 1, 6));
        var update = updateHost.InvokeSupply((_, supply) =>
            supply.UpdateProducer("jar-circle-empty", "圆", V3Liquid.Empty, 1, 6, 8, 1));
        Assert.Equal(setRate.Accumulator, update.Accumulator);
        Assert.Equal(3, update.Accumulator);
    }


    [Fact]
    public void SourceLedgerCountsBootstrapResourceJarsAsInitialStock()
    {
        using var host = new V3SessionDispatcher();
        var options = new V3WorldOptions(
            InitialJars: new[]
            {
                new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)),
                new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)),
                new V3InitialJar(V3Zone.Resource, new V3JarType("方", V3Liquid.Yin))
            });
        host.RecreateWorld(options);

        var ledger = host.InvokeSupply((session, supply) =>
            supply.GetSourceLedger(session.CaptureSnapshot()));

        var circle = Assert.Single(ledger, item => item.ResourceType == "Jar · 圆 / 空");
        Assert.Equal(2, circle.InitialStock);
        Assert.Equal(2, circle.CurrentStock);
        var square = Assert.Single(ledger, item => item.ResourceType == "Jar · 方 / 阴液");
        Assert.Equal(1, square.InitialStock);
        Assert.Equal(1, square.CurrentStock);
    }

}

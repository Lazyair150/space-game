using JarSystem.V3.Contracts;
using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class ResourceSupplyEngineTests
{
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
}

using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ResourceZoneBootstrapOptionsTests
{
    [Fact]
    public void SessionAppliesResourceJarCapacityFromBootstrapOptions()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ResourceJarCapacity: 1));

        var first = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _);
        var second = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("方", V3Liquid.Empty),
            out _);

        Assert.True(first.Accepted, first.Message);
        Assert.False(second.Accepted);
        Assert.Equal(V3ErrorCode.Capacity, second.ErrorCode);
        var resource = Assert.Single(session.CaptureSnapshot().Zones, zone => zone.Zone == V3Zone.Resource);
        Assert.Equal(1, resource.JarCapacity);
        Assert.Single(resource.Jars);
    }

    [Fact]
    public void SessionAppliesResourceLiquidCapacityAndAcceptedLiquidSet()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ResourceLiquidCapacity: 3,
            ResourceAcceptedLiquids: [V3Liquid.Yin]));

        var accepted = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yin,
            3);
        var overCapacity = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yin,
            1);
        var rejectedType = session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3Liquid.Yang,
            1);

        Assert.True(accepted.Accepted, accepted.Message);
        Assert.False(overCapacity.Accepted);
        Assert.False(rejectedType.Accepted);

        var resource = Assert.Single(session.CaptureSnapshot().Zones, zone => zone.Zone == V3Zone.Resource);
        Assert.Equal(3, resource.LiquidCapacity);
        Assert.Equal(3, resource.StoredLiquidCount);
        Assert.Equal(3, resource.LiquidStocks!.Single(stock => stock.Type == V3Liquid.Yin).Count);
    }

    [Fact]
    public void ResourceZoneBootstrapDefaultsRemainUnboundedAndAcceptBothLiquidMarks()
    {
        using var session = V3WorldSession.Create();
        var resource = Assert.Single(session.CaptureSnapshot().Zones, zone => zone.Zone == V3Zone.Resource);

        Assert.Equal(int.MaxValue, resource.JarCapacity);
        Assert.Equal(int.MaxValue, resource.LiquidCapacity);
        Assert.True(session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yin, 1).Accepted);
        Assert.True(session.AddLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource), V3Liquid.Yang, 1).Accepted);
    }
}

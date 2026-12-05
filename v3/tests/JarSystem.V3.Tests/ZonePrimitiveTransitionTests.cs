using System;
using JarSystem.V3.Core.Domain;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class ZonePrimitiveTransitionTests
{
    [Fact]
    public void JarTransferPublishesChangedOnlyAfterBothZonesCommit()
    {
        var source = new Zone("源区", jarCapacity: 2);
        var target = new Zone("目标区", jarCapacity: 2);
        var jar = TestData.Jar("圆");
        source.AddJar(jar);

        var sourceNotifications = 0;
        var targetNotifications = 0;
        source.Changed = () =>
        {
            sourceNotifications++;
            Assert.DoesNotContain(jar, source.Jars);
            Assert.Contains(jar, target.Jars);
        };
        target.Changed = () =>
        {
            targetNotifications++;
            Assert.DoesNotContain(jar, source.Jars);
            Assert.Contains(jar, target.Jars);
        };

        Assert.True(source.TryTransferJarTo(target, jar));
        Assert.Empty(source.Jars);
        Assert.Same(jar, Assert.Single(target.Jars));
        Assert.Equal(1, sourceNotifications);
        Assert.Equal(1, targetNotifications);
    }

    [Fact]
    public void LiquidTransferPublishesChangedOnlyAfterBothZonesCommit()
    {
        var source = new Zone("源区", liquidCapacity: 2);
        var target = new Zone("目标区", liquidCapacity: 2);
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 1));

        var sourceNotifications = 0;
        var targetNotifications = 0;
        source.Changed = () =>
        {
            sourceNotifications++;
            Assert.Equal(0, source.StoredLiquidCount);
            Assert.Equal(1, target.StoredLiquidCount);
            Assert.Equal(LiquidMark.Yang, target.StoredLiquidType);
        };
        target.Changed = () =>
        {
            targetNotifications++;
            Assert.Equal(0, source.StoredLiquidCount);
            Assert.Equal(1, target.StoredLiquidCount);
            Assert.Equal(LiquidMark.Yang, target.StoredLiquidType);
        };

        Assert.True(source.TryTransferLiquidTo(target, LiquidMark.Yang));
        Assert.Equal(0, source.StoredLiquidCount);
        Assert.Equal(1, target.StoredLiquidCount);
        Assert.Equal(1, sourceNotifications);
        Assert.Equal(1, targetNotifications);
    }

    [Fact]
    public void SameZoneLiquidTransferIsRejectedWithoutNotification()
    {
        var zone = new Zone("同一区", liquidCapacity: 3);
        Assert.True(zone.TryAddLiquid(LiquidMark.Yang, 1));
        var notifications = 0;
        zone.Changed = () => notifications++;

        Assert.False(zone.TryTransferLiquidTo(zone, LiquidMark.Yang));
        Assert.Equal(1, zone.StoredLiquidCount);
        Assert.Equal(LiquidMark.Yang, zone.StoredLiquidType);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public void RejectedTransfersDoNotPublishOrChangeEitherZone()
    {
        var source = new Zone("源区", jarCapacity: 2, liquidCapacity: 2);
        var target = new Zone("目标区", jarCapacity: 1, liquidCapacity: 1,
            acceptedLiquids: new[] { LiquidMark.Yin });
        var jar = TestData.Jar("圆");
        var existingTargetJar = TestData.Jar("圆");
        source.AddJar(jar);
        target.AddJar(existingTargetJar);
        Assert.True(source.TryAddLiquid(LiquidMark.Yang, 1));

        var notifications = 0;
        source.Changed = () => notifications++;
        target.Changed = () => notifications++;

        Assert.False(source.TryTransferJarTo(target, jar));
        Assert.False(source.TryTransferLiquidTo(target, LiquidMark.Yang));
        Assert.Contains(jar, source.Jars);
        Assert.Same(existingTargetJar, Assert.Single(target.Jars));
        Assert.Equal(1, source.StoredLiquidCount);
        Assert.Equal(0, target.StoredLiquidCount);
        Assert.Equal(0, notifications);
    }
}

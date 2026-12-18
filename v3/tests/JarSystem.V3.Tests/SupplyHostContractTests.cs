using System;
using System.Linq;
using System.Reflection;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;
using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// H-15 / H-16：宿主层的供给身份与组合接缝。
///
/// H-15：供给产物身份不能只是 (producerId, sequence) 的确定性哈希——世界重建后 sequence 归零，
/// 重建前后的批次会拿到完全相同的 Guid。
/// H-16：外部程序集必须能注入自己的世界配置，而不是只能拿到演示配置。
/// </summary>
public sealed class SupplyHostContractTests
{
    [Fact]
    public void SupplyJarIdentitiesDoNotRepeatAcrossWorldRecreation()
    {
        using var host = new V3SessionDispatcher();

        var before = CollectSupplyJarIdentities(host);
        Assert.NotEmpty(before);

        host.RecreateWorld(new V3WorldOptions());

        var after = CollectSupplyJarIdentities(host);
        Assert.NotEmpty(after);

        Assert.Empty(before.Intersect(after));
    }

    [Fact]
    public void SupplyJarIdentitiesStayUniqueWithinASingleEngine()
    {
        using var host = new V3SessionDispatcher();

        var identities = CollectSupplyJarIdentities(host);

        Assert.NotEmpty(identities);
        Assert.Equal(identities.Length, identities.Distinct().Count());
    }

    [Fact]
    public void DispatcherExposesAPublicConstructorThatAcceptsCustomWorldOptions()
    {
        var constructor = typeof(V3SessionDispatcher).GetConstructor(
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: [typeof(V3WorldOptions), typeof(Func<V3WorldOptions, V3WorldSession>)],
            modifiers: null);

        Assert.NotNull(constructor);
        Assert.True(constructor!.IsPublic);
    }

    [Fact]
    public void DispatcherRunsOnTheInjectedWorldConfigurationInsteadOfTheDemoConfiguration()
    {
        var options = new V3WorldOptions(
            ShapeCatalog:
            [
                new V3ShapeDefinition(41, "六边形", "⬡"),
                new V3ShapeDefinition(72, "星形", "✦"),
            ],
            ResourceJarCapacity: 20,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]);

        using var host = new V3SessionDispatcher(options, V3WorldSession.Create);

        var snapshot = host.Invoke(session => session.CaptureSnapshot());
        var catalog = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<V3ShapeDefinition>>(
            snapshot.ShapeCatalog);

        Assert.Contains(catalog, shape => shape.Name == "六边形");
        Assert.DoesNotContain(catalog, shape => shape.Name == "圆");
    }

    private static Guid[] CollectSupplyJarIdentities(V3SessionDispatcher host) =>
        host.InvokeSupply((session, supply) =>
        {
            for (var cycle = 0; cycle < 5; cycle++)
                supply.AdvanceSupplyCycle(session);

            return session.CaptureSnapshot().Zones
                .Single(zone => zone.Zone == V3Zone.Resource)
                .Jars
                .Select(jar => jar.Id.Value)
                .ToArray();
        });
}

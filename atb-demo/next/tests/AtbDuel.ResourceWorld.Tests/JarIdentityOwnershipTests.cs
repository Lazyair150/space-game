using System.Collections;
using System.Reflection;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0019 / B2：Core 拥有唯一 Jar 身份查询，Runtime 不再维护 Jar 镜像与按事实字符串对账。
/// </summary>
public sealed class JarIdentityOwnershipTests
{
    private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆", "方"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static World GetWorld(V3WorldSession session)
    {
        var field = typeof(V3WorldSession).GetField("_world", PrivateInstance);
        Assert.NotNull(field);
        return Assert.IsType<World>(field!.GetValue(session));
    }

    [Fact]
    public void RuntimeRegistryAndSessionNoLongerMirrorJarIdentity()
    {
        var registryType = typeof(V3SessionIdentityRegistry);
        Assert.Null(registryType.GetField("_jars", PrivateInstance));
        Assert.Null(registryType.GetField("_jarIds", PrivateInstance));
        foreach (var name in new[] { "RegisterJar", "UnregisterJar", "TryGetJar", "ReconcileActiveJars" })
            Assert.DoesNotContain(registryType.GetMethods(PrivateInstance | BindingFlags.Static), method => method.Name == name);

        var executionIndex = registryType.GetField("_executionHandlesByExecutionId", PrivateInstance);
        Assert.NotNull(executionIndex);
        Assert.IsAssignableFrom<IDictionary>(executionIndex!.GetValue(new V3SessionIdentityRegistry()));

        Assert.Null(typeof(V3WorldSession).GetMethod("ReconcileActiveJarIndexes", PrivateInstance));
        Assert.Null(typeof(V3WorldSession).GetMethod("IsJarInWorld", PrivateInstance));
    }

    [Fact]
    public void CoreLookupCoversAddAndDeliveryRemoval()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty))]));
        var world = GetWorld(session);
        var jar = Assert.Single(world.Resource.Jars);
        Assert.True(world.TryGetJar(jar.Id, out var found));
        Assert.Same(jar, found);

        var started = session.StartOrder(
            new V3OrderRequest(
                V3OrderType.A,
                new Dictionary<V3JarType, int> { [new V3JarType("圆", V3Liquid.Empty)] = 1 }),
            out _);
        Assert.True(started.Accepted, started.Message);
        session.RunUntilIdle(64);

        Assert.False(world.TryGetJar(jar.Id, out _));
        Assert.Empty(world.Order.Jars);
    }

    [Fact]
    public void CoreLookupCoversTransferRemoveAndDetachedWorkbench()
    {
        using var session = V3WorldSession.Create();
        var workbenchId = session.CreateWorkbench(Workbench());
        Assert.True(session.AttachWorkbench(V3Zone.Main, workbenchId).Accepted);

        var add = session.AddJar(
            V3ResourceAddress.InWorkbench(workbenchId),
            new V3JarType("圆", V3Liquid.Empty),
            out var jarId);
        Assert.True(add.Accepted, add.Message);

        var world = GetWorld(session);
        var jar = Assert.Single(world.Main.Jars);
        Assert.True(world.TryGetJar(jar.Id, out var found));
        Assert.Same(jar, found);

        var detach = session.DetachWorkbench(V3Zone.Main);
        Assert.True(detach.Accepted, detach.Message);
        Assert.Empty(world.Main.Jars);
        Assert.True(world.TryGetJar(jar.Id, out found));
        Assert.Same(jar, found);

        Assert.True(session.AttachWorkbench(V3Zone.Secondary, workbenchId).Accepted);
        Assert.True(world.TryGetJar(jar.Id, out found));
        Assert.Same(jar, found);

        var remove = session.RemoveJar(V3ResourceAddress.InWorkbench(workbenchId), jarId);
        Assert.True(remove.Accepted, remove.Message);
        Assert.False(world.TryGetJar(jar.Id, out _));

        var resourceAdd = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("方", V3Liquid.Empty),
            out var resourceId);
        Assert.True(resourceAdd.Accepted, resourceAdd.Message);
        var resourceJar = Assert.Single(world.Resource.Jars);
        Assert.True(world.TryGetJar(new JarId(resourceId.Value), out var resolved));
        Assert.Same(resourceJar, resolved);
        Assert.True(session.RemoveJar(V3ResourceAddress.InZone(V3Zone.Resource), resourceId).Accepted);
        Assert.False(world.TryGetJar(resourceJar.Id, out _));
    }
}

using System.Reflection;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class V3JarIdentityFailureMatrixTests
{
    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    [Fact]
    public void RejectedAddRemoveAndTransferCommandsLeaveBothActiveIndexesUnchanged()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: Workbench()));
        var workbenchId = Assert.Single(session.CaptureSnapshot().Workbenches).Id;
        var identity = Guid.NewGuid();

        var add = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            identity,
            out var jarId);
        Assert.True(add.Accepted, add.Message);
        Assert.Equal(identity, jarId.Value);
        AssertActiveIndexes(session, jarId, expectedCount: 1);

        var duplicate = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            identity,
            out var duplicateId);
        Assert.False(duplicate.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, duplicate.ErrorCode);
        Assert.Equal(default, duplicateId);
        AssertActiveIndexes(session, jarId, expectedCount: 1);

        var wrongZoneRemove = session.RemoveJar(
            V3ResourceAddress.InWorkbench(workbenchId),
            jarId);
        Assert.False(wrongZoneRemove.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, wrongZoneRemove.ErrorCode);
        AssertActiveIndexes(session, jarId, expectedCount: 1);
        AssertJarLocation(session, V3Zone.Resource, jarId);

        var wrongSourceTransfer = session.TransferJar(
            V3ResourceAddress.InWorkbench(workbenchId),
            V3ResourceAddress.InZone(V3Zone.Secondary),
            jarId);
        Assert.False(wrongSourceTransfer.Accepted);
        AssertActiveIndexes(session, jarId, expectedCount: 1);
        AssertJarLocation(session, V3Zone.Resource, jarId);

        var transfer = session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(workbenchId),
            jarId);
        Assert.True(transfer.Accepted, transfer.Message);
        Assert.NotNull(transfer.MovementRegistrationId);
        // 跨区命令只登记；推进一个 tick 让世界按登记顺序处理通道队首。
        session.AdvanceTick();
        AssertActiveIndexes(session, jarId, expectedCount: 1);
        AssertJarLocation(session, V3Zone.Main, jarId);

        var staleSourceRemove = session.RemoveJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            jarId);
        Assert.False(staleSourceRemove.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, staleSourceRemove.ErrorCode);
        AssertActiveIndexes(session, jarId, expectedCount: 1);
        AssertJarLocation(session, V3Zone.Main, jarId);

        var remove = session.RemoveJar(
            V3ResourceAddress.InWorkbench(workbenchId),
            jarId);
        Assert.True(remove.Accepted, remove.Message);
        AssertActiveIndexes(session, jarId, expectedCount: 0);
        Assert.DoesNotContain(
            session.CaptureSnapshot().Zones.SelectMany(zone => zone.Jars),
            jar => jar.Id == jarId);
    }

    private static void AssertActiveIndexes(
        V3WorldSession session,
        V3JarId expectedId,
        int expectedCount)
    {
        var world = GetCoreWorld(session);
        var expected = new JarId(expectedId.Value);
        var found = world.TryGetJar(expected, out var jar);
        Assert.Equal(expectedCount > 0, found);
        if (expectedCount > 0)
        {
            Assert.NotNull(jar);
            Assert.Equal(expected, jar!.Id);
        }

        var snapshotMatches = session.CaptureSnapshot().Zones
            .SelectMany(zone => zone.Jars)
            .Count(item => item.Id == expectedId);
        Assert.Equal(expectedCount, snapshotMatches);
    }

    private static void AssertJarLocation(V3WorldSession session, V3Zone zone, V3JarId jarId)
    {
        var snapshot = session.CaptureSnapshot();
        var matches = snapshot.Zones
            .SelectMany(item => item.Jars.Select(jar => (Zone: item.Zone, Jar: jar)))
            .Where(item => item.Jar.Id == jarId)
            .ToArray();
        var match = Assert.Single(matches);
        Assert.Equal(zone, match.Zone);
    }

    private static World GetCoreWorld(V3WorldSession session)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var worldField = typeof(V3WorldSession).GetField("_world", flags);
        Assert.NotNull(worldField);
        return Assert.IsType<World>(worldField!.GetValue(session));
    }
}

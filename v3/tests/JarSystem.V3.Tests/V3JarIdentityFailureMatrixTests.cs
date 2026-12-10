using System.Collections;
using System.Reflection;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;
using Xunit;

namespace JarSystem.V3.Tests;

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
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var jars = GetIdentityIndex(session, "_jars");
        var reverse = GetIdentityIndex(session, "_jarIds");
        Assert.Equal(expectedCount, jars.Count);
        Assert.Equal(expectedCount, reverse.Count);
        Assert.Equal(expectedCount == 0, !jars.Contains(expectedId));
        if (expectedCount > 0)
        {
            Assert.True(jars.Contains(expectedId));
            Assert.Equal(expectedId, Assert.Single(reverse.Values.Cast<V3JarId>()));
        }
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

    private static IDictionary GetIdentityIndex(V3WorldSession session, string fieldName)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var identityField = typeof(V3WorldSession).GetField("_identities", flags);
        Assert.NotNull(identityField);
        var registry = identityField!.GetValue(session);
        Assert.NotNull(registry);
        var indexField = registry!.GetType().GetField(fieldName, flags);
        Assert.NotNull(indexField);
        return Assert.IsAssignableFrom<IDictionary>(indexField!.GetValue(registry));
    }
}

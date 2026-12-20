using System;
using System.Collections.Generic;
using System.Linq;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// M-JAR 身份链路验收（DESIGN-001 O2 / DESIGN-002 GAP-JAR-ID）：
/// Core 稳定身份 → Runtime V3JarId 由该身份派生 → 快照与提交事实能指名"哪一只" Jar。
/// 同时锁定重放语义：宿主显式传入身份后，重放同一命令日志必须逐 Jar 身份一致；
/// 不传身份时身份会漂移，这正是宿主必须显式固定身份的原因。
/// </summary>
public sealed class JarIdentityTests
{
    private static readonly V3JarType RoundEmpty = new("圆", V3Liquid.Empty);

    private static Jar NewJar(string shape, LiquidMark liquid = LiquidMark.Empty, Guid? id = null) =>
        new(new JarType(TestData.Shape(shape), liquid), id is { } pinned ? new JarId(pinned) : null);

    private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary());

    private static V3WorkbenchDefinition MainBench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static V3ResourceAddress ResourceZone => V3ResourceAddress.InZone(V3Zone.Resource);

    // ---------- Core 层：身份是个体属性，不随位置/占用改变 ----------

    [Fact]
    public void JarIdentitySurvivesTransferAndIsExposedInResourceSnapshot()
    {
        var world = CreateWorld();
        var id = Guid.NewGuid();
        var jar = NewJar("圆", id: id);

        Assert.True(world.TryAddJar(world.Resource, jar).Accepted);
        Assert.Equal(new JarId(id), jar.Id);

        Assert.True(world.TryTransferJar(world.Resource, world.Main, jar).Accepted);
        Assert.NotNull(TestData.ProcessHostMovement(world, world.Resource, world.Main));

        Assert.Equal(new JarId(id), jar.Id);
        var mainJars = world.CaptureResourceSnapshot().Zones[1].Jars;
        Assert.Equal(new JarId(id), Assert.Single(mainJars).JarId);
    }

    [Fact]
    public void SameTypeJarsAreDistinguishableBySnapshotIdentity()
    {
        var world = CreateWorld();
        Assert.True(world.TryAddJar(world.Resource, NewJar("圆", id: Guid.NewGuid())).Accepted);
        Assert.True(world.TryAddJar(world.Resource, NewJar("圆", id: Guid.NewGuid())).Accepted);

        var jars = world.CaptureResourceSnapshot().Zones[0].Jars;

        Assert.Equal(2, jars.Count);
        Assert.Equal(2, jars.Select(jar => jar.JarId).Distinct().Count());
    }

    [Fact]
    public void DuplicateJarIdentityIsRejectedAndLeavesLedgerUntouched()
    {
        var world = CreateWorld();
        var id = Guid.NewGuid();
        Assert.True(world.TryAddJar(world.Resource, NewJar("圆", id: id)).Accepted);

        var result = world.TryAddJar(world.Resource, NewJar("方", id: id));

        Assert.False(result.Accepted);
        Assert.Equal(SlotRejectionCode.DuplicateIdentity, result.SlotCode);
        Assert.Single(world.Resource.Jars);
    }

    [Fact]
    public void JarWithoutExplicitIdentityStillGetsDistinctIdentity()
    {
        var world = CreateWorld();
        var jars = new[] { NewJar("圆"), NewJar("圆"), NewJar("方") };

        foreach (var jar in jars)
        {
            Assert.True(world.TryAddJar(world.Resource, jar).Accepted);
        }

        Assert.Equal(3, jars.Select(jar => jar.Id).Distinct().Count());
    }

    // ---------- Runtime 层：V3JarId 由 Core 身份派生，不再自造 ----------

    [Fact]
    public void RuntimeJarIdIsDerivedFromCoreIdentity()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        var pinned = Guid.NewGuid();

        var result = session.AddJar(ResourceZone, RoundEmpty, pinned, out var jarId);

        Assert.True(result.Accepted);
        Assert.Equal(pinned, jarId.Value);
        var snapshotJar = Assert.Single(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource).Jars);
        Assert.Equal(pinned, snapshotJar.Id.Value);
    }

    [Fact]
    public void ReusedPinnedIdentityIsRejectedWithoutCreatingSecondEntry()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        var pinned = Guid.NewGuid();
        Assert.True(session.AddJar(ResourceZone, RoundEmpty, pinned, out _).Accepted);

        var second = session.AddJar(ResourceZone, RoundEmpty, pinned, out var secondId);

        Assert.False(second.Accepted);
        Assert.Equal(V3ErrorCode.RuleRejected, second.ErrorCode);
        Assert.Equal(default, secondId);
        Assert.Single(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource).Jars);
    }

    [Fact]
    public void InitialJarSeedHonoursPinnedIdentity()
    {
        var pinned = Guid.NewGuid();
        using var session = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: MainBench(),
            InitialJars: [new V3InitialJar(V3Zone.Resource, RoundEmpty, pinned)]));

        var seeded = Assert.Single(session.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource).Jars);
        Assert.Equal(pinned, seeded.Id.Value);
    }

    [Fact]
    public void DuplicateSeedIdentityFailsAtAssemblyTime()
    {
        var pinned = Guid.NewGuid();
        var options = new V3WorldOptions(
            MainWorkbench: MainBench(),
            InitialJars:
            [
                new V3InitialJar(V3Zone.Resource, RoundEmpty, pinned),
                new V3InitialJar(V3Zone.Resource, RoundEmpty, pinned),
            ]);

        Assert.Throws<ArgumentException>(() => V3WorldSession.Create(options));
    }

    // ---------- 重放语义：身份固定后逐 Jar 可复现 ----------

    private static Guid[] ReplayWithPinnedIdentities(Guid[] ids)
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
        var mainId = session.CaptureSnapshot().Workbenches.Single().Id;

        var handles = ids
            .Select(id =>
            {
                Assert.True(session.AddJar(ResourceZone, RoundEmpty, id, out var handle).Accepted);
                return handle;
            })
            .ToArray();

        // 第一只送入工作台并跑完一次 A 路线订单，其余留在资源区。
        Assert.True(session.TransferJar(ResourceZone, V3ResourceAddress.InWorkbench(mainId), handles[0]).Accepted);
        Assert.True(session.StartOrder(
            new V3OrderRequest(V3OrderType.A, new Dictionary<V3JarType, int> { [RoundEmpty] = 1 }),
            out _).Accepted);
        session.RunUntilIdle(32);

        var snapshot = session.CaptureSnapshot();
        return snapshot.Zones
            .SelectMany(zone => zone.Jars)
            .Select(jar => jar.Id.Value)
            .OrderBy(value => value)
            .ToArray();
    }

    [Fact]
    public void ReplayWithPinnedIdentitiesReproducesEveryJarIdentity()
    {
        // 固定身份后重放：存活的每一只 Jar 都必须是同一批身份，且身份来自宿主钉入的集合。
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };

        var first = ReplayWithPinnedIdentities(ids);
        var second = ReplayWithPinnedIdentities(ids);

        Assert.Equal(first, second);
        Assert.Subset(ids.ToHashSet(), first.ToHashSet());
        // 送进工作台的那只（ids[0]）被订单消耗，其余两只保留原身份。
        Assert.Equal(ids.Skip(1).OrderBy(value => value).ToArray(), second);
    }

    [Fact]
    public void ReplayWithoutPinnedIdentitiesDriftsAndThereforeNeedsPinning()
    {
        static Guid[] ReplayAuto()
        {
            using var session = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: MainBench()));
            for (var i = 0; i < 3; i++)
            {
                Assert.True(session.AddJar(ResourceZone, RoundEmpty, out _).Accepted);
            }

            return session.CaptureSnapshot().Zones
                .SelectMany(zone => zone.Jars)
                .Select(jar => jar.Id.Value)
                .OrderBy(value => value)
                .ToArray();
        }

        Assert.NotEqual(ReplayAuto(), ReplayAuto());
    }
}

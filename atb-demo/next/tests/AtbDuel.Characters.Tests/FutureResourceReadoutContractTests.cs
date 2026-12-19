using System.Reflection;
using AtbDuel.Characters;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// V-line contract tests (文档 11 §6 T2/T3, 14 §3): the "execute-then" expected resource is a
/// DERIVED readout on <see cref="OrderMonitorReadout"/> — current ResourceView + v3 future
/// deltas — must not be written back to v3, and must be invalidated by the readout stamp.
///
/// RED-BY-DESIGN: the derived field does not exist yet; reflection keeps the suite compiling
/// while assertions fail. Implementation adds the field; these tests then turn green.
/// </summary>
public sealed class FutureResourceReadoutContractTests
{
    private static object? ReadField(object instance, string name)
        => instance.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(instance);

    [Fact]
    public void T2_expected_resource_readout_is_derived_and_does_not_write_back_to_v3()
    {
        var setup = DomainFixtures.Setup(
            role: DomainFixtures.Role(capacity: 4),
            jarCapacity: 4,
            liquidCapacity: 4,
            initialLiquid: LiquidKind.Yin,
            initialCount: 1);
        using var domain = CharacterDomain.Create(setup, V3DomainBackendFactory.Default);
        var workbench = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-future", DomainFixtures.Wood));
        var producer = domain.CreateProducer(DomainFixtures.Producer(shape: "wood", liquid: LiquidKind.Yin, interval: 1, amount: 1, buffer: 1));
        var order = domain.CreateOrder(DomainFixtures.Order("order-future", ("wood", LiquidKind.Yin, 1)));
        Assert.True(domain.Install(workbench.Id).Accepted);
        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);

        domain.OnWorldTickEnd(1);
        var before = domain.CaptureResource();
        var readout = domain.FindReadout(order.Id);
        Assert.NotNull(readout);
        Assert.True(readout!.Feasible, "test setup must produce a feasible order");

        // Contract: readout carries a derived "expected resource" view (current + future deltas).
        var expected = ReadField(readout, "ExpectedResource");
        Assert.NotNull(expected);

        // Derivation must not mutate the v3 world: capturing resource is side-effect free and
        // the backend version stored before preview must be unchanged. Compare by value, because
        // ResourceView.LiquidStocks is a reference-typed collection rebuilt on each capture.
        var after = domain.CaptureResource();
        Assert.Equal(before.BackendVersion, after.BackendVersion);
        Assert.Equal(before.JarCount, after.JarCount);
        Assert.Equal(before.JarCapacity, after.JarCapacity);
        Assert.Equal(before.LiquidCapacity, after.LiquidCapacity);
        Assert.Equal(
            before.LiquidStocks.Select(s => (s.Liquid, s.Count, s.AvailableCount)),
            after.LiquidStocks.Select(s => (s.Liquid, s.Count, s.AvailableCount)));
        Assert.Equal(before.BackendVersion, readout.Stamp.BackendVersion);
    }

    [Fact]
    public void T3_expected_resource_is_invalidated_when_stamp_changes()
    {
        var setup = DomainFixtures.Setup(
            role: DomainFixtures.Role(capacity: 4),
            jarCapacity: 4,
            liquidCapacity: 4,
            initialLiquid: LiquidKind.Yin,
            initialCount: 1);
        using var domain = CharacterDomain.Create(setup, V3DomainBackendFactory.Default);
        var workbench = domain.CreateWorkbench(DomainFixtures.Workbench(WorkbenchSlot.Main, "wb-future", DomainFixtures.Wood));
        var producer = domain.CreateProducer(DomainFixtures.Producer(shape: "wood", liquid: LiquidKind.Yin, interval: 1, amount: 1, buffer: 2));
        var order = domain.CreateOrder(DomainFixtures.Order("order-future", ("wood", LiquidKind.Yin, 1)));
        Assert.True(domain.Install(workbench.Id).Accepted);
        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);

        domain.OnWorldTickEnd(1);
        var first = domain.FindReadout(order.Id);
        Assert.NotNull(first);
        var firstExpected = ReadField(first!, "ExpectedResource");
        Assert.NotNull(firstExpected);

        var stampBefore = first!.Stamp;
        // Another tick delivers more resource -> BackendVersion changes -> stamp invalidates
        // -> readout recomputed with a different derived expected resource.
        domain.OnWorldTickEnd(2);
        var second = domain.FindReadout(order.Id)!;
        Assert.NotEqual(stampBefore, second.Stamp);
        var secondExpected = ReadField(second, "ExpectedResource");
        Assert.NotNull(secondExpected);
        Assert.NotEqual(firstExpected, secondExpected);
    }
}

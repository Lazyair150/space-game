using System.Reflection;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// V-line contract test (文档 11 §6 T4, 14 §3): the derived "expected resource" readout must
/// appear ONLY in the owning seat's projection. Readouts live in OwnerDomainProjection, not in
/// the public event stream, so opponents/spectators must not see the new field at all.
///
/// RED-BY-DESIGN: the field does not exist on ReadoutProjection yet; reflection keeps the suite
/// compiling while assertions fail. Implementation adds the field; this test then turns green.
/// </summary>
public sealed class FutureResourceProjectionContractTests
{
    private static void AssertOwnerOnlyFieldExistsOnReadoutProjection()
    {
        var prop = typeof(ReadoutProjection).GetProperty("ExpectedResource", BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(prop);
    }

    [Fact]
    public void T4_expected_resource_field_is_declared_on_readout_projection()
    {
        // The neutral projection contract must declare the derived field before it can be
        // carried to the owner. Missing => red.
        AssertOwnerOnlyFieldExistsOnReadoutProjection();
    }

    [Fact]
    public void T4_owner_projection_is_the_only_carrier_of_readouts()
    {
        using var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4));

        // Install an order on unit 1 so the owner's readout is real (install refreshes monitors).
        AuthorityFixtures.InstallOrder(session, 1, "order-future-preview");

        var owner0 = session.GetView(ViewerScope.Player0);
        var owner1 = session.GetView(ViewerScope.Player1);
        var spectator = session.GetView(ViewerScope.Spectator);

        // Only owner views carry a domain summary with Readouts; opponent/spectator do not.
        Assert.NotNull(owner0.OwnUnits);
        Assert.NotNull(owner1.OwnUnits);
        Assert.All(owner0.OwnUnits!, u => Assert.NotNull(u.Domain!.Readouts));
        Assert.All(owner1.OwnUnits!, u => Assert.NotNull(u.Domain!.Readouts));

        var spectatorJson = AuthorityFixtures.Json(spectator);
        Assert.DoesNotContain("ExpectedResource", spectatorJson, StringComparison.Ordinal);

        // The field must be declared (red until implemented), then only present in owner view.
        AssertOwnerOnlyFieldExistsOnReadoutProjection();
        var owner0Json = AuthorityFixtures.Json(owner0);
        Assert.Contains("ExpectedResource", owner0Json, StringComparison.Ordinal);
    }
}

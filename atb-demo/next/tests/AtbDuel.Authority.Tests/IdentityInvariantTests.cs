using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class IdentityInvariantTests
{
    [Fact]
    public void Authority_rejects_a_unit_whose_character_domain_identity_differs_from_its_unit_identity()
    {
        var mismatched = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with
        {
            Domain = AuthorityFixtures.Domain(99),
        };

        var error = Assert.Throws<ArgumentException>(() =>
            AuthorityFixtures.NewSession(7, mismatched, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4)));
        Assert.Contains("must equal unit identity", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Authority_keeps_explicit_unit_and_domain_identity_alignment()
    {
        using var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4));
        var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Equal(1, own.UnitId);
        Assert.Equal(1, own.Domain.DomainId);
    }

    [Fact]
    public void Role_labels_are_public_only_when_explicitly_supplied_and_matching_the_domain_role()
    {
        using var withoutLabels = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4));
        var hidden = withoutLabels.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        Assert.Null(hidden.RoleId);
        Assert.Null(hidden.RoleName);

        using var withLabels = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with { RoleId = "role-r4", RoleName = "R4 role" },
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4));
        var shown = withLabels.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("role-r4", shown.RoleId);
        Assert.Equal("R4 role", shown.RoleName);
    }

    [Fact]
    public void Authority_rejects_setup_role_labels_that_disagree_with_the_domain_role()
    {
        var badId = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with { RoleId = "role-other" };
        var errorId = Assert.Throws<ArgumentException>(() =>
            AuthorityFixtures.NewSession(7, badId, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4)));
        Assert.Contains("does not match domain role", errorId.Message, StringComparison.Ordinal);

        var badName = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with { RoleName = "Wrong Name" };
        var errorName = Assert.Throws<ArgumentException>(() =>
            AuthorityFixtures.NewSession(7, badName, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4)));
        Assert.Contains("does not match domain role name", errorName.Message, StringComparison.Ordinal);
    }
}

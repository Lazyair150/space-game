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
        Assert.Equal(1, own.Domain!.DomainId);
    }

    [Fact]
    public void Role_identity_and_seed_values_come_from_the_role_template_alone()
    {
        using var standard = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4));
        var shown = standard.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("role-r4", shown.RoleId);
        Assert.Equal("R4 role", shown.RoleName);
        Assert.Equal(10, shown.MaxHp);

        var customRole = AuthorityFixtures.Role(baseTick: 5, maxHp: 25, id: "role-custom") with
        {
            Name = "Custom role",
        };
        using var replaced = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with
            {
                Domain = AuthorityFixtures.Domain(1, baseTick: 5, maxHp: 25) with
                {
                    Role = customRole,
                },
            },
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4));
        var replacedView = replaced.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("role-custom", replacedView.RoleId);
        Assert.Equal("Custom role", replacedView.RoleName);
        Assert.Equal(25, replacedView.MaxHp);
    }

    [Fact]
    public void Authority_rejects_a_unit_role_template_that_disagrees_with_the_domain_role()
    {
        var mismatched = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with
        {
            Role = AuthorityFixtures.Role(id: "role-other"),
        };
        var error = Assert.Throws<ArgumentException>(() =>
            AuthorityFixtures.NewSession(7, mismatched, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4)));
        Assert.Contains("does not match domain role", error.Message, StringComparison.Ordinal);
    }
}

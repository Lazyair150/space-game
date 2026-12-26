using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class UnarmedConceptTests
{
    [Fact]
    public void Standard_grants_a_one_point_bare_handed_strike_and_none_removes_the_capability()
    {
        Assert.Equal(UnarmedMode.BasicStrike, UnarmedDefinition.Standard.Mode);
        Assert.Equal(1, UnarmedDefinition.Standard.DamagePerHit);
        Assert.Equal(1, UnarmedDefinition.Standard.Range);
        Assert.Equal(1, UnarmedDefinition.Standard.HitCount);

        Assert.Equal(UnarmedMode.NoAttack, UnarmedDefinition.None.Mode);
        Assert.Equal(0, UnarmedDefinition.None.DamagePerHit);
        Assert.Equal(0, UnarmedDefinition.None.Range);
        Assert.Equal(0, UnarmedDefinition.None.HitCount);
        Assert.NotEqual(UnarmedDefinition.Standard.Signature, UnarmedDefinition.None.Signature);
    }

    [Fact]
    public void Custom_strike_and_absence_are_both_valid_rule_set_compositions()
    {
        var heavy = new UnarmedDefinition("unarmed-heavy", UnarmedMode.BasicStrike, damagePerHit: 4, range: 3, hitCount: 2);
        var custom = new RuleSetDefinition(unarmed: heavy);
        Assert.Equal(heavy, custom.Unarmed);
        Assert.Equal(RuleSetDefinition.Standard.Unarmed, new RuleSetDefinition(unarmed: null).Unarmed);

        var none = new RuleSetDefinition(unarmed: UnarmedDefinition.None);
        Assert.Equal(UnarmedDefinition.None, none.Unarmed);
        Assert.Equal("unarmed-none:NoAttack:0:0:0", none.Unarmed.Signature);
    }

    [Fact]
    public void Unarmed_concept_rejects_invalid_identity_and_strike_parameters()
    {
        Assert.Throws<ArgumentException>(() => new UnarmedDefinition(" ", UnarmedMode.BasicStrike));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnarmedDefinition("x", (UnarmedMode)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnarmedDefinition("x", UnarmedMode.BasicStrike, damagePerHit: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnarmedDefinition("x", UnarmedMode.BasicStrike, range: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnarmedDefinition("x", UnarmedMode.BasicStrike, hitCount: 0));
    }
}

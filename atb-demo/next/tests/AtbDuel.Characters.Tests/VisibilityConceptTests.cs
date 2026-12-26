using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Environment concept: visibility. The concept is an independent declaration of weapon
/// identity disclosure rules; kernel and authority compile it rather than hard-coding
/// reveal booleans in action or projection code.
/// </summary>
public sealed class VisibilityConceptTests
{
    [Fact]
    public void Standard_discloses_current_weapons_and_keeps_reserves_hidden_until_use_or_switch()
    {
        var standard = VisibilityDefinition.Standard;

        Assert.Equal("standard", standard.Id);
        Assert.Equal(InitialWeaponVisibility.CurrentOnly, standard.InitialWeapons);
        Assert.True(standard.RevealOnSwitch);
        Assert.True(standard.RevealOnUse);
    }

    [Fact]
    public void Custom_visibility_can_hide_all_identities_and_disable_reveal_triggers()
    {
        var stealth = new VisibilityDefinition(
            "stealth",
            InitialWeaponVisibility.None,
            revealOnSwitch: false,
            revealOnUse: false);

        Assert.Equal(InitialWeaponVisibility.None, stealth.InitialWeapons);
        Assert.False(stealth.RevealOnSwitch);
        Assert.False(stealth.RevealOnUse);

        var open = new VisibilityDefinition("open", InitialWeaponVisibility.All);
        Assert.Equal(InitialWeaponVisibility.All, open.InitialWeapons);
    }

    [Fact]
    public void Visibility_rejects_missing_id_and_unknown_initial_mode()
    {
        Assert.Throws<ArgumentException>(() => new VisibilityDefinition(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VisibilityDefinition("bad", (InitialWeaponVisibility)9));
    }
}

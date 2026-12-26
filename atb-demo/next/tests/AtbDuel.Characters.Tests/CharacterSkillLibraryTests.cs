using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class CharacterSkillLibraryTests
{
    private static readonly SkillDefinition[] Definitions =
    [
        new("sk_a", "A", "test"),
        new("sk_b", "B", "test"),
        new("sk_c", "C", "test"),
    ];

    [Fact]
    public void BuildFresh_creates_global_scroll_identities_independent_of_the_character_holding_them()
    {
        var alice = CharacterSkillLibrary.BuildFresh(new CharacterInstanceId("char-alice"), Definitions);
        var bob = CharacterSkillLibrary.BuildFresh(new CharacterInstanceId("char-bob"), Definitions);

        Assert.Equal(3, alice.Instances.Count);
        Assert.Equal(3, bob.Instances.Count);
        foreach (var definition in Definitions)
        {
            var aliceScroll = Assert.Single(alice.Instances, instance => instance.DefinitionId == definition.Id);
            var bobScroll = Assert.Single(bob.Instances, instance => instance.DefinitionId == definition.Id);
            Assert.StartsWith("skill:", aliceScroll.Id.Value, StringComparison.Ordinal);
            Assert.NotEqual(aliceScroll.Id, bobScroll.Id);
            Assert.Empty(aliceScroll.Orders);
            Assert.Empty(bobScroll.Orders);
        }
    }

    [Fact]
    public void Reconcile_preserves_transferred_and_same_definition_scrolls_without_recreating_removed_inventory()
    {
        var kept = new SkillInstance(
            new SkillInstanceId("skill:scroll-a"),
            "sk_a",
            SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 2)])]);
        var second = new SkillInstance(
            new SkillInstanceId("skill:scroll-b"),
            "sk_a",
            SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yang, 7)])]);
        // Legacy IDs may retain an earlier holder's character prefix after transfer. That prefix
        // is historical identity text, not the current ownership relation.
        var transferredLegacy = new SkillInstance(
            new SkillInstanceId("character:char-bob/skill:sk_b"),
            "sk_b",
            SkillKind.Weapon,
            []);
        var unknown = new SkillInstance(
            new SkillInstanceId("skill:unknown"),
            "sk_gone",
            SkillKind.Weapon,
            []);

        var reconciled = CharacterSkillLibrary.Reconcile(Definitions, [kept, second, transferredLegacy, unknown]);

        Assert.Equal(3, reconciled.Instances.Count);
        Assert.Same(kept, Assert.Single(reconciled.Instances, instance => instance.Id == kept.Id));
        Assert.Same(second, Assert.Single(reconciled.Instances, instance => instance.Id == second.Id));
        Assert.Same(transferredLegacy, Assert.Single(reconciled.Instances, instance => instance.Id == transferredLegacy.Id));
        Assert.Equal(LiquidKind.Yin, kept.Orders.Single().Requirements.Single().Liquid);
        Assert.Equal(LiquidKind.Yang, second.Orders.Single().Requirements.Single().Liquid);
        Assert.DoesNotContain(reconciled.Instances, instance => instance.DefinitionId == "sk_gone");
        Assert.DoesNotContain(reconciled.Instances, instance => instance.DefinitionId == "sk_c");
    }

    [Fact]
    public void CreateAdditionalInstance_does_not_reuse_an_identity_after_a_scroll_is_deleted()
    {
        var definition = Definitions.Single(item => item.Id == "sk_a");
        var original = CharacterSkillLibrary.BuildFresh(new CharacterInstanceId("char-original"), Definitions);
        var firstCopy = CharacterSkillLibrary.CreateAdditionalInstance(definition, original);
        var afterDelete = original.Add(firstCopy).Remove(firstCopy.Id);

        var replacement = CharacterSkillLibrary.CreateAdditionalInstance(definition, afterDelete);

        Assert.NotEqual(firstCopy.Id, replacement.Id);
        Assert.StartsWith("skill:", replacement.Id.Value, StringComparison.Ordinal);
        Assert.Empty(replacement.Orders);
    }

    [Fact]
    public void CreateAdditionalInstance_generates_a_distinct_scroll_for_the_same_definition()
    {
        var library = CharacterSkillLibrary.BuildFresh(new CharacterInstanceId("char-library"), Definitions);
        var definition = Definitions.Single(item => item.Id == "sk_a");

        var firstCopy = CharacterSkillLibrary.CreateAdditionalInstance(definition, library);
        var secondCopy = CharacterSkillLibrary.CreateAdditionalInstance(definition, library.Add(firstCopy));

        Assert.Equal("sk_a", firstCopy.DefinitionId);
        Assert.NotEqual(library.Instances.Single(item => item.DefinitionId == "sk_a").Id, firstCopy.Id);
        Assert.NotEqual(firstCopy.Id, secondCopy.Id);
        Assert.Empty(firstCopy.Orders);
        Assert.Empty(secondCopy.Orders);
    }
}

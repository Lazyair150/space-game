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
    public void Owned_skill_instances_derive_identity_from_their_character()
    {
        var alice = new CharacterInstanceId("char-alice");
        var bob = new CharacterInstanceId("char-bob");
        var instanceId = CharacterSkillLibrary.InstanceIdFor(alice, "sk_a");

        Assert.Equal("character:char-alice/skill:sk_a", instanceId.Value);
        Assert.Equal(ConceptKind.Skill, instanceId.Kind);
        Assert.True(CharacterSkillLibrary.IsOwnedBy(instanceId, alice));
        Assert.False(CharacterSkillLibrary.IsOwnedBy(instanceId, bob));
        Assert.Throws<ArgumentException>(() => CharacterSkillLibrary.InstanceIdFor(new CharacterInstanceId(""), "sk_a"));
        Assert.Throws<ArgumentException>(() => CharacterSkillLibrary.InstanceIdFor(alice, ""));
    }

    [Fact]
    public void BuildFresh_is_deterministic_and_covers_every_definition()
    {
        var alice = new CharacterInstanceId("char-alice");
        var library = CharacterSkillLibrary.BuildFresh(alice, Definitions);

        Assert.Equal("character:char-alice/skill:sk_a", Assert.Single(library.Instances, instance => instance.DefinitionId == "sk_a").Id.Value);
        Assert.Equal("character:char-alice/skill:sk_b", Assert.Single(library.Instances, instance => instance.DefinitionId == "sk_b").Id.Value);
        Assert.Equal("character:char-alice/skill:sk_c", Assert.Single(library.Instances, instance => instance.DefinitionId == "sk_c").Id.Value);
        Assert.All(library.Instances, instance => Assert.Empty(instance.Orders));
    }

    [Fact]
    public void Reconcile_preserves_multiple_instances_of_one_definition_without_recreating_removed_inventory()
    {
        var alice = new CharacterInstanceId("char-alice");
        var kept = new SkillInstance(
            new SkillInstanceId("character:char-alice/skill:sk_a"),
            "sk_a",
            SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 2)])]);
        var second = new SkillInstance(
            new SkillInstanceId("character:char-alice/skill:sk_a/instance:2"),
            "sk_a",
            SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yang, 7)])]);
        var foreign = new SkillInstance(
            new SkillInstanceId("character:char-bob/skill:sk_b"),
            "sk_b",
            SkillKind.Weapon,
            []);
        var unknown = new SkillInstance(
            new SkillInstanceId("character:char-alice/skill:sk_gone"),
            "sk_gone",
            SkillKind.Weapon,
            []);

        var reconciled = CharacterSkillLibrary.Reconcile(alice, Definitions, [kept, second, foreign, unknown]);

        Assert.Equal(2, reconciled.Instances.Count);
        Assert.Same(kept, Assert.Single(reconciled.Instances, instance => instance.Id == kept.Id));
        Assert.Same(second, Assert.Single(reconciled.Instances, instance => instance.Id == second.Id));
        Assert.Equal(LiquidKind.Yin, kept.Orders.Single().Requirements.Single().Liquid);
        Assert.Equal(LiquidKind.Yang, second.Orders.Single().Requirements.Single().Liquid);
        Assert.DoesNotContain(reconciled.Instances, instance => instance.Id.Value.Contains("char-bob", StringComparison.Ordinal));
        Assert.DoesNotContain(reconciled.Instances, instance => instance.DefinitionId == "sk_gone");
        Assert.DoesNotContain(reconciled.Instances, instance => instance.DefinitionId == "sk_b" || instance.DefinitionId == "sk_c");
    }

    [Fact]
    public void CreateAdditionalInstance_does_not_reuse_an_identity_after_a_scroll_is_deleted()
    {
        var owner = new CharacterInstanceId("char-alice");
        var definition = Definitions.Single(item => item.Id == "sk_a");
        var original = CharacterSkillLibrary.BuildFresh(owner, Definitions);
        var firstCopy = CharacterSkillLibrary.CreateAdditionalInstance(owner, definition, original);
        var afterDelete = original.Add(firstCopy).Remove(firstCopy.Id);

        var replacement = CharacterSkillLibrary.CreateAdditionalInstance(owner, definition, afterDelete);

        Assert.NotEqual(firstCopy.Id, replacement.Id);
        Assert.True(CharacterSkillLibrary.IsOwnedBy(replacement.Id, owner));
        Assert.StartsWith("character:char-alice/skill:sk_a/instance:", replacement.Id.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateAdditionalInstance_generates_a_distinct_scroll_for_the_same_definition()
    {
        var owner = new CharacterInstanceId("char-alice");
        var library = CharacterSkillLibrary.BuildFresh(owner, Definitions);
        var definition = Definitions.Single(item => item.Id == "sk_a");

        var firstCopy = CharacterSkillLibrary.CreateAdditionalInstance(owner, definition, library);
        var secondCopy = CharacterSkillLibrary.CreateAdditionalInstance(owner, definition, library.Add(firstCopy));

        Assert.Equal("sk_a", firstCopy.DefinitionId);
        Assert.NotEqual(library.Instances.Single(item => item.DefinitionId == "sk_a").Id, firstCopy.Id);
        Assert.NotEqual(firstCopy.Id, secondCopy.Id);
        Assert.True(CharacterSkillLibrary.IsOwnedBy(firstCopy.Id, owner));
        Assert.True(CharacterSkillLibrary.IsOwnedBy(secondCopy.Id, owner));
        Assert.Empty(firstCopy.Orders);
        Assert.Empty(secondCopy.Orders);
    }
}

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
    public void Reconcile_keeps_existing_owned_instances_and_only_adds_missing_definitions()
    {
        var alice = new CharacterInstanceId("char-alice");
        var kept = new SkillInstance(
            new SkillInstanceId("character:char-alice/skill:sk_a"),
            "sk_a",
            SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 2)])]);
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

        var reconciled = CharacterSkillLibrary.Reconcile(alice, Definitions, [kept, foreign, unknown]);

        Assert.Equal(3, reconciled.Instances.Count);
        var owned = Assert.Single(reconciled.Instances, instance => instance.DefinitionId == "sk_a");
        Assert.Same(kept, owned);
        Assert.Single(owned.Orders);
        Assert.Single(reconciled.Instances, instance => instance.Id.Value == "character:char-alice/skill:sk_b");
        Assert.Single(reconciled.Instances, instance => instance.Id.Value == "character:char-alice/skill:sk_c");
        Assert.DoesNotContain(reconciled.Instances, instance => instance.Id.Value.Contains("char-bob", StringComparison.Ordinal));
        Assert.DoesNotContain(reconciled.Instances, instance => instance.DefinitionId == "sk_gone");
    }
}

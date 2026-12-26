using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Environment-independent concept: weapon individual and wielded-weapon composition.
/// Identity, template and slot relation are orthogonal; absence and repeated templates are legal.
/// </summary>
public sealed class WeaponConceptTests
{
    private static WeaponDefinition Template(string id = "w-blade")
        => new(id, id, "blade", 1, 2, WeaponTargetMode.Single, 0,
            [new WeaponDamageComponent(DamageChannel.Strike, 3)], SkillSlotCapacity: 2);

    private static WeaponEquipment Slot(string id, WeaponDefinition definition, int ordinal = 1)
        => WeaponComposition.Slot(new WeaponInstanceId(id), definition, ordinal);

    [Fact]
    public void Weapon_identity_and_template_are_distinct_facets_of_the_concept()
    {
        var template = Template();
        var equipment = Slot("character:c1/weapon:1", template);

        Assert.Equal(ConceptKind.Weapon, equipment.WeaponId.Kind);
        Assert.Equal(ConceptKind.Weapon, template.Kind);
        Assert.Equal(template.Id, template.DefinitionId);
        Assert.Equal(new ConceptRef(ConceptKind.Weapon, "character:c1/weapon:1", "w-blade"), equipment.Member);
        Assert.Equal("weapon-slot:1", equipment.SlotId);
    }

    [Fact]
    public void Absence_of_one_or_both_weapon_slots_is_legal_and_switch_keeps_the_pointer()
    {
        var empty = WeaponComposition.Empty;
        Assert.Empty(empty.Slots);
        Assert.Null(empty.Current);
        Assert.Null(empty.Reserve);
        Assert.Same(empty, empty.Switch());

        var template = Template();
        var only = WeaponComposition.Of(Slot("weapon:only", template), null);
        Assert.Single(only.Slots);
        Assert.Same(only.Current, only.Slot1);
        Assert.Null(only.Reserve);
        Assert.Same(only, only.Switch());
    }

    [Fact]
    public void Two_distinct_individuals_may_share_one_template_and_switch_only_moves_the_pointer()
    {
        var template = Template();
        var slot1 = Slot("weapon:a", template, 1);
        var slot2 = Slot("weapon:b", template, 2);
        var composition = WeaponComposition.Of(slot1, slot2);

        Assert.Equal(2, composition.Slots.Count);
        Assert.Equal(slot1.WeaponId, composition.Current!.WeaponId);
        Assert.Equal(slot2.WeaponId, composition.Reserve!.WeaponId);

        var switched = composition.Switch();
        Assert.Equal(2, switched.CurrentOrdinal);
        Assert.Same(slot1, switched.Slot1);
        Assert.Same(slot2, switched.Slot2);
        Assert.Equal(slot2.WeaponId, switched.Current!.WeaponId);
        Assert.Equal(slot1.WeaponId, switched.Reserve!.WeaponId);
        Assert.Equal(template.Id, switched.Current.Definition.Id);
    }

    [Fact]
    public void Weapon_library_owns_instances_by_instance_id_not_definition_id()
    {
        var template = Template();
        var registry = new SkillInstallationRegistry();
        var first = new WeaponInstance(new WeaponInstanceId("weapon:seat0:a"), template, registry);
        var second = new WeaponInstance(new WeaponInstanceId("weapon:seat0:b"), template, registry);
        var library = new WeaponLibrary([first, second]);

        Assert.Equal(2, library.Instances.Count);
        Assert.Contains(library.Instances, item => item.Id == first.Id && item.Definition.Id == template.Id);
        Assert.Contains(library.Instances, item => item.Id == second.Id && item.Definition.Id == template.Id);
        Assert.True(library.TryGet(first.Id, out var resolved));
        Assert.Same(first, resolved);

        var withoutFirst = library.Remove(first.Id);
        Assert.Single(withoutFirst.Instances);
        Assert.True(withoutFirst.Contains(second.Id));
        Assert.False(withoutFirst.Contains(first.Id));
        Assert.True(library.Contains(first.Id));
    }

    [Fact]
    public void Weapon_library_rejects_duplicate_individual_identity_but_allows_duplicate_templates()
    {
        var template = Template();
        var registry = new SkillInstallationRegistry();
        var first = new WeaponInstance(new WeaponInstanceId("weapon:seat0:duplicate"), template, registry);
        var sameDefinitionDifferentIndividual = new WeaponInstance(
            new WeaponInstanceId("weapon:seat0:other"), template, registry);

        Assert.Throws<ArgumentException>(() => new WeaponLibrary([first, first]));
        Assert.Equal(2, new WeaponLibrary([first, sameDefinitionDifferentIndividual]).Instances.Count);
    }


    [Fact]
    public void Weapon_individual_profiles_are_independent_from_shared_definitions()
    {
        var template = Template();
        var registry = new SkillInstallationRegistry();
        var first = new WeaponInstance(new WeaponInstanceId("weapon:profile:a"), template, registry);
        var second = new WeaponInstance(new WeaponInstanceId("weapon:profile:b"), template, registry);

        first.UpdateProfile(first.Profile with { Name = "Tempered blade", Range = 5, TickModifier = -2 });

        Assert.Equal("Tempered blade", first.Profile.Name);
        Assert.Equal(5, first.Profile.Range);
        Assert.NotEqual(first.Profile, second.Profile);
        Assert.Equal("w-blade", template.Name);
        Assert.Equal(2, template.Range);
        Assert.Equal(0, template.TickModifier);
    }

    [Fact]
    public void Weapon_profile_validation_reuses_weapon_definition_constraints()
    {
        var template = Template();
        var weapon = new WeaponInstance(new WeaponInstanceId("weapon:profile:valid"), template, new SkillInstallationRegistry());

        Assert.Throws<ArgumentException>(() => weapon.UpdateProfile(weapon.Profile with { Range = 0 }));
        Assert.Throws<ArgumentException>(() => weapon.UpdateProfile(weapon.Profile with { HitCount = 0 }));
    }

    [Fact]
    public void Composition_rejects_the_same_individual_in_both_slots_and_invalid_identities()
    {
        var template = Template();
        var slot = Slot("weapon:same", template, 1);

        Assert.Throws<ArgumentException>(() => WeaponComposition.Of(slot, slot));
        Assert.Throws<ArgumentOutOfRangeException>(() => WeaponComposition.Empty.WithCurrentOrdinal(3));
        Assert.Throws<ArgumentException>(() => new WeaponEquipment("weapon-slot:1", new WeaponInstanceId(" "), template).Validate());
        Assert.Throws<ArgumentException>(() => new WeaponEquipment("weapon-slot:1", new WeaponInstanceId("weapon:x"), null!).Validate());
    }
}

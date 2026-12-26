using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ConceptModelTests
{
    private static ArmorDefinition ArmorDef(string id, int physical = 0, int magic = 0, params ChannelResistance[] resistances) =>
        new(id, id, physical, magic, resistances.Length == 0 ? null : resistances);

    [Fact]
    public void Identity_handles_carry_their_concept_kind()
    {
        var character = new CharacterInstanceId("character:1");
        var weapon = new WeaponInstanceId("weapon:1");
        var armor = new ArmorInstanceId("armor:1");
        var skill = new SkillInstanceId("skill:1");

        Assert.Equal(ConceptKind.Character, character.Kind);
        Assert.Equal(ConceptKind.Weapon, weapon.Kind);
        Assert.Equal(ConceptKind.Armor, armor.Kind);
        Assert.Equal(ConceptKind.Skill, skill.Kind);

        var handle = ConceptRef.Of(armor, "armor_iron_plate");
        Assert.Equal(ConceptKind.Armor, handle.Kind);
        Assert.Equal("armor:1", handle.InstanceId);
        Assert.Equal("armor_iron_plate", handle.DefinitionId);
    }

    [Fact]
    public void Templates_declare_their_kind_and_definition_id()
    {
        IConceptTemplate armor = ArmorDef("armor_iron_plate");
        IConceptTemplate weapon = new WeaponDefinition("w1", "w", "blade", 1, 1, WeaponTargetMode.Single, 0);
        IConceptTemplate skill = new SkillDefinition("s1", "s", "blade");

        Assert.Equal(ConceptKind.Armor, armor.Kind);
        Assert.Equal("armor_iron_plate", armor.DefinitionId);
        Assert.Equal(ConceptKind.Weapon, weapon.Kind);
        Assert.Equal("w1", weapon.DefinitionId);
        Assert.Equal(ConceptKind.Skill, skill.Kind);
        Assert.Equal("s1", skill.DefinitionId);
    }

    [Fact]
    public void Armor_individual_exists_independently_of_any_wearer()
    {
        var definition = ArmorDef("armor_leather", physical: 2);
        var armor = new ArmorInstance(new ArmorInstanceId("armor:alpha"), definition);

        Assert.Equal("armor:alpha", armor.Id.Value);
        Assert.Equal(ConceptKind.Armor, armor.Id.Kind);
        Assert.Same(definition, armor.Definition);
    }

    [Fact]
    public void Armor_instance_requires_identity_and_definition()
    {
        Assert.Throws<ArgumentException>(() => new ArmorInstance(new ArmorInstanceId(""), ArmorDef("a")));
        Assert.Throws<ArgumentNullException>(() => new ArmorInstance(new ArmorInstanceId("armor:1"), null!));
        Assert.Throws<ArgumentException>(() => new ArmorInstance(new ArmorInstanceId("armor:1"), ArmorDef("")));
    }

    [Fact]
    public void Empty_armor_composition_is_legal_and_yields_baseline_defense()
    {
        var fromNull = ArmorComposition.Evaluate(null);
        var fromEmpty = ArmorComposition.Evaluate([]);

        foreach (var totals in new[] { fromNull, fromEmpty })
        {
            Assert.Equal(0, totals.PhysicalArmor);
            Assert.Equal(0, totals.MagicArmor);
            Assert.Equal(DamageChannelRules.MaxChannelCount, totals.ChannelResistanceBasisPoints.Count);
            Assert.All(totals.ChannelResistanceBasisPoints, value => Assert.Equal(DamageChannelRules.BaselineResistance, value));
        }
    }

    [Fact]
    public void Armor_composition_sums_pools_and_channel_bonuses()
    {
        var plate = new ArmorEquipment(
            ArmorComposition.SlotIdAt(1),
            new ArmorInstance(
                new ArmorInstanceId("armor:plate"),
                ArmorDef("armor_plate", physical: 2, magic: 3, new ChannelResistance(DamageChannel.Strike, 2500))));
        var charm = new ArmorEquipment(
            ArmorComposition.SlotIdAt(2),
            new ArmorInstance(
                new ArmorInstanceId("armor:charm"),
                ArmorDef(
                    "armor_charm",
                    physical: 1,
                    magic: 0,
                    new ChannelResistance(DamageChannel.Strike, 500),
                    new ChannelResistance(DamageChannel.Fire, 1000))));

        var totals = ArmorComposition.Evaluate([plate, charm]);

        Assert.Equal(3, totals.PhysicalArmor);
        Assert.Equal(3, totals.MagicArmor);
        Assert.Equal(13000, totals.ChannelResistanceBasisPoints[(int)DamageChannel.Strike]);
        Assert.Equal(11000, totals.ChannelResistanceBasisPoints[(int)DamageChannel.Fire]);
        Assert.Equal(DamageChannelRules.BaselineResistance, totals.ChannelResistanceBasisPoints[(int)DamageChannel.Water]);
        Assert.Equal("armor:plate", plate.Member.InstanceId);
        Assert.Equal("armor_plate", plate.Member.DefinitionId);
    }

    [Fact]
    public void Armor_equipment_relation_requires_slot_and_member()
    {
        var armor = new ArmorInstance(new ArmorInstanceId("armor:1"), ArmorDef("armor_1"));

        Assert.Throws<ArgumentException>(() => new ArmorEquipment("", armor).Validate());
        Assert.Throws<ArgumentException>(() => new ArmorEquipment("armor-slot:1", null!).Validate());
        Assert.Equal("armor-slot:1", new ArmorEquipment("armor-slot:1", armor).Validate().SlotId);
    }
}

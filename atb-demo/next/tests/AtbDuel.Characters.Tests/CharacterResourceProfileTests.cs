using System.Text.Json;
using System.Text.Json.Nodes;
using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class CharacterResourceProfileTests
{
    [Fact]
    public void Character_profile_can_hold_all_five_jar_types_and_mixed_liquids()
    {
        var role = DomainFixtures.Role(capacity: 12);
        var profile = CharacterInstanceProfile.FromDefinition(role) with
        {
            ResourceWorld = new CharacterResourceProfile(
                "wood",
                LiquidKind.Yin,
                12,
                [
                    new CharacterJarStock("wood", LiquidKind.Yin, 1),
                    new CharacterJarStock("fire", LiquidKind.Yang, 2),
                    new CharacterJarStock("earth", LiquidKind.Empty, 1),
                    new CharacterJarStock("metal", LiquidKind.Yin, 1),
                    new CharacterJarStock("water", LiquidKind.Yang, 2),
                ]),
        };

        var validated = profile.Validate(role, DomainFixtures.Shapes, ["blade"]);

        Assert.Equal(5, validated.ResourceWorld!.JarStocks!.Count);
        Assert.Equal(7, validated.ResourceWorld.JarStocks.Sum(stock => stock.Count));
        Assert.Contains(validated.ResourceWorld.JarStocks, stock => stock.ShapeId == "fire" && stock.Liquid == LiquidKind.Yang);
        Assert.Contains(validated.ResourceWorld.JarStocks, stock => stock.ShapeId == "earth" && stock.Liquid == LiquidKind.Empty);
    }

    [Fact]
    public void Legacy_character_profile_without_jar_stocks_remains_loadable()
    {
        var role = DomainFixtures.Role(capacity: 8);
        var profile = CharacterInstanceProfile.FromDefinition(role);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var legacyJson = JsonNode.Parse(JsonSerializer.Serialize(profile, options))!.AsObject();
        legacyJson["resourceWorld"]!.AsObject().Remove("jarStocks");

        var restored = JsonSerializer.Deserialize<CharacterInstanceProfile>(legacyJson.ToJsonString(), options)!;
        var validated = restored.Validate(role, DomainFixtures.Shapes, ["blade"]);

        Assert.NotNull(validated.ResourceWorld);
        Assert.Null(validated.ResourceWorld!.JarStocks);
    }

    [Fact]
    public void Character_profile_rejects_duplicate_stock_pairs_and_capacity_overflow()
    {
        var role = DomainFixtures.Role(capacity: 2);
        var duplicate = CharacterInstanceProfile.FromDefinition(role) with
        {
            ResourceWorld = new CharacterResourceProfile("wood", LiquidKind.Yin, 2,
            [
                new CharacterJarStock("wood", LiquidKind.Yin, 1),
                new CharacterJarStock("wood", LiquidKind.Yin, 1),
            ]),
        };
        Assert.Throws<ArgumentException>(() => duplicate.Validate(role, DomainFixtures.Shapes, ["blade"]));

        var overflow = CharacterInstanceProfile.FromDefinition(role) with
        {
            ResourceWorld = new CharacterResourceProfile("wood", LiquidKind.Yin, 2,
            [
                new CharacterJarStock("wood", LiquidKind.Yin, 2),
                new CharacterJarStock("fire", LiquidKind.Yang, 1),
            ]),
        };
        Assert.Throws<ArgumentException>(() => overflow.Validate(role, DomainFixtures.Shapes, ["blade"]));
    }

    [Fact]
    public void Character_instance_validation_freezes_all_nested_profile_collections()
    {
        var role = DomainFixtures.Role(capacity: 8);
        var weaponCategories = new List<string> { "blade" };
        var resistances = Enumerable.Repeat(10000, DamageChannelRules.MaxChannelCount).ToList();
        var jarStocks = new List<CharacterJarStock>
        {
            new("wood", LiquidKind.Yin, 2),
        };
        var character = new CharacterInstance(
            new CharacterInstanceId("character:snapshot"),
            role.Id,
            "Snapshot",
            CharacterInstanceProfile.FromDefinition(role) with
            {
                WeaponCategories = weaponCategories,
                ChannelResistanceBasisPoints = resistances,
                ResourceWorld = new CharacterResourceProfile("wood", LiquidKind.Yin, 8, jarStocks),
            });

        var validated = character.Validate();

        weaponCategories[0] = "changed";
        weaponCategories.Add("blade");
        resistances[0] = 25000;
        jarStocks[0] = new CharacterJarStock("fire", LiquidKind.Yang, 7);
        jarStocks.Add(new CharacterJarStock("water", LiquidKind.Empty, 1));

        Assert.Equal(["blade"], validated.Profile!.WeaponCategories);
        Assert.Equal(10000, validated.Profile.ChannelResistanceBasisPoints![0]);
        Assert.Equal([new CharacterJarStock("wood", LiquidKind.Yin, 2)], validated.Profile.ResourceWorld!.JarStocks);
        Assert.NotSame(character, validated);
        Assert.NotSame(character.Profile, validated.Profile);
        Assert.True(((IList<string>)validated.Profile.WeaponCategories).IsReadOnly);
        Assert.True(((IList<int>)validated.Profile.ChannelResistanceBasisPoints).IsReadOnly);
        Assert.True(((IList<CharacterJarStock>)validated.Profile.ResourceWorld.JarStocks!).IsReadOnly);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)validated.Profile.WeaponCategories)[0] = "changed");
        Assert.Throws<NotSupportedException>(() => ((IList<CharacterJarStock>)validated.Profile.ResourceWorld.JarStocks!)[0] = new("fire", LiquidKind.Yang, 1));
    }

    [Fact]
    public void Character_profile_owns_and_applies_base_defense_values()
    {
        var baseline = Enumerable.Repeat(10000, 7).ToArray();
        baseline[(int)DamageChannel.Strike] = 12500;
        var role = DomainFixtures.Role() with
        {
            PhysicalArmor = 4,
            MagicArmor = 2,
            ChannelResistanceBasisPoints = baseline,
        };
        var individualResistance = (int[])baseline.Clone();
        individualResistance[(int)DamageChannel.Fire] = 15000;
        var profile = CharacterInstanceProfile.FromDefinition(role) with
        {
            PhysicalArmor = 9,
            MagicArmor = 3,
            ChannelResistanceBasisPoints = individualResistance,
        };

        var validated = profile.Validate(role, DomainFixtures.Shapes, ["blade"]);
        var effectiveRole = validated.ApplyTo(role);

        Assert.Equal(9, effectiveRole.PhysicalArmor);
        Assert.Equal(3, effectiveRole.MagicArmor);
        Assert.Equal(12500, effectiveRole.ChannelResistanceBasisPoints![(int)DamageChannel.Strike]);
        Assert.Equal(15000, effectiveRole.ChannelResistanceBasisPoints[(int)DamageChannel.Fire]);
        Assert.Equal(12500, role.ChannelResistanceBasisPoints![(int)DamageChannel.Strike]);
    }

    [Fact]
    public void Armor_composition_recomputes_base_defense_plus_current_equipment()
    {
        var baseResistance = Enumerable.Repeat(10000, 7).ToArray();
        baseResistance[(int)DamageChannel.Strike] = 12000;
        var empty = ArmorComposition.Evaluate([], 4, 2, baseResistance);
        Assert.Equal(4, empty.PhysicalArmor);
        Assert.Equal(2, empty.MagicArmor);
        Assert.Equal(12000, empty.ChannelResistanceBasisPoints[(int)DamageChannel.Strike]);

        var definition = new ArmorDefinition(
            "armor-on-base", "Armor on base", 5, 0,
            [new ChannelResistance(DamageChannel.Strike, 1000)]);
        var armor = new ArmorInstance(new ArmorInstanceId("armor:on-base"), definition);
        var equipped = ArmorComposition.Evaluate(
            [new ArmorEquipment("armor-slot:1", armor)],
            4, 2, baseResistance);
        Assert.Equal(9, equipped.PhysicalArmor);
        Assert.Equal(2, equipped.MagicArmor);
        Assert.Equal(13000, equipped.ChannelResistanceBasisPoints[(int)DamageChannel.Strike]);
        Assert.Equal(12000, baseResistance[(int)DamageChannel.Strike]);
    }

    [Fact]
    public void Character_instance_validation_enforces_combat_envelope_and_resource_stock_integrity()
    {
        var role = DomainFixtures.Role(capacity: 4);
        var baseProfile = CharacterInstanceProfile.FromDefinition(role);
        CharacterInstance Instance(CharacterInstanceProfile profile)
            => new(new CharacterInstanceId("char:boundary"), role.Id, "Boundary", profile);

        Assert.Throws<ArgumentException>(() => Instance(baseProfile with { MaxHp = 1_000_001 }).Validate());
        Assert.Throws<ArgumentException>(() => Instance(baseProfile with { PhysicalAttack = 1_000_001 }).Validate());
        Assert.Throws<ArgumentException>(() => Instance(baseProfile with { MagicArmor = 1_000_001 }).Validate());
        Assert.Throws<ArgumentException>(() => Instance(baseProfile with
        {
            ChannelResistanceBasisPoints = Enumerable.Repeat(1_000_001, DamageChannelRules.MaxChannelCount).ToArray(),
        }).Validate());

        var overflow = baseProfile with
        {
            ResourceWorld = new CharacterResourceProfile("wood", LiquidKind.Yin, 2,
            [
                new CharacterJarStock("wood", LiquidKind.Yin, 2),
                new CharacterJarStock("fire", LiquidKind.Yang, 1),
            ]),
        };
        Assert.Throws<ArgumentException>(() => Instance(overflow).Validate());

        var duplicate = baseProfile with
        {
            ResourceWorld = new CharacterResourceProfile("wood", LiquidKind.Yin, 4,
            [
                new CharacterJarStock("wood", LiquidKind.Yin, 1),
                new CharacterJarStock("wood", LiquidKind.Yin, 1),
            ]),
        };
        Assert.Throws<ArgumentException>(() => Instance(duplicate).Validate());

        var valid = Instance(baseProfile with
        {
            ResourceWorld = new CharacterResourceProfile("wood", LiquidKind.Yin, 2,
            [new CharacterJarStock("wood", LiquidKind.Yin, 2)]),
        }).Validate();
        Assert.NotNull(valid.Profile);
    }
}

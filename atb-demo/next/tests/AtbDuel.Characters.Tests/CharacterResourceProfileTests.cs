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
}

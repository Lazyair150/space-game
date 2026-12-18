using System.Text.Json.Nodes;
using AtbDuel.Core.Content;
using Xunit;

namespace AtbDuel.Tests;

public sealed class ContentValidationTests
{
    [Fact]
    public void BasePackLoadsWithExpectedShape()
    {
        var content = TestSupport.BaseContent;

        Assert.Equal("1.0.0", content.ContentVersion);
        Assert.Equal(3, content.Ruleset.CellsPerSide);
        Assert.Equal(3, content.Ruleset.UnitsPerSide);
        Assert.Equal(6, content.Ruleset.HandSize);
        Assert.Equal(2, content.Ruleset.WeaponsPerUnit);

        Assert.Equal(6, content.Categories.Length);
        Assert.Equal(30, content.Characters.Length);
        Assert.Equal(18, content.Weapons.Length);
        Assert.Equal(6, content.Skills.Length);
        Assert.Equal(6, content.Weapons.GroupBy(w => w.Category).Count());
        Assert.All(content.Weapons.GroupBy(w => w.Category), g => Assert.Equal(3, g.Count()));
        Assert.All(content.Characters, c => Assert.True(c.AllowedCategories.Length >= 2));

        var c01 = content.Character(new CharacterId("c01"));
        Assert.Equal("铁摩", c01.Name);
        Assert.Equal(13, c01.MaxHp);
        Assert.Equal(10, c01.BaseTick);
        Assert.Contains(new CategoryId("axe_hammer"), c01.AllowedCategories);
        Assert.Contains(new CategoryId("long_weapon"), c01.AllowedCategories);

        var w01 = content.Weapon(new WeaponDefId("w01"));
        Assert.Equal("开山斧", w01.Name);
        Assert.Equal(1, w01.HitCount);
        Assert.Equal(3, w01.DamagePerHit);
        Assert.Equal(1, w01.Range);
        Assert.Equal(TargetMode.Single, w01.TargetMode);
        Assert.Equal(3, w01.TickModifier);

        var shortSkill = content.SkillFor(new CategoryId("short_weapon"));
        Assert.NotNull(shortSkill);
        Assert.Equal("点穴疗伤", shortSkill!.Name);
        Assert.Equal(EffectKind.Heal, shortSkill.Effect);
        Assert.Equal(TargetSide.Ally, shortSkill.TargetSide);
        Assert.Equal(5, shortSkill.Value);
        Assert.True(shortSkill.AllowSelf);

        var hiddenSkill = content.SkillFor(new CategoryId("hidden_weapon"));
        Assert.NotNull(hiddenSkill);
        Assert.Equal(TargetMode.Random, hiddenSkill!.TargetMode);
        Assert.Equal(2, hiddenSkill.MaxTargets);
    }

    [Fact]
    public void InvalidJsonReturnsInvalidJsonError()
    {
        var result = ContentLoader.LoadFromJson("{ not valid json");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.InvalidJson);
    }

    [Fact]
    public void MinimalFixtureIsValid()
    {
        var result = ContentLoader.LoadFromJson(TestSupport.MinimalPackJson());

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.NotNull(result.Content);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void DuplicateCategoryIdIsRejected()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        root["categories"]!.AsArray().Add(JsonNode.Parse("""{"id":"cat","name":"重复类别"}"""));

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.DuplicateId);
    }

    [Fact]
    public void CharacterUnknownCategoryIsRejected()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        root["characters"]![0]!["allowedCategories"] = new JsonArray("missing_category");

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.UnknownReference);
    }

    [Fact]
    public void InvalidSkillTargetingIsRejected()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        root["skills"]![0]!["effect"] = "Heal";

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.InvalidSkillTargeting);
    }

    [Fact]
    public void DuplicateSkillForCategoryIsRejected()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        root["skills"]!.AsArray().Add(JsonNode.Parse("""
            {
              "id": "s2",
              "category": "cat",
              "name": "第二技能",
              "effect": "Damage",
              "targetSide": "Enemy",
              "range": 1,
              "targetMode": "Single",
              "value": 2,
              "maxTargets": 1,
              "allowSelf": false
            }
            """));

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.DuplicateSkillForCategory);
    }

    [Fact]
    public void TooFewCharactersForHandsIsRejected()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        root["ruleset"]!["handSize"] = 4;

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.TooFewCharacters);
    }

    [Fact]
    public void InfeasibleEquipmentPoolIsRejected()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        var weapons = root["weapons"]!.AsArray();
        while (weapons.Count > 2)
            weapons.RemoveAt(weapons.Count - 1);

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.InfeasibleEquipment);
    }

    [Fact]
    public void RulesetRequiresUnitsPerSideToEqualCellsPerSide()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        root["ruleset"]!["unitsPerSide"] = 2;

        var result = ContentLoader.LoadFromJson(root.ToJsonString());

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == ContentErrorCode.InvalidRuleset);
    }
}

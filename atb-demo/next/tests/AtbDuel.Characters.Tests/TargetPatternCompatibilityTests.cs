using System.Text.Json.Nodes;
using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// G2/G3：新内容只写新目标模式字段；旧字段只在加载与兼容投影时读取，
/// 并收敛到唯一的 <see cref="TargetPatternDefinition"/> 语义入口。
/// </summary>
public sealed class TargetPatternCompatibilityTests
{
    private static string BasePackJson()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "content", "base.v2.json"));
        return File.ReadAllText(path);
    }

    [Fact]
    public void New_skill_tier_can_declare_only_new_target_fields_and_round_trips_without_legacy_fields()
    {
        var json = JsonNode.Parse(BasePackJson())!;
        var tier = json["skills"]![0]!["powerTiers"]![0]!.AsObject();
        tier.Remove("targetSide");
        tier.Remove("canSelectTargetsBehindUnits");
        tier["affected"] = "Both";
        tier["blocker"] = "FirstUnit";
        tier["centerAnchored"] = true;

        var parsed = ContentPackV2Codec.Parse(json.ToJsonString());
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + "@" + e.Path)));
        var definition = parsed.Document!.Skills[0].PowerTiers![0];
        Assert.Equal(PatternAffectedSide.Both, definition.EffectiveAffected);
        Assert.Equal(PatternBlockerRule.FirstUnit, definition.EffectiveBlocker);

        var pattern = TargetPatternDefinition.FromSkillTier(definition);
        Assert.False(pattern.LegacyUnitSelection);
        Assert.Equal(PatternBlockerRule.FirstUnit, pattern.Blocker);
        Assert.True(pattern.CenterAnchored);

        var canonical = ContentPackV2Codec.Serialize(parsed.Document!);
        var reparsed = JsonNode.Parse(canonical)!;
        var written = reparsed["skills"]![0]!["powerTiers"]![0]!.AsObject();
        Assert.False(written.ContainsKey("targetSide"));
        Assert.False(written.ContainsKey("canSelectTargetsBehindUnits"));
        Assert.Equal("Both", written["affected"]!.GetValue<string>());
        Assert.Equal("FirstUnit", written["blocker"]!.GetValue<string>());
    }

    [Fact]
    public void New_weapon_can_declare_blocker_without_legacy_field_and_keeps_effective_semantics()
    {
        var json = JsonNode.Parse(BasePackJson())!;
        var weapon = json["weapons"]![0]!.AsObject();
        weapon.Remove("canSelectTargetsBehindUnits");
        weapon["blocker"] = "FirstUnit";

        var parsed = ContentPackV2Codec.Parse(json.ToJsonString());
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + "@" + e.Path)));
        var definition = parsed.Document!.Weapons[0];
        Assert.Equal(PatternBlockerRule.FirstUnit, definition.EffectiveBlocker);
        var pattern = TargetPatternDefinition.FromWeapon(definition);
        Assert.Equal(PatternBlockerRule.FirstUnit, pattern.Blocker);
        Assert.Equal(definition.EffectiveAffected, pattern.Affected);
    }

    [Fact]
    public void Legacy_skill_tier_maps_once_to_explicit_legacy_compatibility_state()
    {
        var json = JsonNode.Parse(BasePackJson())!;
        var tier = json["skills"]![0]!["powerTiers"]![0]!.AsObject();
        tier.Remove("affected");
        tier.Remove("centerAnchored");
        tier["targetSide"] = "Enemy";
        tier["canSelectTargetsBehindUnits"] = false;

        var parsed = ContentPackV2Codec.Parse(json.ToJsonString());
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + "@" + e.Path)));
        var definition = parsed.Document!.Skills[0].PowerTiers![0];
        var pattern = TargetPatternDefinition.FromSkillTier(definition);
        Assert.True(pattern.LegacyUnitSelection);
        Assert.Equal(PatternAffectedSide.Enemy, pattern.Affected);
        Assert.Equal(PatternBlockerRule.FirstUnit, pattern.Blocker);

        var canonical = ContentPackV2Codec.Serialize(parsed.Document!);
        var written = JsonNode.Parse(canonical)!["skills"]![0]!["powerTiers"]![0]!.AsObject();
        Assert.Equal("Enemy", written["targetSide"]!.GetValue<string>());
        Assert.False(written["canSelectTargetsBehindUnits"]!.GetValue<bool>());
    }

    [Fact]
    public void Skill_tier_without_either_affected_or_legacy_target_side_is_rejected()
    {
        var json = JsonNode.Parse(BasePackJson())!;
        var tier = json["skills"]![0]!["powerTiers"]![0]!.AsObject();
        tier.Remove("targetSide");
        tier.Remove("affected");

        var parsed = ContentPackV2Codec.Parse(json.ToJsonString());
        Assert.False(parsed.Ok);
        Assert.Contains(parsed.Errors, error => error.Code == "skill.targetSide.required");
    }
}

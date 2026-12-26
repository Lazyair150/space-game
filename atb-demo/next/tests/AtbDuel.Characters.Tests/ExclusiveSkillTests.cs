using System.Text.Json.Nodes;
using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// Covers exclusive character skills: ownership is declared once on the skill definition
/// (<see cref="SkillDefinition.ExclusiveRoleIds"/>); an omitted list means a general character
/// skill open to every role. There is no separate rule table between roles and skills.
/// </summary>
public sealed class ExclusiveSkillTests
{
    private static string NextRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.Next.slnx")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate next/AtbDuel.Next.slnx from " + AppContext.BaseDirectory);
        }
    }

    private static string BaseJson => File.ReadAllText(Path.Combine(NextRoot, "content", "base.v2.json"));

    private static ContentPackV2 ParseBase()
    {
        var parsed = ContentPackV2Codec.Parse(BaseJson);
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + "@" + e.Path + ": " + e.Message)));
        return Assert.IsType<ContentPackV2>(parsed.Document);
    }

    private static string Profile(SkillDefinition skill)
        => string.Join(
            "|",
            skill.PowerTiers!.Select(tier =>
                tier.Effect + "/" + tier.TargetSide + "/" + tier.TargetMode + "/" + tier.Range + "/" + tier.MaxTargets).ToArray());

    private static JsonObject SkillNode(JsonObject root, string skillId)
        => root["skills"]!.AsArray().OfType<JsonObject>()
            .First(item => item["id"]!.GetValue<string>() == skillId);

    [Fact]
    public void Every_role_owns_exactly_one_exclusive_character_skill()
    {
        var pack = ParseBase();
        var exclusive = pack.Skills.Where(skill => skill.ExclusiveRoleIds is { Count: > 0 }).ToArray();

        var worldEnabledRoles = pack.Roles.Where(role => role.World is not null).ToArray();
        Assert.Equal(worldEnabledRoles.Length, exclusive.Length);
        Assert.All(exclusive, skill =>
        {
            Assert.Equal(SkillKind.Character, skill.Kind);
            Assert.Single(skill.ExclusiveRoleIds!);
        });

        foreach (var role in worldEnabledRoles)
        {
            var owned = exclusive.Where(skill => skill.ExclusiveRoleIds!.Contains(role.Id, StringComparer.Ordinal)).ToArray();
            Assert.Single(owned);
        }

        // A worldless combat-only role has no exclusive resource-domain skill.
        foreach (var role in pack.Roles.Where(role => role.World is null))
        {
            Assert.DoesNotContain(exclusive, skill => skill.ExclusiveRoleIds!.Contains(role.Id, StringComparer.Ordinal));
        }

        // The same role may not be listed twice in one skill and one skill owns a single role in base content.
        Assert.Equal(exclusive.Length, exclusive.Select(skill => skill.ExclusiveRoleIds![0]).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Exclusive_skills_have_effect_profiles_no_other_skill_has()
    {
        var pack = ParseBase();
        var exclusiveIds = pack.Skills
            .Where(skill => skill.ExclusiveRoleIds is { Count: > 0 })
            .Select(skill => skill.Id)
            .ToHashSet(StringComparer.Ordinal);
        var signatures = pack.Skills.Where(skill => exclusiveIds.Contains(skill.Id)).ToArray();

        Assert.Equal(pack.Roles.Count(role => role.World is not null), signatures.Length);

        // 7.8.3 criterion: an exclusive skill must carry a rule no other skill has, otherwise it is
        // a table row instead of a capability.
        var profiles = signatures.Select(Profile).ToArray();
        Assert.Equal(profiles.Length, profiles.Distinct(StringComparer.Ordinal).Count());

        var generalProfiles = pack.Skills
            .Where(skill => !exclusiveIds.Contains(skill.Id))
            .Select(Profile)
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(profiles, profile => Assert.DoesNotContain(profile, generalProfiles));
    }

    [Fact]
    public void Exclusive_ownership_validation_rejects_unknown_role_weapon_skill_empty_and_duplicates()
    {
        var unknownRole = JsonNode.Parse(BaseJson)!.AsObject();
        SkillNode(unknownRole, "sk_sig_c01")["exclusiveRoleIds"] = new JsonArray("c99");
        AssertError(unknownRole.ToJsonString(), "skill.exclusive.role.unknown");

        var weaponSkill = JsonNode.Parse(BaseJson)!.AsObject();
        SkillNode(weaponSkill, "sk_axe")["exclusiveRoleIds"] = new JsonArray("c01");
        AssertError(weaponSkill.ToJsonString(), "skill.exclusive.kind");

        var empty = JsonNode.Parse(BaseJson)!.AsObject();
        SkillNode(empty, "sk_sig_c01")["exclusiveRoleIds"] = new JsonArray();
        AssertError(empty.ToJsonString(), "skill.exclusive.empty");

        var duplicate = JsonNode.Parse(BaseJson)!.AsObject();
        SkillNode(duplicate, "sk_sig_c01")["exclusiveRoleIds"] = new JsonArray("c01", "c01");
        AssertError(duplicate.ToJsonString(), "skill.exclusive.role.duplicate");

        var blank = JsonNode.Parse(BaseJson)!.AsObject();
        SkillNode(blank, "sk_sig_c01")["exclusiveRoleIds"] = new JsonArray(" ");
        AssertError(blank.ToJsonString(), "skill.exclusive.role.empty");
    }

    private static void AssertError(string json, string expectedCode)
    {
        var parsed = ContentPackV2Codec.Parse(json);
        Assert.False(parsed.Ok);
        Assert.Contains(parsed.Errors, e => e.Code == expectedCode);
    }
}

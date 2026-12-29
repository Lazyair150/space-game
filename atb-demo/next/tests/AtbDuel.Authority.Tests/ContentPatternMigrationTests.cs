using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// 真实内容包驱动的统一目标选取模式回归：存量定义迁移后，已有个体实例无需改存档
/// 即随定义编译出新的效果与描述；连通直线战场概念同样经单点编译进入内核。
/// </summary>
public sealed class ContentPatternMigrationTests
{
    private static ContentPackV2 LoadPack()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + ": " + e.Message)));
                return Assert.IsType<ContentPackV2>(parsed.Document);
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("content/base.v2.json was not found.");
    }

    private static readonly ContentPackV2 Pack = LoadPack();

    [Fact]
    public void Migrated_weapon_compiles_to_centered_group_slider_pattern()
    {
        var definition = Pack.Weapons.Single(item => item.Id == "w17");
        var projected = WeaponCompiler.ToProjectedWeapon(definition);

        Assert.Equal(5, projected.Range);
        Assert.Equal(3, projected.PatternWidth);
        Assert.Equal(ProjectedPatternAffectedSide.Enemy, projected.Affected);
        Assert.True(projected.CenterAnchored);
        Assert.True(projected.RequiresOccupant);
        Assert.Equal(ProjectedBlockerRule.None, projected.Blocker);
    }

    [Fact]
    public void Migrated_skills_compile_meteor_ray_and_ally_heal_patterns()
    {
        var meteor = Pack.Skills.Single(item => item.Id == "sk_sig_c08");
        var ray = Pack.Skills.Single(item => item.Id == "sk_sig_c03");
        var heal = Pack.Skills.Single(item => item.Id == "sk_role_hidden");

        var meteorProjection = AuthoritySkillCatalog.ToProjectedOrderSkill(meteor, meteor.PowerTiers![0]);
        Assert.Equal(3, meteorProjection.PatternWidth);
        Assert.Equal(ProjectedPatternAffectedSide.Both, meteorProjection.Affected);
        Assert.False(meteorProjection.RequiresOccupant);
        Assert.True(meteorProjection.CenterAnchored);
        Assert.Equal(ProjectedBlockerRule.None, meteorProjection.Blocker);

        var rayProjection = AuthoritySkillCatalog.ToProjectedOrderSkill(ray, ray.PowerTiers![0]);
        Assert.Equal(1, rayProjection.PatternWidth);
        Assert.Equal(ProjectedPatternAffectedSide.Enemy, rayProjection.Affected);
        Assert.True(rayProjection.CenterAnchored);
        Assert.Equal(ProjectedBlockerRule.FirstEligible, rayProjection.Blocker);

        var healProjection = AuthoritySkillCatalog.ToProjectedOrderSkill(heal, heal.PowerTiers![0]);
        Assert.Equal(3, healProjection.PatternWidth);
        Assert.Equal(ProjectedPatternAffectedSide.Ally, healProjection.Affected);
        Assert.True(healProjection.AllowSelf);
        Assert.True(healProjection.CenterAnchored);
        Assert.Equal(ProjectedSkillEffect.Heal, healProjection.Effect);
    }
}

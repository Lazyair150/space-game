using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentToolV2Tests
{
    private static ContentPackV2 LoadPack()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "content", "base.v2.json"));
        var result = ContentPackV2Codec.Parse(File.ReadAllText(path));
        Assert.True(result.Ok, string.Join("; ", result.Errors.Select(e => e.Code + "@" + e.Path)));
        return result.Document!;
    }

    [Fact]
    public void Base_content_pack_has_ten_domain_roles_and_one_worldless_role_twenty_two_three_level_skills_and_twelve_order_presets()
    {
        var document = LoadPack();
        Assert.Equal("2.12.0", document.ContentVersion);
        Assert.Equal(11, document.Roles.Count);
        Assert.Equal(10, document.Roles.Where(role => role.World is not null).Select(role => (role.World!.Shape, role.World!.Liquid)).Distinct().Count());
        var worldlessRole = document.Roles.Single(role => role.Id == "c11");
        Assert.Null(worldlessRole.World);
        var worldlessDefaults = Assert.IsType<RoleConstructDefaults>(worldlessRole.Defaults);
        Assert.Empty(worldlessDefaults.ProducerIds);
        Assert.Empty(worldlessDefaults.ArmorIds ?? []);
        Assert.Equal(string.Empty, worldlessDefaults.WorkbenchId);
        Assert.Equal(string.Empty, worldlessDefaults.CurrentWeaponId);
        Assert.Equal(string.Empty, worldlessDefaults.ReserveWeaponId);
        Assert.Equal(7, document.WeaponCategories.Count);
        Assert.Equal(22, document.Weapons.Count);
        Assert.Equal(7, document.ArmorLibrary.Count);
        Assert.All(document.ArmorLibrary, armor => Assert.True(armor.PhysicalArmor > 0 || armor.MagicArmor > 0));
        Assert.Equal(22, document.Skills.Count);
        Assert.All(document.Skills, skill =>
        {
            Assert.Equal(3, skill.PowerTiers!.Count);
            Assert.Equal([1, 2, 3], skill.PowerTiers.OrderBy(tier => tier.Level).Select(tier => tier.Level).ToArray());
        });
        Assert.Equal(12, document.OrderLibrary.Count);
        Assert.All(document.OrderLibrary, order => Assert.Equal(OrderType.A, order.Type));
        Assert.Equal(20, ContentBalanceAnalyzer.DistinctProducers(document.Pack).Count);
        Assert.Equal(3, ContentBalanceAnalyzer.DistinctWorkbenches(document.Pack).Count);
        Assert.Equal(12, ContentBalanceAnalyzer.DistinctOrders(document.Pack).Count);
        Assert.Equal(6, document.Pack.Skills.Select(skill => skill.Category).Distinct().Count());
        Assert.Equal(22, document.Pack.Skills.Select(skill => (skill.Kind, skill.Id)).Distinct().Count());
    }

    [Fact]
    public void Base_combat_demo_uses_grade_table_category_combo_defaults_and_skill_attack_profiles()
    {
        var document = LoadPack();
        Assert.Equal("2.13.0", document.Version);
        Assert.Equal(
            new[] { 900, 800, 700, 600, 500, 400 },
            document.AttackAttributeGrades.OrderBy(item => item.Grade)
                .Select(item => item.AttributeCoefficientBasisPoints).ToArray());

        Assert.All(document.Weapons, weapon => Assert.NotNull(weapon.AttributeGrade));
        Assert.Contains(document.Weapons, weapon => weapon.HitCountInheritedFromCategory);
        Assert.Contains(document.Weapons, weapon => weapon.SegmentMultipliersInheritedFromCategory);
        Assert.Equal(16, document.Weapons.Count(weapon => weapon.HitCountInheritedFromCategory));

        var damageTiers = document.Skills.SelectMany(skill => skill.PowerTiers!)
            .Where(tier => tier.Effect == SkillEffect.Damage).ToArray();
        var healTiers = document.Skills.SelectMany(skill => skill.PowerTiers!)
            .Where(tier => tier.Effect == SkillEffect.Heal).ToArray();
        Assert.Equal(54, damageTiers.Length);
        Assert.Equal(12, healTiers.Length);
        Assert.All(damageTiers, tier =>
        {
            Assert.Equal(SkillAttackKind.Physical, tier.AttackKind);
            Assert.NotNull(tier.AttributeGrade);
            Assert.Equal(tier.Value, tier.EffectiveEffects.Sum(effect => effect.Amount));
        });
        Assert.All(healTiers, tier =>
        {
            Assert.Null(tier.AttackKind);
            Assert.Null(tier.AttributeGrade);
        });
        Assert.Contains(damageTiers, tier => tier.HitCount == 3
            && tier.SegmentMultipliersBasisPoints!.SequenceEqual([4500, 3000, 2500]));
        Assert.Contains(damageTiers, tier => tier.HitCount == 2
            && tier.SegmentMultipliersBasisPoints!.SequenceEqual([6000, 4000]));
    }

    [Fact]
    public void Content_round_trips_canonically_and_balance_report_is_deterministic()
    {
        var document = LoadPack();
        var serialized = ContentPackV2Codec.Serialize(document);
        var reparsed = ContentPackV2Codec.Parse(serialized);
        Assert.True(reparsed.Ok);
        Assert.Equal(document.ContentVersion, reparsed.Document!.ContentVersion);
        Assert.Equal(ContentPackV2Codec.ComputeHash(document), ContentPackV2Codec.ComputeHash(reparsed.Document));

        var report = ContentBalanceAnalyzer.Analyze(document);
        Assert.Equal(11, report.RoleCount);
        Assert.Equal(12, report.OrderCount);
        Assert.Equal(report.ReportDigest, ContentBalanceAnalyzer.Analyze(LoadPack()).ReportDigest);
        Assert.All(report.Orders, order => Assert.True(order.TotalJars >= 1));
    }

    [Fact]
    public void Skill_attack_source_and_segment_multipliers_round_trip_through_content_json()
    {
        var document = LoadPack();
        var original = document.Skills[0];
        var updated = original with
        {
            PowerTiers = original.PowerTiers!.Select(tier => tier with
            {
                Effect = SkillEffect.Damage,
                TargetSide = SkillTargetSide.Enemy,
                TargetMode = WeaponTargetMode.Single,
                MaxTargets = 1,
                AllowSelf = false,
                Effects = [new SkillEffectComponent(DamageChannel.Fire, tier.Value)],
                AttackKind = SkillAttackKind.Magic,
                AttributeGrade = null,
                AttributeCoefficientBasisPoints = 750,
                HitCount = 2,
                SegmentMultipliersBasisPoints = [6000, 4000],
            }).ToArray(),
        };
        var modified = document with
        {
            Pack = document.Pack with
            {
                Skills = document.Skills.Select(item => item.Id == original.Id ? updated : item).ToArray(),
            },
        };

        var parsed = ContentPackV2Codec.Parse(ContentPackV2Codec.Serialize(modified));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + "@" + error.Path)));
        var restored = parsed.Document!.Skills.Single(item => item.Id == original.Id).PowerTiers![0];
        Assert.Equal(SkillAttackKind.Magic, restored.AttackKind);
        Assert.Equal(750, restored.AttributeCoefficientBasisPoints);
        Assert.Equal(2, restored.HitCount);
        Assert.Equal([6000, 4000], restored.SegmentMultipliersBasisPoints);
    }



    [Fact]
    public void Weapon_category_combo_defaults_are_inherited_and_round_trip_without_becoming_weapon_overrides()
    {
        var document = LoadPack();
        var original = document.Weapons[0];
        var category = document.WeaponCategories.Single(item => item.Id == original.Category);
        var defaults = category with
        {
            DefaultHitCount = 2,
            DefaultSegmentMultipliersBasisPoints = [6000, 4000],
        };
        var inheritedWeapon = original with
        {
            HitCount = 2,
            SegmentMultipliersBasisPoints = [6000, 4000],
            HitCountInheritedFromCategory = true,
            SegmentMultipliersInheritedFromCategory = true,
        };
        var modified = document with
        {
            Pack = document.Pack with
            {
                WeaponCategories = document.WeaponCategories.Select(item => item.Id == category.Id ? defaults : item).ToArray(),
                Weapons = document.Weapons.Select(item => item.Id == original.Id ? inheritedWeapon : item).ToArray(),
            },
        };

        var json = ContentPackV2Codec.Serialize(modified);
        var parsed = ContentPackV2Codec.Parse(json);
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + "@" + error.Path)));
        var restoredCategory = parsed.Document!.WeaponCategories.Single(item => item.Id == category.Id);
        var restoredWeapon = parsed.Document.Weapons.Single(item => item.Id == original.Id);
        Assert.Equal(2, restoredCategory.DefaultHitCount);
        Assert.Equal([6000, 4000], restoredCategory.DefaultSegmentMultipliersBasisPoints);
        Assert.Equal(2, restoredWeapon.HitCount);
        Assert.Equal([6000, 4000], restoredWeapon.SegmentMultipliersBasisPoints);
        Assert.True(restoredWeapon.HitCountInheritedFromCategory);
        Assert.True(restoredWeapon.SegmentMultipliersInheritedFromCategory);
    }

    [Fact]
    public void Weapon_category_combo_defaults_support_independent_overrides_and_skip_mismatched_multiplier_inheritance()
    {
        var document = LoadPack();
        var original = document.Weapons[0] with { TargetMode = WeaponTargetMode.Single };
        var category = document.WeaponCategories.Single(item => item.Id == original.Category) with
        {
            DefaultHitCount = 2,
            DefaultSegmentMultipliersBasisPoints = [6000, 4000],
        };

        var explicitHitCount = original with
        {
            Id = original.Id + "-explicit-count",
            Name = original.Name + " explicit count",
            HitCount = 2,
            HitCountInheritedFromCategory = false,
            SegmentMultipliersBasisPoints = [6000, 4000],
            SegmentMultipliersInheritedFromCategory = true,
        };
        var explicitMultipliers = original with
        {
            Id = original.Id + "-explicit-multipliers",
            Name = original.Name + " explicit multipliers",
            HitCount = 2,
            HitCountInheritedFromCategory = true,
            SegmentMultipliersBasisPoints = [7000, 3000],
            SegmentMultipliersInheritedFromCategory = false,
        };
        var mismatchedCount = original with
        {
            Id = original.Id + "-mismatched-count",
            Name = original.Name + " mismatched count",
            HitCount = 3,
            HitCountInheritedFromCategory = false,
            SegmentMultipliersBasisPoints = null,
            SegmentMultipliersInheritedFromCategory = false,
        };

        var modified = document with
        {
            Pack = document.Pack with
            {
                WeaponCategories = document.WeaponCategories
                    .Select(item => item.Id == category.Id ? category : item)
                    .ToArray(),
                Weapons =
                [
                    .. document.Weapons,
                    explicitHitCount,
                    explicitMultipliers,
                    mismatchedCount,
                ],
            },
        };

        var parsed = ContentPackV2Codec.Parse(ContentPackV2Codec.Serialize(modified));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + "@" + error.Path)));

        var restoredExplicitCount = parsed.Document!.Weapons.Single(item => item.Id == explicitHitCount.Id);
        Assert.Equal(2, restoredExplicitCount.HitCount);
        Assert.False(restoredExplicitCount.HitCountInheritedFromCategory);
        Assert.Equal([6000, 4000], restoredExplicitCount.SegmentMultipliersBasisPoints);
        Assert.True(restoredExplicitCount.SegmentMultipliersInheritedFromCategory);

        var restoredExplicitMultipliers = parsed.Document.Weapons.Single(item => item.Id == explicitMultipliers.Id);
        Assert.Equal(2, restoredExplicitMultipliers.HitCount);
        Assert.True(restoredExplicitMultipliers.HitCountInheritedFromCategory);
        Assert.Equal([7000, 3000], restoredExplicitMultipliers.SegmentMultipliersBasisPoints);
        Assert.False(restoredExplicitMultipliers.SegmentMultipliersInheritedFromCategory);

        var restoredMismatchedCount = parsed.Document.Weapons.Single(item => item.Id == mismatchedCount.Id);
        Assert.Equal(3, restoredMismatchedCount.HitCount);
        Assert.False(restoredMismatchedCount.HitCountInheritedFromCategory);
        Assert.Null(restoredMismatchedCount.SegmentMultipliersBasisPoints);
        Assert.False(restoredMismatchedCount.SegmentMultipliersInheritedFromCategory);
    }

    [Fact]
    public void Attack_attribute_grade_table_resolves_weapon_and_skill_coefficients_without_hardcoding_balance_values()
    {
        const int syntheticCoefficient = 2345;
        var document = LoadPack();
        var originalWeapon = document.Weapons[0] with
        {
            AttributeGrade = AttackAttributeGrade.S,
            PhysicalCoefficientBasisPoints = syntheticCoefficient,
        };
        var originalSkill = document.Skills[0] with
        {
            PowerTiers = document.Skills[0].PowerTiers!.Select(tier => tier with
            {
                Effect = SkillEffect.Damage,
                TargetSide = SkillTargetSide.Enemy,
                TargetMode = WeaponTargetMode.Single,
                MaxTargets = 1,
                AllowSelf = false,
                Effects = [new SkillEffectComponent(DamageChannel.Fire, tier.Value)],
                AttackKind = SkillAttackKind.Magic,
                AttributeGrade = AttackAttributeGrade.S,
                AttributeCoefficientBasisPoints = syntheticCoefficient,
            }).ToArray(),
        };
        var modified = document with
        {
            Pack = document.Pack with
            {
                AttackAttributeGrades = document.AttackAttributeGrades
                    .Select(mapping => mapping.Grade == AttackAttributeGrade.S
                        ? new AttackAttributeGradeDefinition(AttackAttributeGrade.S, syntheticCoefficient)
                        : mapping)
                    .ToArray(),
                Weapons = document.Weapons.Select(item => item.Id == originalWeapon.Id ? originalWeapon : item).ToArray(),
                Skills = document.Skills.Select(item => item.Id == originalSkill.Id ? originalSkill : item).ToArray(),
            },
        };

        var json = ContentPackV2Codec.Serialize(modified);
        var parsed = ContentPackV2Codec.Parse(json);
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + "@" + error.Path)));
        Assert.Equal(syntheticCoefficient, parsed.Document!.Weapons.Single(item => item.Id == originalWeapon.Id).PhysicalCoefficientBasisPoints);
        Assert.All(parsed.Document.Skills.Single(item => item.Id == originalSkill.Id).PowerTiers!,
            tier => Assert.Equal(syntheticCoefficient, tier.AttributeCoefficientBasisPoints));
        Assert.Equal(AttackAttributeGrade.S, parsed.Document.Weapons.Single(item => item.Id == originalWeapon.Id).AttributeGrade);

        var invalidOrder = modified with
        {
            Pack = modified.Pack with
            {
                AttackAttributeGrades = modified.AttackAttributeGrades
                    .Select(mapping => mapping.Grade switch
                    {
                        AttackAttributeGrade.S => new AttackAttributeGradeDefinition(AttackAttributeGrade.S, 1000),
                        AttackAttributeGrade.A => new AttackAttributeGradeDefinition(AttackAttributeGrade.A, 2000),
                        _ => mapping,
                    })
                    .ToArray(),
            },
        };
        var invalidParsed = ContentPackV2Codec.Parse(ContentPackV2Codec.Serialize(invalidOrder));
        Assert.False(invalidParsed.Ok);
        Assert.Contains(invalidParsed.Errors, error => error.Code == "pack.attackAttributeGrade.order");
    }

    [Fact]
    public void Base_content_declares_front_line_occlusion_per_weapon_and_skill_semantics()
    {
        var document = LoadPack();

        Assert.False(document.Weapons.Single(item => item.Id == "w01").CanSelectTargetsBehindUnits);
        Assert.False(document.Weapons.Single(item => item.Id == "w06").CanSelectTargetsBehindUnits);
        Assert.True(document.Weapons.Single(item => item.Id == "w09").CanSelectTargetsBehindUnits);
        Assert.True(document.Weapons.Single(item => item.Id == "w12").CanSelectTargetsBehindUnits);
        Assert.True(document.Weapons.Single(item => item.Id == "w20").CanSelectTargetsBehindUnits);

        Assert.All(document.Skills.Single(item => item.Id == "sk_sword").PowerTiers!,
            tier => Assert.False(tier.CanSelectTargetsBehindUnits));
        Assert.All(document.Skills.Single(item => item.Id == "sk_hidden").PowerTiers!,
            tier => Assert.True(tier.CanSelectTargetsBehindUnits));
        Assert.All(document.Skills.Single(item => item.Id == "sk_sig_c01").PowerTiers!,
            tier => Assert.False(tier.CanSelectTargetsBehindUnits));
        Assert.All(document.Skills.Single(item => item.Id == "sk_bow").PowerTiers!,
            tier => Assert.True(tier.CanSelectTargetsBehindUnits));
        Assert.All(document.Skills.Single(item => item.Id == "sk_spear").PowerTiers!,
            tier => Assert.True(tier.CanSelectTargetsBehindUnits));
        Assert.All(document.Skills.Single(item => item.Id == "sk_role_axe").PowerTiers!,
            tier => Assert.True(tier.CanSelectTargetsBehindUnits));
        Assert.All(document.Skills.Single(item => item.Id == "sk_role_spear").PowerTiers!,
            tier => Assert.False(tier.CanSelectTargetsBehindUnits));
        // sk_sig_c03「裂地」已迁移为中心格锚定的射线形态：首个受影响敌人截断。
        Assert.All(document.Skills.Single(item => item.Id == "sk_sig_c03").PowerTiers!,
            tier => Assert.False(tier.CanSelectTargetsBehindUnits));
    }

    [Fact]
    public void Weapon_and_skill_target_occlusion_settings_round_trip_through_content_json()
    {
        var document = LoadPack();
        var originalWeapon = document.Weapons[0] with { CanSelectTargetsBehindUnits = false };
        var originalSkill = document.Skills[0] with
        {
            PowerTiers = document.Skills[0].PowerTiers!
                .Select(tier => tier with { CanSelectTargetsBehindUnits = false })
                .ToArray(),
        };
        var modified = document with
        {
            Pack = document.Pack with
            {
                Weapons = document.Weapons.Select(item => item.Id == originalWeapon.Id ? originalWeapon : item).ToArray(),
                Skills = document.Skills.Select(item => item.Id == originalSkill.Id ? originalSkill : item).ToArray(),
            },
        };

        var parsed = ContentPackV2Codec.Parse(ContentPackV2Codec.Serialize(modified));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + "@" + error.Path)));
        Assert.False(parsed.Document!.Weapons.Single(item => item.Id == originalWeapon.Id).CanSelectTargetsBehindUnits);
        Assert.All(parsed.Document.Skills.Single(item => item.Id == originalSkill.Id).PowerTiers!,
            tier => Assert.False(tier.CanSelectTargetsBehindUnits));
    }

    [Fact]
    public void Migrated_content_patterns_round_trip_with_center_anchoring_and_friendly_fire()
    {
        var document = LoadPack();
        var parsed = ContentPackV2Codec.Parse(ContentPackV2Codec.Serialize(document));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + "@" + error.Path)));
        var reparsed = parsed.Document!;

        var slider = reparsed.Weapons.Single(item => item.Id == "w17");
        Assert.True(slider.CenterAnchored);
        Assert.Equal(3, slider.PatternWidth);
        Assert.Equal(PatternAffectedSide.Enemy, slider.EffectiveAffected);
        Assert.True(slider.RequiresOccupant);

        var meteor = reparsed.Skills.Single(item => item.Id == "sk_sig_c08");
        Assert.All(meteor.PowerTiers!, tier =>
        {
            Assert.True(tier.CenterAnchored);
            Assert.Equal(3, tier.PatternWidth);
            Assert.Equal(PatternAffectedSide.Both, tier.EffectiveAffected);
            Assert.False(tier.RequiresOccupant);
        });

        var ray = reparsed.Skills.Single(item => item.Id == "sk_sig_c03");
        Assert.All(ray.PowerTiers!, tier =>
        {
            Assert.True(tier.CenterAnchored);
            Assert.Equal(1, tier.PatternWidth);
            Assert.False(tier.CanSelectTargetsBehindUnits);
        });

        var heal = reparsed.Skills.Single(item => item.Id == "sk_role_hidden");
        Assert.All(heal.PowerTiers!, tier =>
        {
            Assert.True(tier.CenterAnchored);
            Assert.Equal(3, tier.PatternWidth);
            Assert.Equal(PatternAffectedSide.Ally, tier.EffectiveAffected);
        });
    }
}

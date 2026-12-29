using AtbDuel.Characters;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class SkillEquipmentTests
{
    private static SkillInstance PublicSkill(string id, SkillKind kind) =>
        new(
            new SkillInstanceId(id),
            $"definition:{id}",
            kind,
            []);

    [Fact]
    public void Public_skill_library_holds_character_and_weapon_instances_together()
    {
        var characterSkill = PublicSkill("skill:character:1", SkillKind.Character);
        var weaponSkill = PublicSkill("skill:weapon:1", SkillKind.Weapon);

        var inventory = new SkillLibrary([characterSkill, weaponSkill]);

        Assert.Equal(2, inventory.Instances.Count);
        Assert.Same(characterSkill, inventory.Instances.Single(skill => skill.Id == characterSkill.Id));
        Assert.Same(weaponSkill, inventory.Instances.Single(skill => skill.Id == weaponSkill.Id));
    }

    [Fact]
    public void Installing_skill_adds_a_reference_without_removing_or_copying_inventory_instance()
    {
        var original = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([original]);
        var registry = new SkillInstallationRegistry();
        var slots = new SkillSlotCollection("weapon:instance:1", SkillKind.Weapon, 2, registry);

        var result = slots.Install(0, original.Id, inventory);

        Assert.True(result.Accepted);
        Assert.Equal(original.Id, slots.Slots[0].InstalledSkillId);
        Assert.True(inventory.TryGet(original.Id, out var stillInInventory));
        Assert.Same(original, stillInInventory);
        Assert.Same(original, Assert.Single(slots.ResolveInstalled(inventory)));
        Assert.Equal("weapon:instance:1/skill-slot:1", registry.TryGetInstallation(original.Id, out var address) ? address.ToString() : null);
        Assert.Equal(new ConceptRef(ConceptKind.Skill, original.Id.Value), slots.Slots[0].Member);
        var installation = Assert.Single(slots.ResolveInstallations(inventory));
        Assert.Equal("skill-slot:1", installation.SlotId);
        Assert.Same(original, installation.Skill);
        Assert.Equal(new ConceptRef(ConceptKind.Skill, original.Id.Value, original.DefinitionId), installation.Member);
    }

    [Fact]
    public void Role_slot_rejects_weapon_skill_and_weapon_slot_rejects_character_skill()
    {
        var characterSkill = PublicSkill("skill:character:1", SkillKind.Character);
        var weaponSkill = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([characterSkill, weaponSkill]);
        var registry = new SkillInstallationRegistry();
        var roleSlots = new SkillSlotCollection("role:1", SkillKind.Character, 1, registry);
        var weaponSlots = new SkillSlotCollection("weapon:1", SkillKind.Weapon, 1, registry);

        Assert.Equal(SkillSlotRejectCode.SkillKindMismatch, roleSlots.Install(0, weaponSkill.Id, inventory).Reject);
        Assert.Equal(SkillSlotRejectCode.SkillKindMismatch, weaponSlots.Install(0, characterSkill.Id, inventory).Reject);
        Assert.All(roleSlots.Slots, slot => Assert.Null(slot.InstalledSkillId));
        Assert.All(weaponSlots.Slots, slot => Assert.Null(slot.InstalledSkillId));
    }

    [Fact]
    public void One_skill_instance_cannot_be_installed_in_two_slots_in_the_same_loadout()
    {
        var skill = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([skill]);
        var registry = new SkillInstallationRegistry();
        var currentWeapon = new SkillSlotCollection("weapon:current", SkillKind.Weapon, 1, registry);
        var reserveWeapon = new SkillSlotCollection("weapon:reserve", SkillKind.Weapon, 1, registry);

        Assert.True(currentWeapon.Install(0, skill.Id, inventory).Accepted);
        var duplicate = reserveWeapon.Install(0, skill.Id, inventory);

        Assert.False(duplicate.Accepted);
        Assert.Equal(SkillSlotRejectCode.SkillAlreadyInstalled, duplicate.Reject);
        Assert.Equal("weapon:current/skill-slot:1", duplicate.ExistingInstallation?.ToString());
    }

    [Fact]
    public void Uninstall_releases_the_original_skill_instance_for_reinstallation()
    {
        var skill = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([skill]);
        var registry = new SkillInstallationRegistry();
        var firstWeapon = new SkillSlotCollection("weapon:first", SkillKind.Weapon, 1, registry);
        var secondWeapon = new SkillSlotCollection("weapon:second", SkillKind.Weapon, 1, registry);

        Assert.True(firstWeapon.Install(0, skill.Id, inventory).Accepted);
        Assert.True(firstWeapon.Uninstall(0).Accepted);
        Assert.True(secondWeapon.Install(0, skill.Id, inventory).Accepted);
        Assert.Same(skill, Assert.Single(secondWeapon.ResolveInstalled(inventory)));
    }

    [Fact]
    public void Replace_changes_only_the_slot_reference_and_keeps_both_inventory_instances()
    {
        var first = PublicSkill("skill:weapon:first", SkillKind.Weapon);
        var second = PublicSkill("skill:weapon:second", SkillKind.Weapon);
        var inventory = new SkillLibrary([first, second]);
        var registry = new SkillInstallationRegistry();
        var slots = new SkillSlotCollection("weapon:replace", SkillKind.Weapon, 1, registry);

        Assert.True(slots.Install(0, first.Id, inventory).Accepted);
        var replaced = slots.Replace(0, second.Id, inventory);

        Assert.True(replaced.Accepted);
        Assert.Equal(second.Id, slots.Slots[0].InstalledSkillId);
        Assert.False(registry.IsInstalled(first.Id));
        Assert.True(registry.IsInstalled(second.Id));
        Assert.Same(first, inventory.Instances.Single(skill => skill.Id == first.Id));
        Assert.Same(second, Assert.Single(slots.ResolveInstalled(inventory)));
    }

    [Fact]
    public void Skill_library_remove_drops_an_owned_instance_and_unknown_id_is_noop()
    {
        var skill = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([skill]);

        Assert.Empty(inventory.Remove(skill.Id).Instances);
        Assert.Same(inventory, inventory.Remove(new SkillInstanceId("missing")));
    }

    [Fact]
    public void Slot_capacity_is_explicit_and_zero_capacity_has_no_installable_slot()
    {
        var skill = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([skill]);
        var slots = new SkillSlotCollection("weapon:no-slots", SkillKind.Weapon, 0, new SkillInstallationRegistry());

        Assert.Equal(0, slots.Capacity);
        Assert.Equal(SkillSlotRejectCode.SlotNotFound, slots.Install(0, skill.Id, inventory).Reject);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SkillSlotCollection("weapon:invalid", SkillKind.Weapon, -1, new SkillInstallationRegistry()));
    }

    [Fact]
    public void Role_instance_switches_weapon_references_without_recreating_skills()
    {
        var roleDefinition = DomainFixtures.Role() with { SkillSlotCapacity = 1 };
        var registry = new SkillInstallationRegistry();
        var currentDefinition = new WeaponDefinition(
            "weapon-current", "当前武器", "blade", 1, 1,
            WeaponTargetMode.Single, 0, [new WeaponDamageComponent(DamageChannel.Strike, 2)], SkillSlotCapacity: 1);
        var reserveDefinition = new WeaponDefinition(
            "weapon-reserve", "备用武器", "blade", 1, 2,
            WeaponTargetMode.Single, 0, [new WeaponDamageComponent(DamageChannel.Strike, 3)], SkillSlotCapacity: 1);
        var currentWeapon = new WeaponInstance(new WeaponInstanceId("weapon-instance-current"), currentDefinition, registry);
        var reserveWeapon = new WeaponInstance(new WeaponInstanceId("weapon-instance-reserve"), reserveDefinition, registry);
        using var domain = CharacterDomain.Create(DomainFixtures.Setup(role: roleDefinition), V3DomainBackendFactory.Default);
        var role = new RoleInstance(
            new RoleInstanceId("role-instance-1"),
            roleDefinition,
            domain,
            currentWeapon,
            reserveWeapon,
            registry);

        var roleSkill = PublicSkill("skill:role:1", SkillKind.Character);
        var currentWeaponSkill = PublicSkill("skill:weapon:current", SkillKind.Weapon);
        var reserveWeaponSkill = PublicSkill("skill:weapon:reserve", SkillKind.Weapon);
        var inventory = new SkillLibrary([roleSkill, currentWeaponSkill, reserveWeaponSkill]);

        Assert.True(role.Skills.Install(0, roleSkill.Id, inventory).Accepted);
        Assert.True(currentWeapon.Skills.Install(0, currentWeaponSkill.Id, inventory).Accepted);
        Assert.True(reserveWeapon.Skills.Install(0, reserveWeaponSkill.Id, inventory).Accepted);

        var beforeSwitch = role.ResolveAvailableSkills(inventory);
        Assert.Equal([roleSkill.Id, currentWeaponSkill.Id], beforeSwitch.Select(skill => skill.Id).ToArray());
        Assert.DoesNotContain(beforeSwitch, skill => skill.Id == reserveWeaponSkill.Id);

        role.SwitchWeapons();

        Assert.Same(reserveWeapon, role.CurrentWeapon);
        Assert.Same(currentWeapon, role.ReserveWeapon);
        var afterSwitch = role.ResolveAvailableSkills(inventory);
        Assert.Equal([roleSkill.Id, reserveWeaponSkill.Id], afterSwitch.Select(skill => skill.Id).ToArray());
        Assert.Same(reserveWeaponSkill, afterSwitch.Single(skill => skill.Id == reserveWeaponSkill.Id));
        Assert.Same(currentWeaponSkill, Assert.Single(currentWeapon.Skills.ResolveInstalled(inventory)));
    }
    [Fact]
    public void Role_instance_rejects_duplicate_armor_slots_and_individuals()
    {
        var roleDefinition = DomainFixtures.Role();
        var armorDefinition = new ArmorDefinition("armor:test", "测试防具", 5, 0, []);
        var first = new ArmorInstance(new ArmorInstanceId("armor-instance:first"), armorDefinition);
        var duplicateIdentity = new ArmorInstance(new ArmorInstanceId("armor-instance:first"), armorDefinition);
        var second = new ArmorInstance(new ArmorInstanceId("armor-instance:second"), armorDefinition);
        var registry = new SkillInstallationRegistry();

        RoleInstance Create(IReadOnlyList<ArmorEquipment> armors) => new(
            new RoleInstanceId("role:armor-validation"),
            roleDefinition,
            resourceSystem: null,
            currentWeapon: null,
            reserveWeapon: null,
            registry,
            armors);

        Assert.Throws<ArgumentException>(() => Create([
            new ArmorEquipment("armor-slot:1", first),
            new ArmorEquipment("armor-slot:2", duplicateIdentity),
        ]));
        Assert.Throws<ArgumentException>(() => Create([
            new ArmorEquipment("armor-slot:1", first),
            new ArmorEquipment("armor-slot:1", second),
        ]));
        Assert.Throws<ArgumentException>(() => Create([null!]));
    }

    [Fact]
    public void Order_recipe_tier_counts_empty_and_filled_jars_together()
    {
        var definition = new SkillDefinition(
            "skill:jar-demand", "资源门槛技能", "test", SkillKind.Weapon, null,
            [
                new SkillPowerTierDefinition(1, 2, 1, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
                new SkillPowerTierDefinition(2, 5, 2, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
                new SkillPowerTierDefinition(3, 7, 3, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            ]);

        var twoEmpty = new[] { new OrderRequirement(new ShapeId("wood"), LiquidKind.Empty, 2) };
        var fiveEmpty = new[] { new OrderRequirement(new ShapeId("wood"), LiquidKind.Empty, 5) };
        var mixedSeven = new[]
        {
            new OrderRequirement(new ShapeId("wood"), LiquidKind.Empty, 4),
            new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 3),
        };

        Assert.Equal(1, SkillPowerTierResolver.ResolveForResourceDemand(definition, twoEmpty)!.Level);
        Assert.Equal(2, SkillPowerTierResolver.ResolveForResourceDemand(definition, fiveEmpty)!.Level);
        Assert.Equal(3, SkillPowerTierResolver.ResolveForResourceDemand(definition, mixedSeven)!.Level);
        Assert.Null(SkillPowerTierResolver.ResolveForResourceDemand(definition, 1));
    }

    [Fact]
    public void Skill_level_validation_requires_complete_ordered_three_level_table()
    {
        var definition = new SkillDefinition(
            "skill:profile", "测试技能", "test", SkillKind.Weapon, null,
            [
                new SkillPowerTierDefinition(1, 2, 5, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
                new SkillPowerTierDefinition(2, 4, 7, 1, 4, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
                new SkillPowerTierDefinition(3, 6, 9, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            ]);
        Assert.Empty(SkillPowerTierResolver.Validate(definition));
        Assert.Equal(5, SkillPowerTierResolver.ResolveForResourceDemand(definition, 2)!.Value);
        Assert.Equal(7, SkillPowerTierResolver.ResolveForResourceDemand(definition, 4)!.Value);
        Assert.Equal(9, SkillPowerTierResolver.ResolveForResourceDemand(definition, 99)!.Value);

        var missing = definition with { PowerTiers = definition.PowerTiers!.Take(2).ToArray() };
        Assert.NotEmpty(SkillPowerTierResolver.Validate(missing));
        var unordered = definition with
        {
            PowerTiers =
            [
                definition.PowerTiers![0] with { MinimumTotalJars = 4 },
                definition.PowerTiers[1],
                definition.PowerTiers[2],
            ],
        };
        Assert.NotEmpty(SkillPowerTierResolver.Validate(unordered));
    }

    [Fact]
    public void Skill_level_validation_uses_pattern_affected_side_instead_of_legacy_target_side()
    {
        SkillDefinition MakeDefinition(SkillPowerTierDefinition tier) => new(
            "skill:pattern", "测试技能", "test", SkillKind.Weapon, null,
            [
                tier with { Level = 1, MinimumTotalJars = 2, Value = 5 },
                tier with { Level = 2, MinimumTotalJars = 4, Value = 7 },
                tier with { Level = 3, MinimumTotalJars = 6, Value = 9 },
            ]);

        var friendlyFire = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Group, false,
            PatternWidth: 2, Affected: PatternAffectedSide.Both, RequiresOccupant: false, CenterAnchored: true));
        Assert.Empty(SkillPowerTierResolver.Validate(friendlyFire));
        Assert.Empty(ContentValidation.Validate(friendlyFire));

        // 声明新形式字段但不显式声明中心锚定：内容校验必须拒绝隐式推导。
        Assert.NotEmpty(ContentValidation.Validate(MakeDefinition(friendlyFire.PowerTiers![0] with
        {
            Level = 1, CenterAnchored = false,
        })));

        var friendlyFireWithSelf = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, true,
            PatternWidth: 3, Affected: PatternAffectedSide.Both, CenterAnchored: true));
        Assert.Empty(SkillPowerTierResolver.Validate(friendlyFireWithSelf));
        Assert.Empty(ContentValidation.Validate(friendlyFireWithSelf));

        var allyDamage = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
            Affected: PatternAffectedSide.Ally));
        Assert.NotEmpty(SkillPowerTierResolver.Validate(allyDamage));
        Assert.NotEmpty(ContentValidation.Validate(allyDamage));

        var badWidth = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
            PatternWidth: 0));
        Assert.NotEmpty(SkillPowerTierResolver.Validate(badWidth));
        Assert.NotEmpty(ContentValidation.Validate(badWidth));

        var badAffected = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
            Affected: (PatternAffectedSide)99));
        Assert.NotEmpty(SkillPowerTierResolver.Validate(badAffected));
        Assert.NotEmpty(ContentValidation.Validate(badAffected));

        var singleWithoutOccupant = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
            CenterAnchored: true, RequiresOccupant: false));
        Assert.NotEmpty(ContentValidation.Validate(singleWithoutOccupant));
    }

    [Fact]
    public void Content_and_runtime_tier_validation_share_one_rule_set()
    {
        SkillDefinition MakeDefinition(SkillPowerTierDefinition tier) => new(
            "skill:shared", "共享校验", "test", SkillKind.Weapon, null,
            [
                tier with { Level = 1, MinimumTotalJars = 2, Value = 5 },
                tier with { Level = 2, MinimumTotalJars = 4, Value = 7 },
                tier with { Level = 3, MinimumTotalJars = 6, Value = 9 },
            ]);

        var valid = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Group, false,
            PatternWidth: 2, Affected: PatternAffectedSide.Both, RequiresOccupant: false, CenterAnchored: true));
        Assert.Empty(ContentValidation.Validate(valid));
        Assert.Empty(SkillPowerTierResolver.Validate(valid));

        // 两个入口对同一条玩法规则的判定必须一致，不会出现一边通过一边拒绝。
        var invalid = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Group, false,
            PatternWidth: 2, Affected: PatternAffectedSide.Both, RequiresOccupant: false, CenterAnchored: false));
        Assert.NotEmpty(ContentValidation.Validate(invalid));
        Assert.NotEmpty(SkillPowerTierResolver.Validate(invalid));

        var allyDamage = MakeDefinition(new SkillPowerTierDefinition(
            1, 2, 5, 1, 5, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
            Affected: PatternAffectedSide.Ally));
        Assert.NotEmpty(ContentValidation.Validate(allyDamage));
        Assert.NotEmpty(SkillPowerTierResolver.Validate(allyDamage));
    }
}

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
            SkillOwnerRef.PublicLibrary(),
            [],
            kind);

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
    public void Public_inventory_cannot_remove_a_skill_instance_while_it_is_installed()
    {
        var skill = PublicSkill("skill:weapon:1", SkillKind.Weapon);
        var inventory = new SkillLibrary([skill]);
        var registry = new SkillInstallationRegistry();
        var slots = new SkillSlotCollection("weapon:remove", SkillKind.Weapon, 1, registry);
        Assert.True(slots.Install(0, skill.Id, inventory).Accepted);

        Assert.Throws<InvalidOperationException>(() => inventory.Remove(skill.Id, registry));
        Assert.True(slots.Uninstall(0).Accepted);
        Assert.Empty(inventory.Remove(skill.Id, registry).Instances);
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
            "weapon-current", "当前武器", "blade", 1, 2, 1,
            WeaponTargetMode.Single, 0, "轻", SkillSlotCapacity: 1);
        var reserveDefinition = new WeaponDefinition(
            "weapon-reserve", "备用武器", "blade", 1, 3, 2,
            WeaponTargetMode.Single, 0, "重", SkillSlotCapacity: 1);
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
    public void Order_recipe_tier_counts_empty_and_filled_jars_together()
    {
        var definition = new SkillDefinition(
            "skill:jar-demand",
            "资源门槛技能",
            "test",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            1,
            10,
            1,
            false,
            PowerTiers:
            [
                new SkillPowerTierDefinition(1, 4, 1, MinimumTotalJars: 2),
                new SkillPowerTierDefinition(2, 12, 2, MinimumTotalJars: 5),
                new SkillPowerTierDefinition(3, 16, 3, MinimumTotalJars: 7),
            ]);

        var twoEmpty = new[]
        {
            new OrderRequirement(new ShapeId("wood"), LiquidKind.Empty, 2),
        };
        var fiveEmpty = new[]
        {
            new OrderRequirement(new ShapeId("wood"), LiquidKind.Empty, 5),
        };
        var mixedSeven = new[]
        {
            new OrderRequirement(new ShapeId("wood"), LiquidKind.Empty, 4),
            new OrderRequirement(new ShapeId("wood"), LiquidKind.Yin, 3),
        };

        Assert.Equal(1, SkillPowerTierResolver.ResolveForResourceDemand(definition, twoEmpty)!.Difficulty);
        Assert.Equal(2, SkillPowerTierResolver.ResolveForResourceDemand(definition, fiveEmpty)!.Difficulty);
        Assert.Equal(3, SkillPowerTierResolver.ResolveForResourceDemand(definition, mixedSeven)!.Difficulty);
    }

    [Fact]
    public void Order_power_tier_resolves_multiplier_and_independent_discrete_effect_parameters()
    {
        var definition = new SkillDefinition(
            "skill:profile",
            "测试技能",
            "test",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            3,
            5,
            1,
            false,
            PowerTiers:
            [
                new SkillPowerTierDefinition(
                    1,
                    5,
                    1,
                    2,
                    new SkillEffectProfileDefinition(
                        EffectMultiplier: 0.4m,
                        Range: 2,
                        MaxTargets: 3)),
                new SkillPowerTierDefinition(
                    2,
                    5,
                    1,
                    5,
                    new SkillEffectProfileDefinition(
                        EffectMultiplier: 1.2m,
                        Range: 4,
                        MaxTargets: 5)),
            ]);

        var low = SkillPowerTierResolver.Resolve(definition, 1);
        var high = SkillPowerTierResolver.Resolve(definition, 2);

        Assert.Equal(2, SkillPowerTierResolver.ResolveValue(definition, low));
        Assert.Equal(6, SkillPowerTierResolver.ResolveValue(definition, high));
        Assert.Equal(2, low.EffectProfile!.Range);
        Assert.Equal(3, low.EffectProfile.MaxTargets);
        Assert.Equal(4, high.EffectProfile!.Range);
        Assert.Equal(5, high.EffectProfile.MaxTargets);
        Assert.Empty(SkillPowerTierResolver.Validate(definition));
    }

}

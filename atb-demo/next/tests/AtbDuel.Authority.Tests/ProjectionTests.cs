using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ProjectionTests
{
    private static readonly ShapeId Wood = new("wood");

    private static SkillDefinition Definition(string id, SkillKind kind) => new(
        id, id + "-name", "projection-test", kind, null,
        [
            new SkillPowerTierDefinition(1, 2, 2, 1, 2, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(2, 4, 4, 1, 2, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(3, 6, 6, 1, 2, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
        ]);

    [Fact]
    public void Owner_projection_exposes_installed_skill_orders_and_resolved_levels_while_others_do_not()
    {
        var roleSkill = new SkillInstance(new SkillInstanceId("seat:p0/skill:role"), "skill:role", SkillKind.Character,
            [new SkillOrderInstance("order-role", [new OrderRequirement(Wood, LiquidKind.Yin, 4)])]);
        var weaponSkill = new SkillInstance(new SkillInstanceId("seat:p0/skill:weapon"), "skill:weapon", SkillKind.Weapon,
            [new SkillOrderInstance("order-weapon", [new OrderRequirement(Wood, LiquidKind.Yin, 2)])]);
        var unit = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10) with
        {
            CharacterSkillInstanceIds = [roleSkill.Id],
            CurrentWeaponSkillInstanceIds = [weaponSkill.Id],
            ReserveWeaponSkillInstanceIds = [],
        };
        var setup = new AuthoritySetup
        {
            Seed = 47,
            Units = [unit],
            Skills = new[]
            {
                Definition("skill:role", SkillKind.Character),
                Definition("skill:weapon", SkillKind.Weapon),
            }.ToDictionary(skill => skill.Id, StringComparer.Ordinal),
            SkillInventory = new SkillLibrary([roleSkill, weaponSkill]),
        };

        using var session = AuthorityFixtures.CreateSession(setup);
        var owner = Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!);
        Assert.Equal([roleSkill.Id.Value], owner.CharacterSkillSlots.Select(slot => slot.InstalledSkillId).ToArray());
        Assert.Equal([weaponSkill.Id.Value, null], owner.CurrentWeaponSkillSlots.Select(slot => slot.InstalledSkillId).ToArray());
        var projectedRoleSkill = Assert.Single(owner.CharacterSkills);
        Assert.Equal("Character", projectedRoleSkill.Kind);
        var order = Assert.Single(projectedRoleSkill.Orders);
        Assert.Equal("order-role", order.Id);
        Assert.Equal(4, order.TotalJars);
        Assert.Equal(2, order.ResolvedLevel);
        Assert.Equal(2, order.ResolvedEffect!.Level);
        var projectedWeaponSkill = Assert.Single(owner.CurrentWeaponSkills);
        Assert.Equal(1, Assert.Single(projectedWeaponSkill.Orders).ResolvedLevel);

        var p1Json = AuthorityFixtures.Json(session.GetView(ViewerScope.Player1));
        var spectatorJson = AuthorityFixtures.Json(session.GetView(ViewerScope.Spectator));
        foreach (var hidden in new[] { "seat:p0/skill:role", "order-role", "skill:role" })
        {
            Assert.DoesNotContain(hidden, p1Json, StringComparison.Ordinal);
            Assert.DoesNotContain(hidden, spectatorJson, StringComparison.Ordinal);
        }
        Assert.NotNull(owner.Domain!.World);
        Assert.NotEmpty(owner.Domain!.World!.Zones);
        Assert.NotEmpty(owner.Domain!.World.Zones[0].LiquidStocks);
        Assert.NotNull(owner.CurrentWeapon);
        Assert.Equal(2, owner.CurrentWeapon!.DamagePerHit);
    }
}

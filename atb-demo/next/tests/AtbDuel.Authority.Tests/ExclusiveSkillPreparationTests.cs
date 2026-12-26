using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ExclusiveSkillPreparationTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void A_role_may_only_install_the_exclusive_skill_its_template_owns()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var ownSkill = ExclusiveSkillOf(pack, role);
        var otherSkill = ExclusiveSkillOf(pack, pack.Roles.First(item => item.Id == "c02"));
        var weapon = FirstWeaponFor(pack, role);

        var session = PreparationSession.Create(pack, 991UL);
        var accepted = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, ownSkill.Id));
        Assert.True(accepted.Accepted, accepted.Reject.ToString());

        var rejected = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, otherSkill.Id));
        Assert.False(rejected.Accepted);
        Assert.Equal(PreparationRejectCode.ExclusiveSkillMismatch, rejected.Reject);
    }

    [Fact]
    public void A_general_character_skill_stays_installable_for_every_role()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var general = pack.Skills.First(skill =>
            skill.Kind == SkillKind.Character && skill.ExclusiveRoleIds is not { Count: > 0 });
        var weapon = FirstWeaponFor(pack, role);

        var session = PreparationSession.Create(pack, 992UL);
        var accepted = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, general.Id));
        Assert.True(accepted.Accepted, accepted.Reject.ToString());
    }

    [Fact]
    public void Authority_setup_rejects_installing_another_roles_exclusive_skill()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var ownSkill = ExclusiveSkillOf(pack, role);
        var foreignSkill = ExclusiveSkillOf(pack, pack.Roles.First(item => item.Id == "c02"));
        var ownInstance = new SkillInstance(
            new SkillInstanceId("seat:0/skill:own"),
            ownSkill.Id,
            SkillKind.Character,
            []).Validate();
        var foreignInstance = new SkillInstance(
            new SkillInstanceId("seat:0/skill:foreign"),
            foreignSkill.Id,
            SkillKind.Character,
            []).Validate();
        var library = new SkillLibrary([ownInstance, foreignInstance]);
        var skills = pack.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);

        using var accepted = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 11UL,
            Units = [UnitFor(role, ownInstance.Id)],
            Skills = skills,
            SkillInventory = library,
        });
        Assert.Equal(AuthoritySessionStatus.Setup, accepted.Status);

        var error = Assert.Throws<ArgumentException>(() => AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 11UL,
            Units = [UnitFor(role, foreignInstance.Id)],
            Skills = skills,
            SkillInventory = library,
        }));
        Assert.Contains("role-exclusive skill", error.Message, StringComparison.Ordinal);
        Assert.Contains(foreignSkill.Id, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Enabled_orders_below_the_lowest_power_tier_are_rejected_but_disabled_orders_may_be_drafted()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var weapon = FirstWeaponFor(pack, role);
        var skill = ExclusiveSkillOf(pack, role);
        var instanceId = CharacterSkillLibrary.InstanceIdFor(new CharacterInstanceId("char-1"), skill.Id).Value;
        var floor = skill.PowerTiers!.Min(tier => tier.MinimumTotalJars);
        Assert.True(floor > 1);

        var session = PreparationSession.Create(pack, 993UL);
        _ = session.GetSkillInventory(PlayerSide.Player0, "char-1");
        var lowEnabled = new SkillOrderInstance("order-1", [new OrderRequirement(role.World!.Shape, role.World!.Liquid, floor - 1)], Enabled: true);
        var rejected = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [lowEnabled]);
        Assert.False(rejected.Accepted);
        Assert.Equal(PreparationRejectCode.OrderBelowMinimumTier, rejected.Reject);

        var lowDisabled = lowEnabled with { Enabled = false };
        var drafted = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [lowDisabled]);
        Assert.True(drafted.Accepted, drafted.Reject.ToString());

        // Disabled orders do not constrain installation, but enabling them later re-runs the check.
        var installed = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, skill.Id));
        Assert.True(installed.Accepted, installed.Reject.ToString());
        var enableLow = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [lowEnabled]);
        Assert.False(enableLow.Accepted);
        Assert.Equal(PreparationRejectCode.OrderBelowMinimumTier, enableLow.Reject);

        var atFloor = lowEnabled with { Requirements = [new OrderRequirement(role.World!.Shape, role.World!.Liquid, floor)] };
        var accepted = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [atFloor]);
        Assert.True(accepted.Accepted, accepted.Reject.ToString());
    }

    [Fact]
    public void Enabled_orders_demanding_another_liquid_are_rejected_on_install_and_on_later_edit()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var weapon = FirstWeaponFor(pack, role);
        var skill = ExclusiveSkillOf(pack, role);
        var instanceId = CharacterSkillLibrary.InstanceIdFor(new CharacterInstanceId("char-1"), skill.Id).Value;
        var floor = skill.PowerTiers!.Min(tier => tier.MinimumTotalJars);
        var wrongLiquid = role.World!.Liquid == LiquidKind.Yin ? LiquidKind.Yang : LiquidKind.Yin;

        var session = PreparationSession.Create(pack, 994UL);
        _ = session.GetSkillInventory(PlayerSide.Player0, "char-1");
        var fitOrder = new SkillOrderInstance("order-1", [new OrderRequirement(role.World!.Shape, role.World!.Liquid, floor)]);
        var foreignOrder = new SkillOrderInstance("order-2", [new OrderRequirement(role.World.Shape, wrongLiquid, floor)]);

        // Not installed yet: configuration itself is inventory-level and role-agnostic.
        Assert.True(session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [foreignOrder]).Accepted);
        var rejected = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, skill.Id));
        Assert.False(rejected.Accepted);
        Assert.Equal(PreparationRejectCode.OrderLiquidMismatch, rejected.Reject);

        Assert.True(session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [fitOrder]).Accepted);
        var installed = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, skill.Id));
        Assert.True(installed.Accepted, installed.Reject.ToString());

        var edited = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [foreignOrder]);
        Assert.False(edited.Accepted);
        Assert.Equal(PreparationRejectCode.OrderLiquidMismatch, edited.Reject);
    }

    private static SkillDefinition ExclusiveSkillOf(ContentPackV2 pack, RoleCoreDefinition role)
        => pack.Skills.Single(skill =>
            skill.Kind == SkillKind.Character
            && skill.ExclusiveRoleIds is { Count: > 0 }
            && skill.ExclusiveRoleIds.Contains(role.Id, StringComparer.Ordinal));

    private static WeaponDefinition FirstWeaponFor(ContentPackV2 pack, RoleCoreDefinition role)
        => pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));

    private static AuthorityUnitSetup UnitFor(RoleCoreDefinition role, SkillInstanceId characterSkillId)
    {
        var pack = Pack.Value;
        var weapon = FirstWeaponFor(pack, role);
        return new AuthorityUnitSetup
        {
            UnitId = 1,
            Side = PlayerSide.Player0,
            Cell = 1,
            Weapons = WeaponComposition.Of(
                WeaponComposition.Slot(new WeaponInstanceId("test/current-weapon"), weapon, 1),
                WeaponComposition.Slot(new WeaponInstanceId("test/reserve-weapon"), weapon with { Id = weapon.Id + "-reserve" }, 2)),
            Domain = CharacterDomainSetup.ForRole(
                new CharacterDomainId(1),
                role,
                pack.Shapes,
                resourceAcceptedLiquids: [role.World!.Liquid]),
            CharacterSkillInstanceIds = [characterSkillId],
        };
    }

    private static PreparationSlotSelection Slot(
        RoleCoreDefinition role,
        WeaponDefinition weapon,
        string skillDefinitionId)
        => new(
            role.Id,
            0,
            weapon.Id,
            weapon.Id,
            CharacterInstanceId: "char-1",
            CurrentWeaponInstanceId: "weapon-a",
            ReserveWeaponInstanceId: "weapon-b",
            CharacterSkillInstanceIds: [CharacterSkillLibrary.InstanceIdFor(new CharacterInstanceId("char-1"), skillDefinitionId).Value]);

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

        throw new InvalidOperationException("Could not locate content/base.v2.json from " + AppContext.BaseDirectory);
    }
}

using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ExclusiveSkillPreparationTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void Exclusive_role_metadata_does_not_restrict_skill_installation()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var ownSkill = ExclusiveSkillOf(pack, role);
        var otherSkill = ExclusiveSkillOf(pack, pack.Roles.First(item => item.Id == "c02"));
        var weapon = FirstWeaponFor(pack, role);

        var session = AuthorityFixtures.CreatePreparation(pack, 991UL);
        var inventory = session.GetSkillInventory(PlayerSide.Player0);
        var ownSkillId = inventory.Instances.Single(instance => instance.DefinitionId == ownSkill.Id).Id.Value;
        var otherSkillId = inventory.Instances.Single(instance => instance.DefinitionId == otherSkill.Id).Id.Value;
        var own = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, ownSkillId));
        Assert.True(own.Accepted, own.Reject.ToString());

        var foreign = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, otherSkillId));
        Assert.True(foreign.Accepted, foreign.Reject.ToString());
        Assert.Equal([otherSkillId], session.GetCurrentView().DraftSlots[0].CharacterSkillInstanceIds ?? []);
    }

    [Fact]
    public void A_general_character_skill_stays_installable_for_every_role()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var general = pack.Skills.First(skill =>
            skill.Kind == SkillKind.Character && skill.ExclusiveRoleIds is not { Count: > 0 });
        var weapon = FirstWeaponFor(pack, role);

        var session = AuthorityFixtures.CreatePreparation(pack, 992UL);
        var generalInstanceId = session.GetSkillInventory(PlayerSide.Player0)
            .Instances.Single(instance => instance.DefinitionId == general.Id).Id.Value;
        var accepted = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, generalInstanceId));
        Assert.True(accepted.Accepted, accepted.Reject.ToString());
    }

    [Fact]
    public void Authority_setup_accepts_a_skill_even_when_its_definition_has_another_role_tag()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var foreignSkill = ExclusiveSkillOf(pack, pack.Roles.First(item => item.Id == "c02"));
        var foreignInstance = new SkillInstance(
            new SkillInstanceId("skill:foreign"),
            foreignSkill.Id,
            SkillKind.Character,
            []).Validate();
        var library = new SkillLibrary([foreignInstance]);
        var skills = pack.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);

        using var accepted = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 11UL,
            Units = [UnitFor(role, foreignInstance.Id)],
            Skills = skills,
            SkillInventory = library,
        });
        Assert.Equal(AuthoritySessionStatus.Setup, accepted.Status);
        Assert.Contains(
            accepted.GetView(ViewerScope.Player0).OwnUnits!.Single().CharacterSkills,
            skill => skill.Id == foreignInstance.Id.Value);
    }

    [Fact]
    public void Enabled_orders_below_the_lowest_power_tier_remain_valid_saved_configuration()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var weapon = FirstWeaponFor(pack, role);
        var skill = ExclusiveSkillOf(pack, role);
        var floor = skill.PowerTiers!.Min(tier => tier.MinimumTotalJars);
        Assert.True(floor > 1);

        var session = AuthorityFixtures.CreatePreparation(pack, 993UL);
        var instanceId = session.GetSkillInventory(PlayerSide.Player0)
            .Instances.Single(instance => instance.DefinitionId == skill.Id).Id.Value;
        var lowEnabled = new SkillOrderInstance("order-1", [new OrderRequirement(role.World!.Shape, role.World!.Liquid, floor - 1)], Enabled: true);
        var configured = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [lowEnabled]);
        Assert.True(configured.Accepted, configured.Reject.ToString());

        var installed = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, instanceId));
        Assert.True(installed.Accepted, installed.Reject.ToString());
        var view = session.GetCurrentView().SkillInventory!.Instances
            .Single(item => item.InstanceId == instanceId);
        Assert.Equal(0, Assert.Single(view.Orders).ResolvedLevel);
    }

    [Fact]
    public void Orders_with_another_liquid_can_be_saved_before_and_after_skill_installation()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.Id == "c01");
        var weapon = FirstWeaponFor(pack, role);
        var skill = ExclusiveSkillOf(pack, role);
        var floor = skill.PowerTiers!.Min(tier => tier.MinimumTotalJars);
        var wrongLiquid = role.World!.Liquid == LiquidKind.Yin ? LiquidKind.Yang : LiquidKind.Yin;

        var session = AuthorityFixtures.CreatePreparation(pack, 994UL);
        var instanceId = session.GetSkillInventory(PlayerSide.Player0)
            .Instances.Single(instance => instance.DefinitionId == skill.Id).Id.Value;
        var foreignOrder = new SkillOrderInstance("order-2", [new OrderRequirement(role.World!.Shape, wrongLiquid, floor)]);

        var configuredBeforeInstall = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [foreignOrder]);
        Assert.True(configuredBeforeInstall.Accepted, configuredBeforeInstall.Reject.ToString());
        var installed = session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(role, weapon, instanceId));
        Assert.True(installed.Accepted, installed.Reject.ToString());

        var configuredAfterInstall = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, instanceId, [foreignOrder]);
        Assert.True(configuredAfterInstall.Accepted, configuredAfterInstall.Reject.ToString());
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
        string skillInstanceId)
        => new(
            role.Id,
            0,
            weapon.Id,
            weapon.Id,
            CharacterInstanceId: "char-1",
            CurrentWeaponInstanceId: "weapon-a",
            ReserveWeaponInstanceId: "weapon-b",
            CharacterSkillInstanceIds: [skillInstanceId]);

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

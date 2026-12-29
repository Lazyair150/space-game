using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>Absence is legal: empty weapon slots and empty resource-module compositions compile.</summary>
public sealed class AbsenceLegalityTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void Unarmed_character_with_both_weapon_slots_empty_compiles_without_weapons()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 501UL);
        var role = pack.Roles[0];
        var otherRole = pack.Roles[1];
        var otherWeapon = pack.Weapons.First(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));

        var unarmed = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CharacterInstanceId: "char-unarmed",
            ArmorIds: []);
        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, unarmed);
        Assert.True(saved.Accepted, saved.Reject.ToString());
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var armed = new PreparationSlotSelection(
            otherRole.Id,
            0,
            otherWeapon.Id,
            otherWeapon.Id,
            CharacterInstanceId: "char-armed",
            CurrentWeaponInstanceId: "w-p1-current",
            ReserveWeaponInstanceId: "w-p1-reserve",
            ArmorIds: []);
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, armed).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var spectator = compiled.GetView(ViewerScope.Spectator);
        var unarmedUnit = spectator.Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Null(unarmedUnit.CurrentWeaponId);
        Assert.Equal(0, unarmedUnit.PhysicalArmor);
        var armedUnit = spectator.Battle.Units.Single(unit => unit.UnitId == 4);
        Assert.Equal(otherWeapon.Id, armedUnit.CurrentWeaponId);

        var owner = compiled.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Equal("character:char-unarmed", owner.RoleInstanceId);
        Assert.Null(owner.CurrentWeaponId);
        Assert.Null(owner.ReserveWeaponId);
        Assert.Null(owner.CurrentWeaponInstanceId);
        Assert.Null(owner.ReserveWeaponInstanceId);
    }

    [Fact]
    public void Weapon_skills_need_a_weapon_to_install_into()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 502UL);
        var role = pack.Roles[0];
        var weaponSkill = session.GetSkillInventory(PlayerSide.Player0)
            .Instances.First(skill => skill.Kind == SkillKind.Weapon);
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CurrentWeaponSkillInstanceIds: [weaponSkill.Id.Value],
            CharacterInstanceId: "char-unarmed",
            ArmorIds: []);

        Assert.Equal(
            PreparationRejectCode.SkillSlotCapacityExceeded,
            session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Reject);
    }

    [Fact]
    public void One_empty_weapon_slot_is_legal_next_to_an_armed_slot()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 503UL);
        var role = pack.Roles[0];
        var weapon = pack.Weapons.First(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            CharacterInstanceId: "char-one-armed",
            CurrentWeaponInstanceId: "w-one-armed",
            ArmorIds: []);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);
        var slot = session.GetCurrentView().DraftSlots[0];
        Assert.Equal(weapon.Id, slot.CurrentWeaponId);
        Assert.Null(slot.ReserveWeaponId);
        Assert.Null(slot.ReserveWeaponInstanceId);
    }

    [Fact]
    public void Character_without_producers_or_workbenches_compiles_with_no_resource_modules()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 504UL);
        var role = pack.Roles[0];
        var otherRole = pack.Roles[1];
        var otherWeapon = pack.Weapons.First(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));

        var bare = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            Producers: [],
            Workbenches: [],
            CharacterInstanceId: "char-bare",
            ArmorIds: []);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, bare).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var armed = new PreparationSlotSelection(
            otherRole.Id,
            0,
            otherWeapon.Id,
            otherWeapon.Id,
            CharacterInstanceId: "char-p1",
            CurrentWeaponInstanceId: "w-p1-c",
            ReserveWeaponInstanceId: "w-p1-r",
            ArmorIds: []);
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, armed).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var owner = compiled.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Empty(owner.Domain!.Modules);
    }

    [Fact]
    public void Worldless_role_compiles_without_a_domain_and_keeps_its_character_and_skills()
    {
        var original = Pack.Value;
        var originalRole = original.Roles[0];
        var originalShape = originalRole.World!.Shape;
        var worldlessRole = originalRole with
        {
            World = null,
            Defaults = new RoleConstructDefaults(
                [],
                string.Empty,
                originalRole.Defaults!.CurrentWeaponId,
                originalRole.Defaults.ReserveWeaponId,
                originalRole.Defaults.ArmorIds ?? []),
        };
        var pack = original with
        {
            Pack = original.Pack with
            {
                Roles = original.Roles.Select(role => role.Id == originalRole.Id ? worldlessRole : role).ToArray(),
            },
        };
        var session = AuthorityFixtures.CreatePreparation(pack, 505UL);
        var weapon = pack.Weapons.First(w => worldlessRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var library = session.GetSkillInventory(PlayerSide.Player0);
        var characterSkill = library.Instances.First(instance => instance.Kind == SkillKind.Character);
        var definition = pack.Skills.Single(skill => skill.Id == characterSkill.DefinitionId);
        var floor = definition.PowerTiers!.Min(tier => tier.MinimumTotalJars);
        var order = new SkillOrderInstance(
            "order-1",
            [new OrderRequirement(originalShape, LiquidKind.Yin, floor)],
            Enabled: true);
        Assert.True(session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, characterSkill.Id.Value, [order]).Accepted);

        var selection = new PreparationSlotSelection(
            worldlessRole.Id,
            0,
            weapon.Id,
            null,
            CharacterSkillInstanceIds: [characterSkill.Id.Value],
            CharacterInstanceId: "char-nodomain",
            CurrentWeaponInstanceId: "w-nodomain",
            ArmorIds: []);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);

        // Module configuration can be saved independently even when this character currently
        // has no resource domain to execute it. Compile/run capability is evaluated separately.
        var explicitModules = selection with
        {
            Producers = [new PreparationProducerSelection("p1", originalRole.World!.Producer, true)],
        };
        var moduleConfiguration = session.SetSlot(PlayerSide.Player0, session.Revision, 0, explicitModules);
        Assert.True(moduleConfiguration.Accepted, moduleConfiguration.Reject.ToString());
        Assert.Single(session.GetSelection(PlayerSide.Player0, 0).Producers!);

        Assert.True(session.ClearSlot(PlayerSide.Player0, session.Revision, 0).Accepted);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var otherRole = pack.Roles[1];
        var otherWeapon = pack.Weapons.First(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var otherSelection = new PreparationSlotSelection(
            otherRole.Id,
            0,
            otherWeapon.Id,
            otherWeapon.Id,
            CharacterInstanceId: "char-p1",
            CurrentWeaponInstanceId: "w-p1-c",
            ReserveWeaponInstanceId: "w-p1-r",
            ArmorIds: []);
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, otherSelection).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var own = compiled.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Null(own.Domain);
        Assert.Equal("character:char-nodomain", own.RoleInstanceId);
        Assert.Equal(weapon.Id, own.CurrentWeaponId);
        Assert.Equal("w-nodomain", own.CurrentWeaponInstanceId);
        Assert.Contains(own.CharacterSkills, skill => skill.Id == characterSkill.Id.Value);
        // The skill keeps its configured order, but with no domain there is no order module/readout.
        Assert.Contains(own.CharacterSkills.Single(skill => skill.Id == characterSkill.Id.Value).Orders, item => item.Id == "order-1");
        var battleUnit = compiled.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Equal(worldlessRole.Id, battleUnit.RoleId);
        Assert.Equal(weapon.Id, battleUnit.CurrentWeaponId);
        // The other unit still carries a real resource domain.
        Assert.NotNull(compiled.GetView(ViewerScope.Player1).OwnUnits!.Single().Domain);
    }

    [Fact]
    public void Authority_unit_without_domain_rejects_module_operations_and_projects_a_domainless_own_unit()
    {
        var role = AuthorityFixtures.Role();
        var domainless = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4) with
        {
            Domain = null,
            Role = role,
        };
        var hosted = AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4);
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 7,
            Units = [domainless, hosted],
            Skills = new Dictionary<string, SkillDefinition>
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
        });

        var owner = session.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Null(owner.Domain);
        Assert.Equal("unit:1", owner.RoleInstanceId);
        Assert.NotNull(owner.CurrentWeaponId);
        var battleUnit = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 1);
        Assert.Equal(role.Id, battleUnit.RoleId);

        Assert.Throws<InvalidOperationException>(() => session.CreateProducer(1, role.World!.Producer));
        var install = session.InstallModule(1, 1);
        Assert.False(install.Accepted);
        Assert.Equal("NoCharacterDomain", install.RejectCode);
        // Removing a domain never affects other units: the hosted unit still accepts module creation.
        Assert.NotNull(session.CreateProducer(2, role.World!.Producer));
    }

    [Fact]
    public void Authority_unit_must_supply_a_domain_or_a_role()
    {
        var broken = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3) with
        {
            Domain = null,
            Role = null,
        };
        var error = Assert.Throws<ArgumentException>(() => AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 1,
            Units = [broken],
        }));
        Assert.Contains("must supply either a character domain setup or a role definition", error.Message, StringComparison.Ordinal);
    }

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

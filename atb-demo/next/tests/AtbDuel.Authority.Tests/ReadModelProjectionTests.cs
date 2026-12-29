using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// I7: the projection is a derived read model of authoritative state. Role templates and weapon
/// templates cross layers as handles, compiled once into kernel profiles; no layer keeps a second
/// flattened copy of role or weapon fields, and absence is a legal read-model shape.
/// </summary>
public sealed class ReadModelProjectionTests
{
    private static RoleCoreDefinition WorldlessRole(int baseTick, int maxHp, string id, string name)
        => AuthorityFixtures.Role(baseTick, maxHp, id: id) with { Name = name, World = null };

    private static AuthorityUnitSetup WorldlessUnit(
        int unitId,
        PlayerSide side,
        int cell,
        RoleCoreDefinition role,
        WeaponComposition weapons)
        => new()
        {
            UnitId = unitId,
            Side = side,
            Cell = cell,
            Role = role,
            RoleInstanceId = new CharacterInstanceId($"character:read-model-{unitId}"),
            Weapons = weapons,
        };

    private static WeaponDefinition PanelWeapon(
        string id,
        int tickModifier,
        params WeaponDamageComponent[] panel)
        => PanelWeapon(id, tickModifier, WeaponAttackKind.Physical, 500, 0, panel);

    private static WeaponDefinition PanelWeapon(
        string id,
        int tickModifier,
        WeaponAttackKind attackKind,
        int physicalCoefficientBasisPoints,
        int magicCoefficientBasisPoints,
        params WeaponDamageComponent[] panel)
        => new(id, id, "blade", 1, 2, WeaponTargetMode.Single, tickModifier, panel,
            attackKind, physicalCoefficientBasisPoints, magicCoefficientBasisPoints, SkillSlotCapacity: 2);

    private static WeaponEquipment Slot(string instanceId, WeaponDefinition definition, int ordinal = 1)
        => WeaponComposition.Slot(new WeaponInstanceId(instanceId), definition, ordinal);

    private static AuthoritySetup Setup(
        AuthorityUnitSetup unit1,
        AuthorityUnitSetup unit2,
        BattlefieldDefinition? battlefield = null,
        VisibilityDefinition? visibility = null)
        => new()
        {
            Seed = 17,
            Units = [unit1, unit2],
            Battlefield = battlefield ?? BattlefieldDefinition.Standard,
            Visibility = visibility ?? VisibilityDefinition.Standard,
        };

    [Fact]
    public void Role_template_alone_drives_seed_values_and_public_identity()
    {
        var roleA = WorldlessRole(2, 10, "role-a", "Role A");
        var roleB = WorldlessRole(5, 25, "role-b", "Role B");
        using var sessionA = AuthorityFixtures.CreateSession(Setup(
            WorldlessUnit(1, PlayerSide.Player0, 3, roleA, WeaponComposition.Empty),
            WorldlessUnit(2, PlayerSide.Player1, 4, roleA, WeaponComposition.Empty)));
        using var sessionB = AuthorityFixtures.CreateSession(Setup(
            WorldlessUnit(1, PlayerSide.Player0, 3, roleB, WeaponComposition.Empty),
            WorldlessUnit(2, PlayerSide.Player1, 4, roleB, WeaponComposition.Empty)));

        var first = sessionA.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        var second = sessionB.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("role-a", first.RoleId);
        Assert.Equal("Role A", first.RoleName);
        Assert.Equal(10, first.MaxHp);
        Assert.Equal("role-b", second.RoleId);
        Assert.Equal("Role B", second.RoleName);
        Assert.Equal(25, second.MaxHp);
        Assert.True(second.TickTarget > first.TickTarget);
    }

    [Fact]
    public void Weapon_read_model_is_derived_from_the_one_compiled_profile()
    {
        var definitionA = PanelWeapon("w-panel", -3,
            new WeaponDamageComponent(DamageChannel.Strike, 2),
            new WeaponDamageComponent(DamageChannel.Fire, 5));
        var definitionB = PanelWeapon("w-panel", -1,
            WeaponAttackKind.Magic, 0, 500,
            new WeaponDamageComponent(DamageChannel.Wood, 9));
        using var sessionA = AuthorityFixtures.CreateSession(Setup(
            WorldlessUnit(1, PlayerSide.Player0, 3, WorldlessRole(10, 10, "role-a", "Role A"),
                WeaponComposition.Of(Slot("weapon:a", definitionA), null)),
            WorldlessUnit(2, PlayerSide.Player1, 4, WorldlessRole(100, 10, "role-a", "Role A"),
                WeaponComposition.Empty)));
        using var sessionB = AuthorityFixtures.CreateSession(Setup(
            WorldlessUnit(1, PlayerSide.Player0, 3, WorldlessRole(10, 10, "role-a", "Role A"),
                WeaponComposition.Of(Slot("weapon:a", definitionB), null)),
            WorldlessUnit(2, PlayerSide.Player1, 4, WorldlessRole(100, 10, "role-a", "Role A"),
                WeaponComposition.Empty)));

        var ownA = sessionA.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        var ownB = sessionB.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Equal("w-panel", ownA.CurrentWeapon?.Id);
        Assert.Equal(-3, ownA.CurrentWeapon?.TickModifier);
        Assert.Equal(7, ownA.CurrentWeapon?.BaseDamage);
        Assert.Equal(
            [(ProjectedDamageChannel.Strike, 2), (ProjectedDamageChannel.Fire, 5)],
            ownA.CurrentWeapon!.DamagePanel.Select(component => (component.Channel, component.Amount)));
        Assert.Equal(-1, ownB.CurrentWeapon?.TickModifier);
        Assert.Equal(9, ownB.CurrentWeapon?.BaseDamage);
        Assert.Equal(
            [(ProjectedDamageChannel.Wood, 9)],
            ownB.CurrentWeapon!.DamagePanel.Select(component => (component.Channel, component.Amount)));
        Assert.NotEqual(
            sessionA.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).TickTarget,
            sessionB.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).TickTarget);
    }

    [Fact]
    public void Absent_concepts_project_a_complete_legal_read_model()
    {
        using var session = AuthorityFixtures.CreateSession(Setup(
            WorldlessUnit(1, PlayerSide.Player0, 3, WorldlessRole(2, 10, "role-a", "Role A"),
                WeaponComposition.Empty),
            WorldlessUnit(2, PlayerSide.Player1, 4, WorldlessRole(100, 10, "role-a", "Role A"),
                WeaponComposition.Empty)));

        var own = Assert.Single(session.GetView(ViewerScope.Player0).OwnUnits!);
        Assert.Equal("character:read-model-1", own.RoleInstanceId);
        Assert.Null(own.Domain);
        Assert.Null(own.CurrentWeapon);
        Assert.Null(own.ReserveWeapon);
        Assert.Null(own.CurrentWeaponInstanceId);
        Assert.Null(own.ReserveWeaponInstanceId);
        Assert.Null(own.CurrentWeaponId);
        Assert.Null(own.ReserveWeaponId);

        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.Null(spectator.OwnUnits);
        var unit = spectator.Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("role-a", unit.RoleId);
        Assert.Null(unit.CurrentWeaponId);
        Assert.False(unit.HasHiddenReserve);
        Assert.Empty(unit.RevealedWeaponIds);
    }

    [Fact]
    public void Environment_concept_replacements_flow_into_the_read_model()
    {
        var definition = PanelWeapon("w-revealed", 0, new WeaponDamageComponent(DamageChannel.Strike, 2));
        var weapons = WeaponComposition.Of(Slot("weapon:a", definition), Slot("weapon:b", definition, 2));
        using var session = AuthorityFixtures.CreateSession(Setup(
            WorldlessUnit(1, PlayerSide.Player0, 1, WorldlessRole(2, 10, "role-a", "Role A"), weapons),
            WorldlessUnit(2, PlayerSide.Player1, 2, WorldlessRole(100, 10, "role-a", "Role A"),
                WeaponComposition.Empty),
            battlefield: BattlefieldDefinition.Duel(),
            visibility: new VisibilityDefinition("all-visible", InitialWeaponVisibility.All)));

        var view = session.GetView(ViewerScope.Spectator);
        Assert.Equal(2, view.Battle.Positions.Count);
        Assert.Equal("Setup", view.Battle.Phase);
        var unit = view.Battle.Units.Single(u => u.UnitId == 1);
        Assert.Equal("w-revealed", unit.CurrentWeaponId);
        Assert.Equal(["w-revealed"], unit.RevealedWeaponIds);
        Assert.False(unit.HasHiddenReserve);
    }
}

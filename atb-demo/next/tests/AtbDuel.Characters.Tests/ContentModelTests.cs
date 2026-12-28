using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentModelTests
{
    private static SkillPowerTierDefinition Tier(int level, int jars, int value = 3) =>
        new(level, jars, value, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false);

    private static SkillDefinition ValidSkill(string id = "sk-blade") =>
        new(id, "试技", "blade", SkillKind.Weapon, "三级试技", [Tier(1, 2), Tier(2, 4, 5), Tier(3, 6, 7)]);

    private static RoleCoreDefinition ValidRole() => DomainFixtures.Role();

    private static CharacterContentPack CatalogPack() => new(
        "base",
        "2.11.0",
        DomainFixtures.Shapes,
        [ValidRole()],
        [new WeaponCategoryDefinition("blade", "刀剑")],
        [new WeaponDefinition("w-blade", "试刃", "blade", 1, 1, WeaponTargetMode.Single, 0, [new WeaponDamageComponent(DamageChannel.Strike, 2)])],
        [ValidSkill()]);

    [Fact]
    public void Built_in_shape_catalog_has_five_semantic_labels_and_extension_is_versioned()
    {
        var catalog = ShapeCatalog.Default;
        Assert.Equal(1, catalog.Version);
        Assert.Equal(["木", "火", "土", "金", "水"], catalog.Shapes.Select(s => s.Name).ToArray());
        Assert.Equal(["wood", "fire", "earth", "metal", "water"], catalog.Shapes.Select(s => s.Id.Value).ToArray());
        Assert.Equal(1, catalog.OrdinalOf(DomainFixtures.Wood));
        Assert.Equal(5, catalog.OrdinalOf(DomainFixtures.Water));

        var extended = catalog.WithAdditional(new ShapeDefinition(new ShapeId("sky"), "天", "天", "#ffffff"));
        Assert.Equal(2, extended.Version);
        Assert.Equal(6, extended.Shapes.Count);
        Assert.True(extended.Contains(new ShapeId("sky")));
        Assert.Equal(1, catalog.Version);
        Assert.Throws<ArgumentException>(() => extended.WithAdditional(new ShapeDefinition(new ShapeId("sky"), "天2", "天", "#000000")));
        Assert.Throws<ArgumentException>(() => extended.WithAdditional(new ShapeDefinition(new ShapeId("cloud"), "木", "云", "#000000")));
        Assert.Throws<ArgumentException>(() => ShapeCatalog.Create(1, []));
    }

    [Fact]
    public void Role_validation_accepts_valid_role_and_reports_structured_errors()
    {
        var shapes = DomainFixtures.Shapes;
        Assert.Empty(ContentValidation.Validate(ValidRole(), shapes));

        var invalid = new RoleCoreDefinition(
            "", "", 0, 0, [],
            new RoleWorldConstructDefinition(
                new ShapeId("unknown"), LiquidKind.Empty, 0,
                DomainFixtures.Producer(), DomainFixtures.Workbench()),
            "");
        var codes = ContentValidation.Validate(invalid, shapes).Select(e => e.Code).ToArray();
        Assert.Equal(
            ["role.id.empty", "role.name.empty", "role.persona.empty", "role.hp.invalid", "role.tick.invalid",
             "role.weaponCategories.empty", "role.capacity.invalid", "role.shape.unknown", "role.liquid.invalid"],
            codes);

        var duplicateCategories = ValidRole() with { WeaponCategories = ["blade", "blade"] };
        Assert.Equal(["role.weaponCategory.invalid"], ContentValidation.Validate(duplicateCategories, shapes).Select(e => e.Code).ToArray());
        var valid = ValidRole();
        var badLiquid = valid with { World = valid.World! with { Liquid = LiquidKind.Empty } };
        Assert.Equal(["role.liquid.invalid"], ContentValidation.Validate(badLiquid, shapes).Select(e => e.Code).ToArray());
        var badShape = valid with { World = valid.World! with { Shape = new ShapeId("nope") } };
        Assert.Equal(["role.shape.unknown"], ContentValidation.Validate(badShape, shapes).Select(e => e.Code).ToArray());
        // Absence of a resource world is a legal role shape: a role without a resource system validates cleanly.
        var missingWorld = new RoleCoreDefinition(valid.Id, valid.Name, valid.MaxHp, valid.BaseTick, valid.WeaponCategories, null, valid.Persona);
        Assert.Empty(ContentValidation.Validate(missingWorld, shapes));
        Assert.Null(missingWorld.Shape);
        Assert.Null(missingWorld.Liquid);
        Assert.Null(missingWorld.ResourceZoneInitialCapacity);
    }

    [Fact]
    public void Role_world_construct_embeds_producers_and_workbench_and_orders_are_standalone_resource_recipes()
    {
        var shapes = DomainFixtures.Shapes;
        var role = DomainFixtures.Role(shape: DomainFixtures.Wood, liquid: LiquidKind.Yin);
        Assert.NotNull(role.World);
        Assert.Equal(DomainFixtures.Wood, role.World!.Shape);
        Assert.Equal(role.World.Shape, role.Shape);
        Assert.Equal(role.World.Liquid, role.Liquid);
        Assert.Equal(role.World.ResourceZoneInitialCapacity, role.ResourceZoneInitialCapacity);
        Assert.Empty(ContentValidation.Validate(role.World.Producer, shapes));
        Assert.Empty(ContentValidation.Validate(role.World.Workbench, shapes));
        Assert.Empty(ContentValidation.Validate(role, shapes));

        var otherJarProducer = DomainFixtures.Producer(shape: "fire", liquid: LiquidKind.Yang);
        Assert.Empty(ContentValidation.Validate(otherJarProducer, shapes));
        Assert.Empty(ContentValidation.Validate(DomainFixtures.LiquidProducer(liquid: LiquidKind.Yang), shapes));
        var workbench = new WorkbenchModuleDefinition(
            "wb-other", WorkbenchSlot.Main, 6, 6,
            [DomainFixtures.Fire, DomainFixtures.Water], [DomainFixtures.Metal], [LiquidKind.Yang], LiquidKind.Yang, 1);
        Assert.Empty(ContentValidation.Validate(workbench, shapes));
        var order = DomainFixtures.Order("order-other", ("earth", LiquidKind.Yang, 2), ("metal", LiquidKind.Empty, 1));
        Assert.Empty(ContentValidation.Validate(order, shapes));
    }

    [Fact]
    public void Content_pack_validation_is_deterministic_and_reports_duplicates_and_invalid_definitions()
    {
        var shapes = DomainFixtures.Shapes;
        var validPack = CatalogPack();
        Assert.Empty(ContentValidation.Validate(validPack));

        var invalidProducerJarWithoutShape = new ProducerModuleDefinition("bad-p", 1, ProducerOutputKind.Jar, 1, 2, null, LiquidKind.Yin);
        Assert.Equal(["producer.shape.required"], ContentValidation.Validate(invalidProducerJarWithoutShape, shapes).Select(e => e.Code).ToArray());
        var invalidLiquidWithShape = new ProducerModuleDefinition("bad-p2", 1, ProducerOutputKind.Liquid, 1, 2, DomainFixtures.Wood, LiquidKind.Yin);
        Assert.Equal(["producer.shape.unexpected"], ContentValidation.Validate(invalidLiquidWithShape, shapes).Select(e => e.Code).ToArray());

        var badWorkbench = new WorkbenchModuleDefinition(
            "", WorkbenchSlot.Main, -1, -1, [DomainFixtures.Wood, DomainFixtures.Wood], [new ShapeId("unknown")],
            [LiquidKind.Yang, LiquidKind.Yang], LiquidKind.Yin, 3);
        var workbenchCodes = ContentValidation.Validate(badWorkbench, shapes).Select(e => e.Code).ToArray();
        Assert.Contains("workbench.id.empty", workbenchCodes);
        Assert.Contains("workbench.capacity.invalid", workbenchCodes);
        Assert.Contains("workbench.shape.duplicate", workbenchCodes);
        Assert.Contains("workbench.shape.unknown", workbenchCodes);
        Assert.Contains("workbench.acceptedLiquid.duplicate", workbenchCodes);
        Assert.Contains("workbench.stored.invalid", workbenchCodes);

        var badOrder = new OrderModuleDefinition(
            "", OrderType.A,
            [
                new OrderRequirement(new ShapeId("unknown"), LiquidKind.Yin, 1),
                new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 0),
                new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 1),
            ]);
        Assert.Equal(
            ["order.id.empty", "order.requirement.shape.unknown", "order.requirement.count.invalid", "order.requirement.duplicate"],
            ContentValidation.Validate(badOrder, shapes).Select(e => e.Code).ToArray());

        var duplicatePack = validPack with { Roles = [DomainFixtures.Role(), DomainFixtures.Role()], Version = "" };
        var first = ContentValidation.Validate(duplicatePack).Select(e => e.Code + "@" + e.Path).ToArray();
        var second = ContentValidation.Validate(duplicatePack).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Equal(first, second);
        Assert.Contains("pack.version.empty@pack.version", first);
        Assert.Contains("pack.role.duplicate@roles[1].id", first);

        var firstRole = DomainFixtures.Role();
        var badWorld = firstRole with
        {
            World = firstRole.World! with
            {
                Producer = firstRole.World!.Producer with { Liquid = LiquidKind.Empty },
                Workbench = firstRole.World.Workbench with { JarCapacity = -1 },
            },
        };
        var worldErrors = ContentValidation.Validate(validPack with { Roles = [badWorld] }).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Contains("producer.liquid.invalid@roles[0].world.producer.liquid", worldErrors);
        Assert.Contains("workbench.capacity.invalid@roles[0].world.workbench.capacities", worldErrors);
    }

    [Fact]
    public void Skill_requires_exactly_three_ordered_levels_with_legal_effect_combinations()
    {
        var skill = ValidSkill();
        Assert.Empty(ContentValidation.Validate(skill));
        Assert.Equal(1, SkillPowerTierResolver.ResolveForResourceDemand(skill, 2)!.Level);
        Assert.Equal(2, SkillPowerTierResolver.ResolveForResourceDemand(skill, 4)!.Level);
        Assert.Equal(3, SkillPowerTierResolver.ResolveForResourceDemand(skill, 99)!.Level);
        Assert.Null(SkillPowerTierResolver.ResolveForResourceDemand(skill, 1));

        var missingLevel = skill with { PowerTiers = [Tier(1, 2), Tier(2, 4)] };
        Assert.Contains("skill.powerTiers.count", ContentValidation.Validate(missingLevel).Select(e => e.Code));

        var duplicateLevel = skill with { PowerTiers = [Tier(1, 2), Tier(1, 4), Tier(3, 6)] };
        Assert.Contains("skill.powerTier.level.duplicate", ContentValidation.Validate(duplicateLevel).Select(e => e.Code));
        Assert.Contains("skill.powerTier.level.missing", ContentValidation.Validate(duplicateLevel).Select(e => e.Code));

        var badOrder = skill with { PowerTiers = [Tier(1, 4), Tier(2, 4), Tier(3, 6)] };
        Assert.Contains("skill.powerTier.threshold.order", ContentValidation.Validate(badOrder).Select(e => e.Code));

        var damageOnAlly = skill with { PowerTiers = [Tier(1, 2) with { TargetSide = SkillTargetSide.Ally }, Tier(2, 4), Tier(3, 6)] };
        Assert.Contains("skill.powerTier.combo.invalid", ContentValidation.Validate(damageOnAlly).Select(e => e.Code));

        var invalid = new SkillDefinition("", "", "", (SkillKind)999, null, []);
        var codes = ContentValidation.Validate(invalid).Select(e => e.Code).ToArray();
        Assert.Contains("skill.id.empty", codes);
        Assert.Contains("skill.name.empty", codes);
        Assert.Contains("skill.category.empty", codes);
        Assert.Contains("skill.kind.invalid", codes);
        Assert.Contains("skill.powerTiers.count", codes);
    }

    [Fact]
    public void Catalog_validation_reports_blank_values_duplicates_and_unknown_references()
    {
        var valid = CatalogPack();
        Assert.Empty(ContentValidation.Validate(valid));

        var absent = valid with { WeaponCategories = [], Weapons = [], Skills = [] };
        var absentCodes = ContentValidation.Validate(absent).Select(e => e.Code).ToArray();
        Assert.Contains("pack.weaponCategories.empty", absentCodes);
        Assert.Contains("pack.weapons.empty", absentCodes);
        Assert.Contains("pack.skills.empty", absentCodes);

        Assert.Equal(["weaponCategory.id.empty", "weaponCategory.name.empty"],
            ContentValidation.Validate(new WeaponCategoryDefinition("", "", null)).Select(e => e.Code).ToArray());

        var badWeapon = new WeaponDefinition("", "", "", 0, 0, (WeaponTargetMode)999, 0);
        var weaponCodes = ContentValidation.Validate(badWeapon).Select(e => e.Code).ToArray();
        Assert.Contains("weapon.id.empty", weaponCodes);
        Assert.Contains("weapon.hitCount.invalid", weaponCodes);
        Assert.Contains("weapon.targetMode.invalid", weaponCodes);

        var multiSegmentGroup = new WeaponDefinition("w-bow", "试弓", "blade", 2, 3, WeaponTargetMode.Group, 0, [new WeaponDamageComponent(DamageChannel.Strike, 1)]);
        Assert.Contains("weapon.hitCount.targetMode", ContentValidation.Validate(multiSegmentGroup).Select(e => e.Code));
        var multiSegmentRandom = multiSegmentGroup with { TargetMode = WeaponTargetMode.Random };
        Assert.Contains("weapon.hitCount.targetMode", ContentValidation.Validate(multiSegmentRandom).Select(e => e.Code));
        var singleSegmentGroup = multiSegmentGroup with { HitCount = 1 };
        Assert.Empty(ContentValidation.Validate(singleSegmentGroup));

        var unknownCategory = valid with { Roles = [ValidRole() with { WeaponCategories = ["unknown"] }] };
        Assert.Contains("role.weaponCategory.unknown", ContentValidation.Validate(unknownCategory).Select(e => e.Code));
        var duplicateSkills = valid with { Skills = [ValidSkill(), ValidSkill()] };
        Assert.Contains("pack.skill.duplicate", ContentValidation.Validate(duplicateSkills).Select(e => e.Code));
    }

    [Fact]
    public void Attribute_scaled_skill_uses_its_channel_panel_and_supports_independent_segments()
    {
        var skill = ValidSkill() with
        {
            PowerTiers = ValidSkill().PowerTiers.Select(tier => tier with
            {
                Effects =
                [
                    new SkillEffectComponent(DamageChannel.Strike, tier.Value - 1),
                    new SkillEffectComponent(DamageChannel.Fire, 1),
                ],
                AttackKind = SkillAttackKind.Physical,
                AttributeCoefficientBasisPoints = 1000,
                HitCount = 3,
                SegmentMultipliersBasisPoints = [6000, 6000, 4000],
            }).ToArray(),
        };

        Assert.Empty(ContentValidation.Validate(skill));

        var missingSource = skill with
        {
            PowerTiers = skill.PowerTiers.Select(tier => tier with
            {
                AttackKind = null,
                AttributeCoefficientBasisPoints = 1000,
            }).ToArray(),
        };
        Assert.Contains("skill.powerTier.coefficient.source", ContentValidation.Validate(missingSource).Select(error => error.Code));
    }



    [Fact]
    public void Charge_first_enemy_pattern_requires_single_target_selection()
    {
        var charge = new WeaponDefinition(
            "w-charge-test",
            "冲锋枪",
            "spear",
            1,
            3,
            WeaponTargetMode.Group,
            0,
            [new WeaponDamageComponent(DamageChannel.Strike, 1)],
            PhysicalCoefficientBasisPoints: 1000,
            AttackPattern: WeaponAttackPattern.ChargeFirstEnemy);

        Assert.Contains(
            "weapon.attackPattern.targetMode",
            ContentValidation.Validate(charge).Select(error => error.Code));
        Assert.Empty(ContentValidation.Validate(charge with { TargetMode = WeaponTargetMode.Single }));
    }


}

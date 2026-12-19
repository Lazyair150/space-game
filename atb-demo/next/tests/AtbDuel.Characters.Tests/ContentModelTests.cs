using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentModelTests
{
    private static RoleCoreDefinition ValidRole() => DomainFixtures.Role();

    private static CharacterContentPack CatalogPack() => new(
        "base",
        "2.2.0",
        DomainFixtures.Shapes,
        [DomainFixtures.Role()],
        [DomainFixtures.Producer()],
        [DomainFixtures.Workbench()],
        [DomainFixtures.Order()],
        [new WeaponCategoryDefinition("blade", "刀剑")],
        [new WeaponDefinition("w-blade", "试刃", "blade", 1, 2, 1, WeaponTargetMode.Single, 0, "中")],
        [new SkillDefinition("sk-blade", "试技", "blade", SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, 1, 3, 1, false)],
        [new RoleKitDefinition("role-wood", "prod", "wb", "order")]);

    [Fact]
    public void Built_in_shape_catalog_has_five_semantic_labels_and_extension_is_versioned()
    {
        var catalog = ShapeCatalog.Default;
        Assert.Equal(1, catalog.Version);
        Assert.Equal([ "木", "火", "土", "金", "水" ], catalog.Shapes.Select(s => s.Name).ToArray());
        Assert.Equal([ "wood", "fire", "earth", "metal", "water" ], catalog.Shapes.Select(s => s.Id.Value).ToArray());
        Assert.Equal(1, catalog.OrdinalOf(DomainFixtures.Wood));
        Assert.Equal(5, catalog.OrdinalOf(DomainFixtures.Water));

        var extended = catalog.WithAdditional(new ShapeDefinition(new ShapeId("sky"), "天", "天", "#ffffff"));
        Assert.Equal(2, extended.Version);
        Assert.Equal(6, extended.Shapes.Count);
        Assert.True(extended.Contains(new ShapeId("sky")));
        Assert.Equal(1, catalog.Version);
        Assert.False(catalog.Contains(new ShapeId("sky")));

        Assert.Throws<ArgumentException>(() => extended.WithAdditional(new ShapeDefinition(new ShapeId("sky"), "天2", "天", "#000000")));
        Assert.Throws<ArgumentException>(() => extended.WithAdditional(new ShapeDefinition(new ShapeId("cloud"), "木", "云", "#000000")));
        Assert.Throws<ArgumentException>(() => ShapeCatalog.Create(1, []));
    }

    [Fact]
    public void Role_core_validation_accepts_valid_role_and_reports_structured_errors()
    {
        var shapes = DomainFixtures.Shapes;
        Assert.Empty(ContentValidation.Validate(ValidRole(), shapes));

        var invalid = new RoleCoreDefinition(
            "",
            "",
            0,
            0,
            [],
            new ShapeId("unknown"),
            LiquidKind.Empty,
            0,
            "");
        var codes = ContentValidation.Validate(invalid, shapes).Select(e => e.Code).ToArray();
        Assert.Equal(
            [
                "role.id.empty",
                "role.name.empty",
                "role.persona.empty",
                "role.hp.invalid",
                "role.tick.invalid",
                "role.capacity.invalid",
                "role.weaponCategories.empty",
                "role.shape.unknown",
                "role.liquid.invalid",
            ],
            codes);

        var duplicateCategories = ValidRole() with { WeaponCategories = ["blade", "blade"] };
        Assert.Equal(["role.weaponCategory.invalid"], ContentValidation.Validate(duplicateCategories, shapes).Select(e => e.Code).ToArray());

        Assert.Equal(["role.liquid.invalid"], ContentValidation.Validate(ValidRole() with { Liquid = LiquidKind.Empty }, shapes).Select(e => e.Code).ToArray());
        Assert.Equal(["role.shape.unknown"], ContentValidation.Validate(ValidRole() with { Shape = new ShapeId("nope") }, shapes).Select(e => e.Code).ToArray());
    }

    [Fact]
    public void Role_single_shape_and_liquid_constrain_only_the_default_producer()
    {
        var shapes = DomainFixtures.Shapes;
        var role = DomainFixtures.Role(shape: DomainFixtures.Wood, liquid: LiquidKind.Yin);

        var defaultProducer = DefaultProducerFactory.FromRole(role, "default-producer", 4, 1, 2);
        Assert.Equal(ProducerOutputKind.Jar, defaultProducer.OutputKind);
        Assert.Equal(DomainFixtures.Wood, defaultProducer.Shape);
        Assert.Equal(LiquidKind.Yin, defaultProducer.Liquid);
        Assert.Empty(ContentValidation.Validate(defaultProducer, shapes));

        // Other producers are free to use shapes/liquids unrelated to the role.
        var otherJarProducer = DomainFixtures.Producer(shape: "fire", liquid: LiquidKind.Yang);
        Assert.Empty(ContentValidation.Validate(otherJarProducer, shapes));
        var liquidProducer = DomainFixtures.LiquidProducer(liquid: LiquidKind.Yang);
        Assert.Empty(ContentValidation.Validate(liquidProducer, shapes));

        // Workbenches and orders are likewise not constrained by the role's single shape/liquid.
        var workbench = new WorkbenchModuleDefinition(
            "wb-other",
            WorkbenchSlot.Main,
            6,
            6,
            [DomainFixtures.Fire, DomainFixtures.Water],
            [DomainFixtures.Metal],
            [LiquidKind.Yang],
            LiquidKind.Yang,
            1);
        Assert.Empty(ContentValidation.Validate(workbench, shapes));

        var order = DomainFixtures.Order("order-other", ("earth", LiquidKind.Yang, 2), ("metal", LiquidKind.Empty, 1));
        Assert.Empty(ContentValidation.Validate(order, shapes));
    }

    [Fact]
    public void Content_pack_validation_is_deterministic_and_reports_duplicates_and_invalid_definitions()
    {
        var shapes = DomainFixtures.Shapes;
        var validPack = new CharacterContentPack(
            "base",
            "2.2.0",
            shapes,
            [DomainFixtures.Role()],
            [DomainFixtures.Producer()],
            [DomainFixtures.Workbench()],
            [DomainFixtures.Order()],
            [new WeaponCategoryDefinition("blade", "刀剑")],
            [new WeaponDefinition("w-blade", "试刃", "blade", 1, 2, 1, WeaponTargetMode.Single, 0, "中")],
            [new SkillDefinition("sk-blade", "试技", "blade", SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, 1, 3, 1, false)],
            [new RoleKitDefinition("role-wood", "prod", "wb", "order")]);
        Assert.Empty(ContentValidation.Validate(validPack));

        var invalidProducerJarWithoutShape = new ProducerModuleDefinition("bad-p", 1, ProducerOutputKind.Jar, 1, 2, null, LiquidKind.Yin);
        Assert.Equal(["producer.shape.required"], ContentValidation.Validate(invalidProducerJarWithoutShape, shapes).Select(e => e.Code).ToArray());

        var invalidLiquidWithShape = new ProducerModuleDefinition("bad-p2", 1, ProducerOutputKind.Liquid, 1, 2, DomainFixtures.Wood, LiquidKind.Yin);
        Assert.Equal(["producer.shape.unexpected"], ContentValidation.Validate(invalidLiquidWithShape, shapes).Select(e => e.Code).ToArray());

        var badWorkbench = new WorkbenchModuleDefinition(
            "",
            WorkbenchSlot.Main,
            0,
            0,
            [DomainFixtures.Wood, DomainFixtures.Wood],
            [new ShapeId("unknown")],
            [LiquidKind.Yang, LiquidKind.Yang],
            LiquidKind.Yin,
            3);
        var workbenchCodes = ContentValidation.Validate(badWorkbench, shapes).Select(e => e.Code).ToArray();
        Assert.Contains("workbench.id.empty", workbenchCodes);
        Assert.Contains("workbench.capacity.invalid", workbenchCodes);
        Assert.Contains("workbench.shape.duplicate", workbenchCodes);
        Assert.Contains("workbench.shape.unknown", workbenchCodes);
        Assert.Contains("workbench.acceptedLiquid.duplicate", workbenchCodes);
        Assert.Contains("workbench.stored.invalid", workbenchCodes);
        Assert.Equal(
            ["workbench.stored.invalid"],
            ContentValidation.Validate(
                    DomainFixtures.Workbench() with { StoredLiquidType = LiquidKind.Empty, StoredLiquidCount = 0 },
                    shapes)
                .Select(e => e.Code)
                .ToArray());

        var badOrder = new OrderModuleDefinition(
            "",
            OrderType.B,
            [
                new OrderRequirement(new ShapeId("unknown"), LiquidKind.Yin, 1),
                new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 0),
                new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 1),
            ]);
        var orderCodes = ContentValidation.Validate(badOrder, shapes).Select(e => e.Code).ToArray();
        Assert.Equal(
            ["order.id.empty", "order.requirement.shape.unknown", "order.requirement.count.invalid", "order.requirement.duplicate"],
            orderCodes);

        var duplicatePack = validPack with
        {
            Roles = [DomainFixtures.Role(), DomainFixtures.Role()],
            Producers = [DomainFixtures.Producer(), DomainFixtures.Producer()],
            Workbenches = [DomainFixtures.Workbench(), DomainFixtures.Workbench()],
            Orders = [DomainFixtures.Order(), DomainFixtures.Order()],
            Version = "",
        };
        var first = ContentValidation.Validate(duplicatePack).Select(e => e.Code + "@" + e.Path).ToArray();
        var second = ContentValidation.Validate(duplicatePack).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Equal(first, second);
        Assert.Contains("pack.version.empty@pack.version", first);
        Assert.Contains("pack.role.duplicate@roles[1].id", first);
        Assert.Contains("pack.producer.duplicate@producers[1].definitionId", first);
        Assert.Contains("pack.workbench.duplicate@workbenches[1].definitionId", first);
        Assert.Contains("pack.order.duplicate@orders[1].definitionId", first);
    }

    [Fact]
    public void Content_2_1_catalog_validation_reports_blank_values_duplicates_and_unknown_references()
    {
        var valid = CatalogPack();
        Assert.Empty(ContentValidation.Validate(valid));

        var absent = valid with { WeaponCategories = [], Weapons = [], Skills = [] };
        var absentCodes = ContentValidation.Validate(absent).Select(e => e.Code).ToArray();
        Assert.Contains("pack.weaponCategories.empty", absentCodes);
        Assert.Contains("pack.weapons.empty", absentCodes);
        Assert.Contains("pack.skills.empty", absentCodes);

        var badCategory = new WeaponCategoryDefinition("", "", null);
        Assert.Equal(
            ["weaponCategory.id.empty", "weaponCategory.name.empty"],
            ContentValidation.Validate(badCategory).Select(e => e.Code).ToArray());

        var badWeapon = new WeaponDefinition("", "", "", 0, 0, 0, (WeaponTargetMode)999, 0, "");
        Assert.Equal(
            [
                "weapon.id.empty",
                "weapon.name.empty",
                "weapon.category.empty",
                "weapon.hitCount.invalid",
                "weapon.damagePerHit.invalid",
                "weapon.range.invalid",
                "weapon.targetMode.invalid",
                "weapon.weight.empty",
            ],
            ContentValidation.Validate(badWeapon).Select(e => e.Code).ToArray());

        var badSkill = new SkillDefinition("", "", "", (SkillEffect)999, (SkillTargetSide)999, (WeaponTargetMode)999, 0, 0, 0, false);
        Assert.Equal(
            [
                "skill.id.empty",
                "skill.name.empty",
                "skill.category.empty",
                "skill.effect.invalid",
                "skill.targetSide.invalid",
                "skill.targetMode.invalid",
                "skill.range.invalid",
                "skill.value.invalid",
                "skill.maxTargets.invalid",
            ],
            ContentValidation.Validate(badSkill).Select(e => e.Code).ToArray());

        var unknownReference = valid with
        {
            Roles = [DomainFixtures.Role() with { WeaponCategories = ["missing"] }],
            Weapons = [valid.Weapons[0] with { Category = "missing" }],
            Skills = [valid.Skills[0] with { Category = "missing" }],
        };
        var referenceErrors = ContentValidation.Validate(unknownReference).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Contains("role.weaponCategory.unknown@roles[0].weaponCategories[0]", referenceErrors);
        Assert.Contains("weapon.category.unknown@weapons[0].category", referenceErrors);
        Assert.Contains("skill.category.unknown@skills[0].category", referenceErrors);

        var duplicate = valid with
        {
            WeaponCategories = [valid.WeaponCategories[0], valid.WeaponCategories[0]],
            Weapons = [valid.Weapons[0], valid.Weapons[0]],
            Skills = [valid.Skills[0], valid.Skills[0]],
        };
        var duplicateErrors = ContentValidation.Validate(duplicate).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Contains("pack.weaponCategory.duplicate@weaponCategories[1].id", duplicateErrors);
        Assert.Contains("pack.weapon.duplicate@weapons[1].id", duplicateErrors);
        Assert.Contains("pack.skill.duplicate@skills[1].id", duplicateErrors);

        // A declared category may exist without any role or weapon reference.
        var orphan = valid with { WeaponCategories = [valid.WeaponCategories[0], new WeaponCategoryDefinition("orphan", "未用类别")] };
        Assert.Empty(ContentValidation.Validate(orphan));
    }

    [Fact]
    public void Order_difficulty_metadata_is_optional_and_validated_without_rule_binding()
    {
        var shapes = DomainFixtures.Shapes;
        var requirements = new[] { new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 3) };
        var plain = new OrderModuleDefinition("order-d0", OrderType.A, requirements);
        Assert.Equal(0, plain.Difficulty);
        Assert.Empty(ContentValidation.Validate(plain, shapes));

        var detailed = new OrderModuleDefinition("order-d5", OrderType.B, requirements, Difficulty: 5);
        Assert.Equal(5, detailed.Difficulty);
        Assert.Equal(3, detailed.Requirements[0].Count);
        Assert.Empty(ContentValidation.Validate(detailed, shapes));

        var invalid = new OrderModuleDefinition("order-bad", OrderType.A, requirements, Difficulty: -1);
        Assert.Equal(["order.difficulty.invalid"], ContentValidation.Validate(invalid, shapes).Select(e => e.Code).ToArray());

        // v3 runtime forbids a single order mixing Yin and Yang liquids; content validation mirrors it.
        var mixed = new OrderModuleDefinition(
            "order-mixed",
            OrderType.A,
            [new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 1), new OrderRequirement(DomainFixtures.Fire, LiquidKind.Yang, 1)]);
        var mixedErrors = ContentValidation.Validate(mixed, shapes);
        var mixedError = Assert.Single(mixedErrors);
        Assert.Equal("order.liquid.mixed", mixedError.Code);
        Assert.Equal("order.requirements", mixedError.Path);
        Assert.Contains("Yin and Yang", mixedError.Message, StringComparison.Ordinal);
    }
}

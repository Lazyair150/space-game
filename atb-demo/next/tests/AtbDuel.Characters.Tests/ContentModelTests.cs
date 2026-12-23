using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentModelTests
{
    private static RoleCoreDefinition ValidRole() => DomainFixtures.Role();

    private static RoleCoreDefinition BoundRole()
    {
        var role = DomainFixtures.Role();
        return role with { World = role.World with { Order = role.World.Order with { SkillId = "sk-blade" } } };
    }

    private static CharacterContentPack CatalogPack() => new(
        "base",
        "2.5.0",
        DomainFixtures.Shapes,
        [BoundRole()],
        [new WeaponCategoryDefinition("blade", "刀剑")],
        [new WeaponDefinition("w-blade", "试刃", "blade", 1, 2, 1, WeaponTargetMode.Single, 0, "中", DefaultSkillIds: ["sk-blade"])],
        [new SkillDefinition("sk-blade", "试技", "blade", SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, 1, 3, 1, false,
            PowerTiers: [new SkillPowerTierDefinition(0, 3, 1)])]);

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
            new RoleWorldConstructDefinition(
                new ShapeId("unknown"),
                LiquidKind.Empty,
                0,
                DomainFixtures.Producer(),
                DomainFixtures.Workbench(),
                DomainFixtures.Order()),
            "");
        var codes = ContentValidation.Validate(invalid, shapes).Select(e => e.Code).ToArray();
        Assert.Equal(
            [
                "role.id.empty",
                "role.name.empty",
                "role.persona.empty",
                "role.hp.invalid",
                "role.tick.invalid",
                "role.weaponCategories.empty",
                "role.capacity.invalid",
                "role.shape.unknown",
                "role.liquid.invalid",
            ],
            codes);

        var duplicateCategories = ValidRole() with { WeaponCategories = ["blade", "blade"] };
        Assert.Equal(["role.weaponCategory.invalid"], ContentValidation.Validate(duplicateCategories, shapes).Select(e => e.Code).ToArray());

        var valid = ValidRole();
        var badLiquid = valid with { World = valid.World with { Liquid = LiquidKind.Empty } };
        Assert.Equal(["role.liquid.invalid"], ContentValidation.Validate(badLiquid, shapes).Select(e => e.Code).ToArray());
        var badShape = valid with { World = valid.World with { Shape = new ShapeId("nope") } };
        Assert.Equal(["role.shape.unknown"], ContentValidation.Validate(badShape, shapes).Select(e => e.Code).ToArray());
        var missingWorld = new RoleCoreDefinition(valid.Id, valid.Name, valid.MaxHp, valid.BaseTick, valid.WeaponCategories, null!, valid.Persona);
        Assert.Equal(["role.world.missing"], ContentValidation.Validate(missingWorld, shapes).Select(e => e.Code).ToArray());
    }

    [Fact]
    public void Role_world_construct_embeds_its_own_modules_and_does_not_constrain_other_constructs()
    {
        var shapes = DomainFixtures.Shapes;
        var role = DomainFixtures.Role(shape: DomainFixtures.Wood, liquid: LiquidKind.Yin);

        Assert.NotNull(role.World);
        Assert.Equal(DomainFixtures.Wood, role.World.Shape);
        Assert.Equal(role.World.Shape, role.Shape);
        Assert.Equal(role.World.Liquid, role.Liquid);
        Assert.Equal(role.World.ResourceZoneInitialCapacity, role.ResourceZoneInitialCapacity);
        Assert.Equal(DomainFixtures.Wood, role.World.Producer.Shape);
        Assert.Equal(LiquidKind.Yin, role.World.Producer.Liquid);
        Assert.Empty(ContentValidation.Validate(role.World.Producer, shapes));
        Assert.Empty(ContentValidation.Validate(role.World.Workbench, shapes));
        Assert.Empty(ContentValidation.Validate(role.World.Order, shapes));
        Assert.Empty(ContentValidation.Validate(role, shapes));

        // Other roles/construct modules are free to use shapes/liquids unrelated to this role.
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
            "2.5.0",
            shapes,
            [BoundRole()],
            [new WeaponCategoryDefinition("blade", "刀剑")],
            [new WeaponDefinition("w-blade", "试刃", "blade", 1, 2, 1, WeaponTargetMode.Single, 0, "中")],
            [new SkillDefinition("sk-blade", "试技", "blade", SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, 1, 3, 1, false)]);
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
            Version = "",
        };
        var first = ContentValidation.Validate(duplicatePack).Select(e => e.Code + "@" + e.Path).ToArray();
        var second = ContentValidation.Validate(duplicatePack).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Equal(first, second);
        Assert.Contains("pack.version.empty@pack.version", first);
        Assert.Contains("pack.role.duplicate@roles[1].id", first);

        // Embedded module errors are reported through the owning role's world path.
        var firstRole = DomainFixtures.Role();
        var badWorld = firstRole with
        {
            World = firstRole.World with
            {
                Producer = firstRole.World.Producer with { Liquid = LiquidKind.Empty },
                Workbench = firstRole.World.Workbench with { JarCapacity = 0 },
                Order = firstRole.World.Order with { Difficulty = -1 },
            },
        };
        var badPack = validPack with { Roles = [badWorld] };
        var worldErrors = ContentValidation.Validate(badPack).Select(e => e.Code + "@" + e.Path).ToArray();
        Assert.Contains("producer.liquid.invalid@roles[0].world.producer.liquid", worldErrors);
        Assert.Contains("workbench.capacity.invalid@roles[0].world.workbench.capacities", worldErrors);
        Assert.Contains("order.difficulty.invalid@roles[0].world.order.difficulty", worldErrors);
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

        var unknownDefaultSkill = valid with
        {
            Weapons = [valid.Weapons[0] with { DefaultSkillIds = ["missing-skill"] }],
        };
        Assert.Contains(
            "weapon.defaultSkill.unknown@weapons[0].defaultSkillIds[0]",
            ContentValidation.Validate(unknownDefaultSkill).Select(e => e.Code + "@" + e.Path));

        var invalidTiers = valid with
        {
            Skills =
            [
                valid.Skills[0] with
                {
                    PowerTiers =
                    [
                        new SkillPowerTierDefinition(2, 3, 1),
                        new SkillPowerTierDefinition(2, 4, 1),
                    ],
                },
            ],
        };
        Assert.Contains(
            "skill.powerTier.duplicate@skills[0].powerTiers[1].difficulty",
            ContentValidation.Validate(invalidTiers).Select(e => e.Code + "@" + e.Path));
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

        var oversized = new OrderModuleDefinition(
            "order-ten",
            OrderType.A,
            [new OrderRequirement(DomainFixtures.Wood, LiquidKind.Yin, 10)]);
        var oversizedError = Assert.Single(ContentValidation.Validate(oversized, shapes));
        Assert.Equal("order.requirements.totalTooLarge", oversizedError.Code);

        var lineShapes = shapes.Shapes.OrderBy(shape => shape.Id.Value, StringComparer.Ordinal).Take(5).ToArray();
        var lines = new List<OrderRequirement>();
        foreach (var shape in lineShapes)
        {
            lines.Add(new OrderRequirement(shape.Id, LiquidKind.Empty, 1));
            lines.Add(new OrderRequirement(shape.Id, LiquidKind.Yin, 1));
        }
        Assert.Equal(10, lines.Count);
        var manyTypes = new OrderModuleDefinition("order-many-types", OrderType.A, lines);
        var manyErrors = ContentValidation.Validate(manyTypes, shapes);
        Assert.Contains(manyErrors, e => e.Code == "order.requirements.tooManyTypes");
        Assert.Contains(manyErrors, e => e.Code == "order.requirements.totalTooLarge");
    }

    [Fact]
    public void Skill_order_plans_are_owned_by_skill_grants_not_by_order_definitions()
    {
        var valid = CatalogPack();
        var role = valid.Roles[0];
        var order = role.World.Order;
        var grant = new SkillOrderPlanGrantDefinition(
            "sk-blade",
            "plan-blade",
            order.DefinitionId,
            order.Difficulty);

        var noLegacyBinding = valid with
        {
            Weapons =
            [
                valid.Weapons[0] with { DefaultSkillOrderPlans = [grant] },
            ],
            Roles =
            [
                role with
                {
                    World = role.World with { Order = order with { SkillId = null } },
                },
            ],
        };
        Assert.Empty(ContentValidation.Validate(noLegacyBinding));

        var weaponOwnedPlan = valid with
        {
            Weapons =
            [
                valid.Weapons[0] with { DefaultSkillOrderPlans = [grant] },
            ],
        };
        Assert.Empty(ContentValidation.Validate(weaponOwnedPlan));

        var roleOwnedPlan = valid with
        {
            Weapons = [valid.Weapons[0] with { DefaultSkillIds = [] }],
            Skills = valid.Skills.Select(skill => skill.Id == "sk-blade"
                ? skill with { Kind = SkillKind.Character }
                : skill).ToArray(),
            Roles =
            [
                role with
                {
                    DefaultSkillIds = ["sk-blade"],
                    DefaultSkillOrderPlans = [grant],
                    World = role.World with { Order = order with { SkillId = null } },
                },
            ],
        };
        Assert.Empty(ContentValidation.Validate(roleOwnedPlan));

        var unknownSkill = weaponOwnedPlan with
        {
            Weapons =
            [
                weaponOwnedPlan.Weapons[0] with
                {
                    DefaultSkillOrderPlans = [grant with { SkillDefinitionId = "missing-skill" }],
                },
            ],
        };
        Assert.Contains(
            "skillOrderPlan.skillUnknown@weapons[0].defaultSkillOrderPlans[0].skillDefinitionId",
            ContentValidation.Validate(unknownSkill).Select(error => error.Code + "@" + error.Path));

        var tooCheap = weaponOwnedPlan with
        {
            Skills =
            [
                weaponOwnedPlan.Skills[0] with
                {
                    PowerTiers =
                    [
                        new SkillPowerTierDefinition(order.Difficulty, 9, 1, MinimumTotalJars: 9),
                    ],
                },
            ],
        };
        Assert.Contains(
            "skillOrderPlan.costTooLow@weapons[0].defaultSkillOrderPlans[0].orderDefinitionId",
            ContentValidation.Validate(tooCheap).Select(error => error.Code + "@" + error.Path));
    }

    [Fact]
    public void Skill_instances_are_owner_scoped_and_current_weapon_view_does_not_copy_them()
    {
        var characterOwner = SkillOwnerRef.Character("character-7");
        var weaponOwner = SkillOwnerRef.Weapon("weapon-instance-42");
        var characterSkill = new SkillInstance(
            new SkillInstanceId("skill-instance-character-7-1"),
            "sk-heal",
            characterOwner,
            []);
        var weaponSkill = new SkillInstance(
            new SkillInstanceId("skill-instance-weapon-42-1"),
            "sk-blade",
            weaponOwner,
            [new SkillOrderPlanDefinition("plan-heavy", "order-heavy", 5)]);

        var characterLibrary = new SkillLibrary([characterSkill]);
        var weaponLibrary = new SkillLibrary([weaponSkill]);
        var available = new CharacterSkillLibrary(characterLibrary, weaponLibrary);

        Assert.Equal(2, available.Available.Count);
        Assert.Equal(characterSkill.Id, available.Available[0].Id);
        Assert.Equal(weaponSkill.Id, available.Available[1].Id);
        Assert.Same(weaponLibrary.Instances.Single(), available.CurrentWeaponSkills.Instances.Single());
        Assert.Single(available.CharacterSkills.Instances);
        Assert.Single(available.CurrentWeaponSkills.Instances);

        var updatedWeaponLibrary = weaponLibrary.Add(weaponSkill with
        {
            Id = new SkillInstanceId("skill-instance-weapon-42-2"),
            DefinitionId = "sk-second",
        });
        Assert.Single(weaponLibrary.Instances);
        Assert.Equal(2, updatedWeaponLibrary.Instances.Count);
        Assert.Throws<ArgumentException>(() => new SkillLibrary([weaponSkill, weaponSkill]));
    }

    [Fact]
    public void Skill_power_tiers_resolve_only_explicit_order_difficulty()
    {
        var skill = new SkillDefinition(
            "sk-tiered",
            "分档技能",
            "blade",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            1,
            2,
            1,
            false,
            PowerTiers:
            [
                new SkillPowerTierDefinition(2, 2, 1),
                new SkillPowerTierDefinition(5, 7, 2),
            ]);

        Assert.Equal(2, SkillPowerTierResolver.Resolve(skill, 2).Value);
        Assert.Equal(7, SkillPowerTierResolver.Resolve(skill, 5).Value);
        Assert.Throws<InvalidOperationException>(() => SkillPowerTierResolver.Resolve(skill, 3));
        Assert.Empty(SkillPowerTierResolver.Validate(skill));

        var duplicate = skill with
        {
            PowerTiers = [new SkillPowerTierDefinition(2, 2, 1), new SkillPowerTierDefinition(2, 4, 1)],
        };
        Assert.Contains(SkillPowerTierResolver.Validate(duplicate), message => message.Contains("more than once", StringComparison.Ordinal));
    }

    [Fact]
    public void Skill_effect_level_is_selected_from_actual_jar_demand_and_ignores_order_difficulty()
    {
        var skill = new SkillDefinition(
            "sk-jar-levels",
            "三档技能",
            "blade",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            1,
            2,
            1,
            false,
            PowerTiers:
            [
                new SkillPowerTierDefinition(5, 2, 1, MinimumTotalJars: 2, Level: 1),
                new SkillPowerTierDefinition(3, 5, 2, MinimumTotalJars: 5, Level: 2),
                new SkillPowerTierDefinition(8, 9, 3, MinimumTotalJars: 8, Level: 3),
            ]);

        Assert.Null(SkillPowerTierResolver.ResolveForResourceDemand(skill, 1));
        Assert.Equal(1, SkillPowerTierResolver.ResolveForResourceDemand(skill, 2)!.Level);
        Assert.Equal(1, SkillPowerTierResolver.ResolveForResourceDemand(skill, 4)!.Level);
        Assert.Equal(2, SkillPowerTierResolver.ResolveForResourceDemand(skill, 5)!.Level);
        Assert.Equal(2, SkillPowerTierResolver.ResolveForResourceDemand(skill, 7)!.Level);
        Assert.Equal(3, SkillPowerTierResolver.ResolveForResourceDemand(skill, 10)!.Level);
        Assert.Equal(9, SkillPowerTierResolver.ResolveForResourceDemand(skill, 10)!.Value);
        Assert.Empty(SkillPowerTierResolver.Validate(skill));
    }

    [Fact]
    public void Explicit_skill_levels_require_unique_levels_and_increasing_jar_thresholds()
    {
        var skill = new SkillDefinition(
            "sk-invalid-levels",
            "非法等级",
            "blade",
            SkillEffect.Damage,
            SkillTargetSide.Enemy,
            WeaponTargetMode.Single,
            1,
            2,
            1,
            false,
            PowerTiers:
            [
                new SkillPowerTierDefinition(1, 2, 1, MinimumTotalJars: 5, Level: 1),
                new SkillPowerTierDefinition(2, 3, 1, MinimumTotalJars: 4, Level: 2),
                new SkillPowerTierDefinition(3, 4, 1, MinimumTotalJars: 8, Level: 2),
            ]);

        var errors = SkillPowerTierResolver.Validate(skill);
        Assert.Contains(errors, error => error.Contains("declares level 2 more than once", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("strictly more Jars", StringComparison.Ordinal));
    }
}

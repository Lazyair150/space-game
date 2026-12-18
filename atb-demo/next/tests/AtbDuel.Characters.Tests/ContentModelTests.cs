using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentModelTests
{
    private static RoleCoreDefinition ValidRole() => DomainFixtures.Role();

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
            0);
        var codes = ContentValidation.Validate(invalid, shapes).Select(e => e.Code).ToArray();
        Assert.Equal(
            [
                "role.id.empty",
                "role.name.empty",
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
            "2.0.0",
            shapes,
            [DomainFixtures.Role()],
            [DomainFixtures.Producer()],
            [DomainFixtures.Workbench()],
            [DomainFixtures.Order()]);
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

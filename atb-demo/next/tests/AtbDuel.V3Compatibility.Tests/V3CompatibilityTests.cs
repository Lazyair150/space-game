using AtbDuel.Characters;
using AtbDuel.V3Integration;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.V3Compatibility.Tests;

/// <summary>
/// Differential/conformance suite for the embedded v3 runtime boundary (R5-v3):
/// explicit API version pin, adapter vs direct v3 world parity across delivery and
/// workbench-operation paths, extended shape catalogs, and the v3 order-demand rule
/// against our content validation.
/// </summary>
public sealed class V3CompatibilityTests
{
    private static readonly ShapeId Wood = new("wood");
    private static readonly ShapeId Fire = new("fire");
    private static readonly ShapeId Sky = new("sky");

    private static V3ShapeDefinition[] ToV3Shapes(ShapeCatalog catalog)
        => catalog.Shapes
            .Select(s => new V3ShapeDefinition(catalog.OrdinalOf(s.Id), s.Name, s.Symbol, s.Color))
            .ToArray();

    private static string ShapeName(ShapeCatalog catalog, ShapeId shape) => catalog.Get(shape).Name;

    private static V3Liquid ToV3(LiquidKind liquid) => liquid switch
    {
        LiquidKind.Empty => V3Liquid.Empty,
        LiquidKind.Yin => V3Liquid.Yin,
        LiquidKind.Yang => V3Liquid.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private static WorkbenchModuleDefinition WorkbenchDef(
        ShapeCatalog catalog,
        params ShapeId[] mainShapes)
        => new(
            "wb-v3-parity",
            WorkbenchSlot.Main,
            6,
            6,
            mainShapes,
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            0);

    private static V3WorkbenchDefinition ToV3Workbench(ShapeCatalog catalog, WorkbenchModuleDefinition definition)
        => new(
            JarCapacity: definition.JarCapacity,
            LiquidCapacity: definition.LiquidCapacity,
            MainShapes: definition.MainShapes.Select(s => ShapeName(catalog, s)).ToArray(),
            ExtraShapes: definition.ExtraShapes.Select(s => ShapeName(catalog, s)).ToArray(),
            AcceptedLiquids: definition.AcceptedLiquids.Select(ToV3).ToArray(),
            StoredLiquidType: ToV3(definition.StoredLiquidType),
            StoredLiquidCount: definition.StoredLiquidCount);

    private static RoleWorldConstructDefinition RoleWorld(ShapeId shape) => new(
        shape,
        LiquidKind.Yin,
        4,
        new ProducerModuleDefinition("prod-v3", 2, ProducerOutputKind.Jar, 1, 2, shape, LiquidKind.Yin),
        new WorkbenchModuleDefinition("wb-v3", WorkbenchSlot.Main, 6, 6, [shape], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0));

    private static CharacterDomainSetup DomainSetup(ShapeCatalog catalog, ShapeId roleShape)
        => CharacterDomainSetup.ForRole(
            new CharacterDomainId(1),
            new RoleCoreDefinition("role-v3", "V3 role", 10, 2, ["blade"], RoleWorld(roleShape), "V3 role persona"),
            catalog,
            [LiquidKind.Yin, LiquidKind.Yang],
            4,
            4,
            LiquidKind.Yin,
            1);

    private static V3WorldSession CreateDirectWorld(
        ShapeCatalog catalog,
        WorkbenchModuleDefinition? mainWorkbench,
        V3WorkbenchDefinition? mainV3Workbench)
    {
        if (mainWorkbench is not null)
        {
            Assert.NotNull(mainV3Workbench);
        }

        return V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: mainV3Workbench,
            SecondaryWorkbench: null,
            InitialJars: null,
            InitialResourceLiquidType: V3Liquid.Yin,
            InitialResourceLiquidCount: 1,
            ResourceJarCapacity: 4,
            ResourceLiquidCapacity: 4,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
            ShapeCatalog: ToV3Shapes(catalog)));
    }

    private static int V3LiquidCount(V3ZoneSnapshot zone, V3Liquid liquid)
    {
        if (zone.LiquidStocks is not null)
        {
            return zone.LiquidStocks.Where(s => s.Type == liquid).Sum(s => s.Count);
        }

        return zone.StoredLiquidType == liquid ? zone.StoredLiquidCount : 0;
    }

    private static int AdapterLiquidCount(ResourceView view, LiquidKind liquid)
        => view.LiquidStocks.Where(s => s.Liquid == liquid).Sum(s => s.Count);

    private static void AssertDeliveryParity(
        ShapeCatalog catalog,
        WorkbenchModuleDefinition workbench,
        ShapeId jarShape,
        LiquidKind jarLiquid,
        string orderShapeName,
        LiquidKind orderLiquid,
        bool expectFeasible)
    {
        var v3Workbench = ToV3Workbench(catalog, workbench);
        using var backend = new V3DomainBackend(new CharacterDomainBackendSpec(catalog, DomainSetup(catalog, Wood)));
        var installed = backend.InstallWorkbench(workbench);
        Assert.True(installed.Accepted, installed.ErrorCode);
        Assert.True(backend.AddJar(jarShape, jarLiquid));

        using var direct = CreateDirectWorld(catalog, workbench, v3Workbench);
        var added = direct.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType(ShapeName(catalog, jarShape), ToV3(jarLiquid)),
            out _);
        Assert.True(added.Accepted, added.Message);

        var order = new OrderModuleDefinition(
            "order-v3-parity",
            OrderType.A,
            [new OrderRequirement(catalog.Shapes.First(s => s.Name == orderShapeName).Id, orderLiquid, 1)]);
        Assert.Empty(ContentValidation.Validate(order, catalog));

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType(orderShapeName, ToV3(orderLiquid))] = 1 });

        var adapterPreview = backend.PreviewOrder(order);
        var directPreview = direct.PreviewOrder(request);
        Assert.Equal(expectFeasible, directPreview.Feasible);
        Assert.Equal(directPreview.Feasible, adapterPreview.Feasible);
        Assert.Equal(directPreview.TotalJars, adapterPreview.TotalJars);
        if (directPreview.Feasible)
        {
            Assert.Equal(directPreview.PlannerCost, adapterPreview.PlannerCost);
        }

        var adapterExecution = backend.ExecuteOrder(order, 32);
        var started = direct.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);
        var run = direct.RunUntilIdle(32);
        Assert.False(run.Blocked);
        Assert.True(direct.TryGetExecution(handle, out var directExecution));
        Assert.NotNull(directExecution);

        Assert.Equal(OrderMacroOutcome.Delivered, adapterExecution.Outcome);
        Assert.Equal(V3ExecutionState.Delivered, directExecution!.State);
        Assert.Equal(directExecution.DeliveredJars, adapterExecution.DeliveredJars);
        Assert.Equal(directExecution.TotalJars, adapterExecution.TotalJars);
        Assert.Equal(directExecution.EventCount, adapterExecution.EventCount);
        Assert.Equal(directExecution.ActualCost, adapterExecution.ActualCost);

        // Stage transitions are reported across the macro boundary from the same scheduler
        // snapshots, starting at the start snapshot and ending at the terminal delivered stage.
        Assert.NotEmpty(adapterExecution.Stages);
        Assert.Equal(OrderExecutionStageState.Locked, adapterExecution.Stages[0].State);
        Assert.Equal(0, adapterExecution.Stages[0].SchedulerTick);
        var finalStage = adapterExecution.Stages[^1];
        Assert.Equal(OrderExecutionStageState.Delivered, finalStage.State);
        Assert.Equal(directExecution.StageIndex, finalStage.StageIndex);
        Assert.Equal(directExecution.StageName, finalStage.StageName);
        Assert.Equal(directExecution.StageOk, finalStage.StageOk);
        Assert.Equal(directExecution.DeliveredJars, finalStage.DeliveredJars);
        Assert.Equal(directExecution.TotalJars, finalStage.TotalJars);
        Assert.Equal(directExecution.ActualCost, finalStage.ActualCost);
        Assert.Equal(
            adapterExecution.Stages.Select(stage => stage.SchedulerTick).OrderBy(tick => tick),
            adapterExecution.Stages.Select(stage => stage.SchedulerTick));
        Assert.Equal(adapterExecution.Stages.Count, adapterExecution.Stages
            .Select(stage => (stage.State, stage.StageIndex, stage.StageName, stage.StageOk))
            .Distinct()
            .Count());

        var adapterResource = backend.CaptureResource();
        var directZone = direct.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource);
        Assert.Equal(directZone.Jars.Count, adapterResource.JarCount);
        Assert.Equal(V3LiquidCount(directZone, V3Liquid.Yin), AdapterLiquidCount(adapterResource, LiquidKind.Yin));
        Assert.Equal(V3LiquidCount(directZone, V3Liquid.Yang), AdapterLiquidCount(adapterResource, LiquidKind.Yang));
        Assert.Equal(0, adapterResource.JarCount);
    }

    [Fact]
    public void V3_api_version_is_explicitly_pinned_and_incompatible_versions_fail_loudly()
    {
        Assert.Equal("1.0.0-preview.25", V3IntegrationCompatibility.SupportedV3ApiVersion);
        Assert.Equal(V3IntegrationCompatibility.SupportedV3ApiVersion, V3IntegrationCompatibility.CurrentV3ApiVersion);
        Assert.True(V3IntegrationCompatibility.IsCompatible(V3WorldSession.ApiVersion));
        Assert.False(V3IntegrationCompatibility.IsCompatible("1.0.0-preview.23"));
        Assert.False(V3IntegrationCompatibility.IsCompatible(null));

        V3IntegrationCompatibility.EnsureCompatible(V3WorldSession.ApiVersion);
        var error = Assert.Throws<InvalidOperationException>(
            () => V3IntegrationCompatibility.EnsureCompatible("1.0.0-preview.23"));
        Assert.Contains("1.0.0-preview.25", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Adapter_direct_delivery_matches_direct_v3_runtime()
    {
        var catalog = ShapeCatalog.Default;
        var workbench = WorkbenchDef(catalog, Wood);
        AssertDeliveryParity(catalog, workbench, Wood, LiquidKind.Yin, "木", LiquidKind.Yin, expectFeasible: true);
    }

    [Fact]
    public void Adapter_workbench_fill_operation_matches_direct_v3_runtime()
    {
        // Fill: an empty wood jar becomes a wood + stored Yin jar, consuming one stored liquid.
        var catalog = ShapeCatalog.Default;
        var workbench = new WorkbenchModuleDefinition(
            "wb-v3-fill",
            WorkbenchSlot.Main,
            6,
            6,
            [Wood],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            1);
        AssertDeliveryParity(catalog, workbench, Wood, LiquidKind.Empty, "木", LiquidKind.Yin, expectFeasible: true);

        using var backend = new V3DomainBackend(new CharacterDomainBackendSpec(catalog, DomainSetup(catalog, Wood)));
        var installed = backend.InstallWorkbench(workbench);
        Assert.True(installed.Accepted, installed.ErrorCode);
        Assert.True(backend.AddJar(Wood, LiquidKind.Empty));
        var order = new OrderModuleDefinition(
            "order-v3-fill",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);
        var execution = backend.ExecuteOrder(order, 32);
        Assert.Equal(OrderMacroOutcome.Delivered, execution.Outcome);
        Assert.Equal(1, execution.DeliveredJars);
        var resource = backend.CaptureResource();
        Assert.Equal(0, resource.JarCount);
        Assert.Equal(1, AdapterLiquidCount(resource, LiquidKind.Yin));
    }

    [Fact]
    public void Adapter_accepts_extended_versioned_shape_catalog_and_parity_holds()
    {
        var catalog = ShapeCatalog.Default.WithAdditional(new ShapeDefinition(Sky, "天", "天", "#ffffff"));
        var workbench = WorkbenchDef(catalog, Sky);
        AssertDeliveryParity(catalog, workbench, Sky, LiquidKind.Yang, "天", LiquidKind.Yang, expectFeasible: true);
    }

    [Fact]
    public void Mixed_yin_yang_order_is_rejected_by_v3_runtime_and_by_content_validation()
    {
        var catalog = ShapeCatalog.Default;
        var workbench = WorkbenchDef(catalog, Wood, Fire);
        var v3Workbench = ToV3Workbench(catalog, workbench);
        using var direct = CreateDirectWorld(catalog, workbench, v3Workbench);
        var counts = new Dictionary<V3JarType, int>
        {
            [new V3JarType("木", V3Liquid.Yin)] = 1,
            [new V3JarType("火", V3Liquid.Yang)] = 1,
        };
        var preview = direct.PreviewOrder(new V3OrderRequest(V3OrderType.A, counts));
        Assert.False(preview.Feasible);
        var started = direct.StartOrder(new V3OrderRequest(V3OrderType.A, counts), out _);
        Assert.False(started.Accepted);
        Assert.Equal(V3ErrorCode.InvalidArgument, started.ErrorCode);

        var mixedOrder = new OrderModuleDefinition(
            "order-mixed",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1), new OrderRequirement(Fire, LiquidKind.Yang, 1)]);
        var error = Assert.Single(ContentValidation.Validate(mixedOrder, catalog));
        Assert.Equal("order.liquid.mixed", error.Code);
        Assert.Equal("order.requirements", error.Path);
    }

    [Fact]
    public void Base_content_orders_are_representable_as_v3_order_demands()
    {
        var parsed = ContentPackV2Codec.Parse(LoadBasePack());
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => $"{e.Code}@{e.Path}")));
        var document = parsed.Document!;
        foreach (var order in document.OrderLibrary)
        {
            Assert.Empty(ContentValidation.Validate(order, document.Shapes));
            var counts = order.Requirements.ToDictionary(
                r => new V3JarType(ShapeName(document.Shapes, r.Shape), ToV3(r.Liquid)),
                r => r.Count);
            using var world = V3WorldSession.Create(new V3WorldOptions(ShapeCatalog: ToV3Shapes(document.Shapes)));
            var preview = world.PreviewOrder(new V3OrderRequest(
                order.Type == OrderType.A ? V3OrderType.A : V3OrderType.B,
                counts));
            // Demand itself is valid; infeasibility is allowed only as a world-state reason,
            // not as InvalidArgument demand rejection.
            Assert.NotEqual(V3ErrorCode.InvalidArgument, preview.ErrorCode);
        }
    }

    [Fact]
    public void Limit_or_blocked_macro_aborts_cleanly_and_does_not_leak_into_next_attempt()
    {
        var catalog = ShapeCatalog.Default;
        var workbench = new WorkbenchModuleDefinition(
            "wb-v3-limit",
            WorkbenchSlot.Main,
            6,
            6,
            [Wood],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            1);
        using var backend = new V3DomainBackend(new CharacterDomainBackendSpec(catalog, DomainSetup(catalog, Wood)));
        Assert.True(backend.InstallWorkbench(workbench).Accepted);
        Assert.True(backend.AddJar(Wood, LiquidKind.Empty));
        var order = new OrderModuleDefinition(
            "order-v3-limit",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);

        var bounded = backend.ExecuteOrder(order, 1);
        Assert.Contains(bounded.Outcome, new[] { OrderMacroOutcome.LimitReached, OrderMacroOutcome.Blocked });
        Assert.True(bounded.ErrorCode is "LimitReached" or "Blocked");
        Assert.Equal(0, bounded.DeliveredJars);

        // The partial world may have moved jars, but locks/queues from the aborted attempt
        // must be released so the next attempt can still deliver from the current state:
        // re-add a fresh jar when the first one was left mid-flight.
        if (backend.CaptureResource().JarCount == 0)
        {
            Assert.True(backend.AddJar(Wood, LiquidKind.Empty));
        }

        var retried = backend.ExecuteOrder(order, 64);
        Assert.Equal(OrderMacroOutcome.Delivered, retried.Outcome);
        Assert.Equal(1, retried.DeliveredJars);
        Assert.Equal(1, retried.TotalJars);
        Assert.Equal(0, backend.CaptureResource().JarCount);
    }

    private static string LoadBasePack()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.Next.slnx")))
            {
                return File.ReadAllText(Path.Combine(dir.FullName, "content", "base.v2.json"));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate next/content/base.v2.json from " + AppContext.BaseDirectory);
    }
}

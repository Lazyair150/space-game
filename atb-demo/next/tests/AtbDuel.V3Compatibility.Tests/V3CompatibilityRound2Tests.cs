using AtbDuel.Characters;
using AtbDuel.V3Integration;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.V3Compatibility.Tests;

/// <summary>
/// V3C round 2 differential suite: route B (Resource→Main→Secondary→Order) with both
/// workbench slots, all three workbench operations (Fill/Drain/Reshape), infeasible-order
/// parity, and direct-v3 pins for two-stage host transfers and lock/reservation observation.
/// </summary>
public sealed class V3CompatibilityRound2Tests
{
    private static readonly ShapeId Wood = new("wood");
    private static readonly ShapeId Fire = new("fire");

    private static V3ShapeDefinition[] ToV3Shapes(ShapeCatalog catalog)
        => catalog.Shapes
            .Select(s => new V3ShapeDefinition(catalog.OrdinalOf(s.Id), s.Name, s.Symbol, s.Color))
            .ToArray();

    private static string NameOf(ShapeCatalog catalog, ShapeId shape) => catalog.Get(shape).Name;

    private static V3Liquid ToV3(LiquidKind liquid) => liquid switch
    {
        LiquidKind.Empty => V3Liquid.Empty,
        LiquidKind.Yin => V3Liquid.Yin,
        LiquidKind.Yang => V3Liquid.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    private static V3WorkbenchDefinition ToV3Workbench(ShapeCatalog catalog, WorkbenchModuleDefinition definition)
        => new(
            JarCapacity: definition.JarCapacity,
            LiquidCapacity: definition.LiquidCapacity,
            MainShapes: definition.MainShapes.Select(s => NameOf(catalog, s)).ToArray(),
            ExtraShapes: definition.ExtraShapes.Select(s => NameOf(catalog, s)).ToArray(),
            AcceptedLiquids: definition.AcceptedLiquids.Select(ToV3).ToArray(),
            StoredLiquidType: ToV3(definition.StoredLiquidType),
            StoredLiquidCount: definition.StoredLiquidCount);

    private static WorkbenchModuleDefinition Workbench(
        string id,
        WorkbenchSlot slot,
        ShapeId[] mainShapes,
        ShapeId[] extraShapes,
        LiquidKind storedLiquid,
        int storedLiquidCount)
        => new(
            id,
            slot,
            JarCapacity: 6,
            LiquidCapacity: 6,
            MainShapes: mainShapes,
            ExtraShapes: extraShapes,
            AcceptedLiquids: [LiquidKind.Yin, LiquidKind.Yang],
            StoredLiquidType: storedLiquid,
            StoredLiquidCount: storedLiquidCount);

    private static RoleWorldConstructDefinition RoleWorld(ShapeId shape) => new(
        shape,
        LiquidKind.Yin,
        4,
        new ProducerModuleDefinition("prod-v3", 2, ProducerOutputKind.Jar, 1, 2, shape, LiquidKind.Yin),
        new WorkbenchModuleDefinition("wb-v3", WorkbenchSlot.Main, 6, 6, [shape], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0));

    private static CharacterDomainSetup DomainSetup(ShapeCatalog catalog, ShapeId roleShape, int initialLiquidCount = 0)
        => CharacterDomainSetup.ForRole(
            new CharacterDomainId(1),
            new RoleCoreDefinition("role-v3-r2", "V3 R2 role", 10, 2, ["blade"], RoleWorld(roleShape), "V3 R2 role persona"),
            catalog,
            [LiquidKind.Yin, LiquidKind.Yang],
            4,
            4,
            LiquidKind.Yin,
            initialLiquidCount);

    private static V3DomainBackend CreateBackend(ShapeCatalog catalog, ShapeId roleShape, int initialLiquidCount = 0)
        => new(new CharacterDomainBackendSpec(
            catalog,
            DomainSetup(catalog, roleShape, initialLiquidCount)));

    private static V3WorldSession CreateDirectWorld(
        ShapeCatalog catalog,
        V3WorkbenchDefinition? main = null,
        V3WorkbenchDefinition? secondary = null,
        int initialLiquidCount = 0)
        => V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: main,
            SecondaryWorkbench: secondary,
            InitialJars: null,
            InitialResourceLiquidType: V3Liquid.Yin,
            InitialResourceLiquidCount: initialLiquidCount,
            ResourceJarCapacity: 4,
            ResourceLiquidCapacity: 4,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
            ShapeCatalog: ToV3Shapes(catalog)));

    private static V3JarType JarType(ShapeCatalog catalog, ShapeId shape, LiquidKind liquid)
        => new(NameOf(catalog, shape), ToV3(liquid));

    private static int DirectLiquid(V3ZoneSnapshot zone, V3Liquid liquid)
    {
        if (zone.LiquidStocks is not null)
        {
            return zone.LiquidStocks.Where(s => s.Type == liquid).Sum(s => s.Count);
        }

        return zone.StoredLiquidType == liquid ? zone.StoredLiquidCount : 0;
    }

    private static int AdapterLiquid(ResourceView view, LiquidKind liquid)
        => view.LiquidStocks.Where(s => s.Liquid == liquid).Sum(s => s.Count);

    private static void AssertOrderParity(
        ShapeCatalog catalog,
        V3DomainBackend backend,
        V3WorldSession direct,
        OrderModuleDefinition order,
        V3OrderRequest request,
        int maxTicks = 64)
    {
        var before = backend.CaptureResource();
        var adapterPreview = backend.PreviewOrder(order);
        Assert.Equal(before, backend.CaptureResource());

        var directPreview = direct.PreviewOrder(request);
        Assert.Equal(directPreview.Feasible, adapterPreview.Feasible);
        Assert.Equal(directPreview.TotalJars, adapterPreview.TotalJars);
        if (directPreview.Feasible)
        {
            Assert.Equal(directPreview.PlannerCost, adapterPreview.PlannerCost);
        }

        var adapterExecution = backend.ExecuteOrder(order, maxTicks);
        var started = direct.StartOrder(request, out var handle);
        if (!directPreview.Feasible)
        {
            Assert.False(started.Accepted);
            Assert.Equal(OrderMacroOutcome.NotStarted, adapterExecution.Outcome);
            Assert.Equal(before, backend.CaptureResource());
            return;
        }

        Assert.True(started.Accepted, started.Message);
        var run = direct.RunUntilIdle(maxTicks);
        Assert.False(run.Blocked);
        Assert.True(direct.TryGetExecution(handle, out var directExecution));
        Assert.NotNull(directExecution);
        Assert.Equal(V3ExecutionState.Delivered, directExecution!.State);
        Assert.Equal(OrderMacroOutcome.Delivered, adapterExecution.Outcome);
        Assert.Equal(directExecution.DeliveredJars, adapterExecution.DeliveredJars);
        Assert.Equal(directExecution.TotalJars, adapterExecution.TotalJars);
        Assert.Equal(directExecution.EventCount, adapterExecution.EventCount);
        Assert.Equal(directExecution.ActualCost, adapterExecution.ActualCost);

        var directResource = direct.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Resource);
        var adapterResource = backend.CaptureResource();
        Assert.Equal(directResource.Jars.Count, adapterResource.JarCount);
        Assert.Equal(DirectLiquid(directResource, V3Liquid.Yin), AdapterLiquid(adapterResource, LiquidKind.Yin));
        Assert.Equal(DirectLiquid(directResource, V3Liquid.Yang), AdapterLiquid(adapterResource, LiquidKind.Yang));
    }

    [Fact]
    public void Route_b_order_across_main_and_secondary_workbenches_matches_direct_v3_runtime()
    {
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-b-main", WorkbenchSlot.Main, [Wood], [], LiquidKind.Yin, 1);
        var secondary = Workbench("wb-r2-b-secondary", WorkbenchSlot.Secondary, [Wood], [], LiquidKind.Yin, 0);
        var order = new OrderModuleDefinition(
            "order-r2-b",
            OrderType.B,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);

        using var backend = CreateBackend(catalog, Wood);
        Assert.True(backend.InstallWorkbench(main).Accepted);
        Assert.True(backend.InstallWorkbench(secondary).Accepted);
        Assert.True(backend.AddJar(Wood, LiquidKind.Empty));

        using var direct = CreateDirectWorld(catalog, ToV3Workbench(catalog, main), ToV3Workbench(catalog, secondary));
        Assert.True(direct.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Wood, LiquidKind.Empty), out _).Accepted);

        var request = new V3OrderRequest(
            V3OrderType.B,
            new Dictionary<V3JarType, int> { [JarType(catalog, Wood, LiquidKind.Yin)] = 1 });

        AssertOrderParity(catalog, backend, direct, order, request);

        // Route B really requires the Secondary slot: without a Secondary workbench the
        // same demand is infeasible in both the adapter and the direct v3 world.
        using var noSecondaryBackend = CreateBackend(catalog, Wood);
        Assert.True(noSecondaryBackend.InstallWorkbench(main).Accepted);
        Assert.True(noSecondaryBackend.AddJar(Wood, LiquidKind.Empty));
        Assert.False(noSecondaryBackend.PreviewOrder(order).Feasible);
        using var directNoSecondary = CreateDirectWorld(catalog, ToV3Workbench(catalog, main));
        Assert.True(directNoSecondary.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Wood, LiquidKind.Empty), out _).Accepted);
        Assert.False(directNoSecondary.PreviewOrder(request).Feasible);

        var snapshot = direct.CaptureSnapshot();
        Assert.DoesNotContain(snapshot.Zones.SelectMany(z => z.Jars), j => j.IsLocked);
        Assert.DoesNotContain(snapshot.Zones, z =>
            z.ReservedLiquidCount > 0 ||
            (z.LiquidStocks is not null && z.LiquidStocks.Any(s => s.ReservedCount > 0)));
    }

    [Fact]
    public void Reshape_on_main_workbench_matches_direct_v3_runtime()
    {
        // Reshape: an extra-shape empty jar (Fire) becomes the main shape (Wood),
        // consuming one stored Yin liquid. No Wood jar exists, so Reshape is the only path.
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-reshape", WorkbenchSlot.Main, [Wood], [Fire], LiquidKind.Yin, 1);
        var order = new OrderModuleDefinition(
            "order-r2-reshape",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Empty, 1)]);

        using var backend = CreateBackend(catalog, Wood);
        Assert.True(backend.InstallWorkbench(main).Accepted);
        Assert.True(backend.AddJar(Fire, LiquidKind.Empty));

        using var direct = CreateDirectWorld(catalog, ToV3Workbench(catalog, main));
        Assert.True(direct.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Fire, LiquidKind.Empty), out _).Accepted);

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [JarType(catalog, Wood, LiquidKind.Empty)] = 1 });

        AssertOrderParity(catalog, backend, direct, order, request);
    }

    [Fact]
    public void Drain_on_main_workbench_matches_direct_v3_runtime()
    {
        // Drain: a Wood jar holding Yin becomes an empty Wood jar on the workbench,
        // depositing its liquid into the bench stock; the order asks for an empty Wood jar.
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-drain", WorkbenchSlot.Main, [Wood], [], LiquidKind.Yin, 0);
        var order = new OrderModuleDefinition(
            "order-r2-drain",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Empty, 1)]);

        using var backend = CreateBackend(catalog, Wood);
        Assert.True(backend.InstallWorkbench(main).Accepted);
        Assert.True(backend.AddJar(Wood, LiquidKind.Yin));

        using var direct = CreateDirectWorld(catalog, ToV3Workbench(catalog, main));
        Assert.True(direct.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Wood, LiquidKind.Yin), out _).Accepted);

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [JarType(catalog, Wood, LiquidKind.Empty)] = 1 });

        AssertOrderParity(catalog, backend, direct, order, request);
        var mainZone = direct.CaptureSnapshot().Zones.Single(z => z.Zone == V3Zone.Main);
        Assert.Equal(1, DirectLiquid(mainZone, V3Liquid.Yin));
    }

    [Fact]
    public void Infeasible_order_preview_and_start_leave_adapter_and_direct_world_unchanged()
    {
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-infeasible", WorkbenchSlot.Main, [Wood], [], LiquidKind.Yin, 0);
        var order = new OrderModuleDefinition(
            "order-r2-infeasible",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);

        using var backend = CreateBackend(catalog, Wood);
        Assert.True(backend.InstallWorkbench(main).Accepted);
        Assert.True(backend.AddJar(Wood, LiquidKind.Empty));

        using var direct = CreateDirectWorld(catalog, ToV3Workbench(catalog, main));
        Assert.True(direct.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Wood, LiquidKind.Empty), out _).Accepted);
        var directVersionBefore = direct.CaptureSnapshot().Version;

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [JarType(catalog, Wood, LiquidKind.Yin)] = 1 });

        AssertOrderParity(catalog, backend, direct, order, request);
        Assert.Equal(directVersionBefore, direct.CaptureSnapshot().Version);
        Assert.Equal(1, backend.CaptureResource().JarCount);
    }

    [Fact]
    public void Host_transfers_are_two_phase_and_pinned_on_direct_v3()
    {
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-transfer", WorkbenchSlot.Main, [Wood], [], LiquidKind.Yin, 0);
        using var world = CreateDirectWorld(catalog, ToV3Workbench(catalog, main), initialLiquidCount: 2);

        Assert.True(world.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Wood, LiquidKind.Empty), out var jarId).Accepted);

        var jarTransfer = world.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InZone(V3Zone.Main),
            jarId);
        Assert.True(jarTransfer.Accepted, jarTransfer.Message);
        Assert.True(jarTransfer.MovementRegistrationId is > 0);

        var liquidTransfer = world.TransferLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InZone(V3Zone.Main),
            V3Liquid.Yin);
        Assert.True(liquidTransfer.Accepted, liquidTransfer.Message);
        Assert.True(liquidTransfer.MovementRegistrationId is > 0);

        // Registration is not movement: nothing has changed in either zone yet.
        var registered = world.CaptureSnapshot();
        var resourceBefore = registered.Zones.Single(z => z.Zone == V3Zone.Resource);
        var mainBefore = registered.Zones.Single(z => z.Zone == V3Zone.Main);
        Assert.Contains(resourceBefore.Jars, j => j.Id == jarId);
        Assert.DoesNotContain(mainBefore.Jars, j => j.Id == jarId);
        Assert.Equal(2, DirectLiquid(resourceBefore, V3Liquid.Yin));
        Assert.Equal(0, DirectLiquid(mainBefore, V3Liquid.Yin));

        var commits = world.GetCommits();
        Assert.Contains(commits, c => c.MovementRegistrations is { Count: > 0 });

        // Each scheduler tick processes the boundary FIFO head only: with two registrations on the
        // same boundary, the jar moves on the first tick and the liquid on the second.
        world.AdvanceTick();
        var afterFirst = world.CaptureSnapshot();
        var resourceFirst = afterFirst.Zones.Single(z => z.Zone == V3Zone.Resource);
        var mainFirst = afterFirst.Zones.Single(z => z.Zone == V3Zone.Main);
        Assert.DoesNotContain(resourceFirst.Jars, j => j.Id == jarId);
        Assert.Contains(mainFirst.Jars, j => j.Id == jarId);
        Assert.Equal(2, DirectLiquid(resourceFirst, V3Liquid.Yin));
        Assert.Equal(0, DirectLiquid(mainFirst, V3Liquid.Yin));

        world.AdvanceTick();
        var afterSecond = world.CaptureSnapshot();
        var resourceAfter = afterSecond.Zones.Single(z => z.Zone == V3Zone.Resource);
        var mainAfter = afterSecond.Zones.Single(z => z.Zone == V3Zone.Main);
        Assert.True(DirectLiquid(resourceAfter, V3Liquid.Yin) < 2);
        Assert.True(DirectLiquid(mainAfter, V3Liquid.Yin) > 0);
        Assert.Equal(
            2,
            DirectLiquid(resourceAfter, V3Liquid.Yin) + DirectLiquid(mainAfter, V3Liquid.Yin));
    }

    [Fact]
    public void Preview_is_read_only_and_in_flight_locks_or_reservations_clear_at_delivery()
    {
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-lock", WorkbenchSlot.Main, [Wood], [], LiquidKind.Yin, 1);
        using var world = CreateDirectWorld(catalog, ToV3Workbench(catalog, main), initialLiquidCount: 1);
        Assert.True(world.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), JarType(catalog, Wood, LiquidKind.Empty), out _).Accepted);

        var request = new V3OrderRequest(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [JarType(catalog, Wood, LiquidKind.Yin)] = 1 });

        var versionBefore = world.CaptureSnapshot().Version;
        var preview = world.PreviewOrder(request);
        Assert.True(preview.Feasible, preview.ErrorCode.ToString());
        var afterPreview = world.CaptureSnapshot();
        Assert.Equal(versionBefore, afterPreview.Version);
        Assert.False(HasLocksOrReservations(afterPreview));

        var started = world.StartOrder(request, out var handle);
        Assert.True(started.Accepted, started.Message);

        var sawLockOrReservation = false;
        for (var i = 0; i < 16; i++)
        {
            var snapshot = world.CaptureSnapshot();
            if (HasLocksOrReservations(snapshot))
            {
                sawLockOrReservation = true;
            }

            Assert.True(world.TryGetExecution(handle, out var execution));
            if (execution is null || IsTerminal(execution.State))
            {
                break;
            }

            world.AdvanceTick();
        }

        Assert.True(sawLockOrReservation, "An in-flight order must expose locked jars and/or reserved liquid before completion.");
        Assert.True(world.TryGetExecution(handle, out var finalExecution));
        Assert.Equal(V3ExecutionState.Delivered, finalExecution!.State);
        var final = world.CaptureSnapshot();
        Assert.False(HasLocksOrReservations(final));
    }

    [Fact]
    public void V3_session_rejects_access_from_another_thread()
    {
        // v3 docs 06: the session creation thread is the only read/write thread. The host
        // (and any future network host) must serialize session access onto one owner thread.
        // Dispose is also owner-thread bound, so the owner thread disposes after the check.
        var catalog = ShapeCatalog.Default;
        var main = Workbench("wb-r2-thread", WorkbenchSlot.Main, [Wood], [], LiquidKind.Yin, 0);
        V3WorldSession? world = null;
        using var created = new ManualResetEventSlim(false);
        using var checkedDone = new ManualResetEventSlim(false);
        var owner = new Thread(() =>
        {
            world = CreateDirectWorld(catalog, ToV3Workbench(catalog, main));
            created.Set();
            checkedDone.Wait();
            world.Dispose();
        });
        owner.Start();
        try
        {
            Assert.True(created.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            var exception = Record.Exception(() => world!.CaptureSnapshot());
            var failure = Assert.IsType<InvalidOperationException>(exception);
            Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        }
        finally
        {
            checkedDone.Set();
            owner.Join(TimeSpan.FromSeconds(5));
        }
    }

    private static bool HasLocksOrReservations(V3WorldSnapshot snapshot)
        => snapshot.Zones.Any(z =>
            z.Jars.Any(j => j.IsLocked) ||
            z.ReservedLiquidCount > 0 ||
            (z.LiquidStocks is not null && z.LiquidStocks.Any(s => s.ReservedCount > 0)));

    private static bool IsTerminal(V3ExecutionState state)
        => state is V3ExecutionState.Delivered or V3ExecutionState.Failed or V3ExecutionState.Aborted or V3ExecutionState.Faulted;
}

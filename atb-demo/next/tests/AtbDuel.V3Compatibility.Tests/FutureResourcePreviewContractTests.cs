using System.Reflection;
using AtbDuel.Characters;
using AtbDuel.V3Integration;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.V3Compatibility.Tests;

/// <summary>
/// V-line contract tests (ADR「v3 世界归属与订单执行语义」§决策三 / 文档 11 §6, 14 §3).
/// These tests assert that the adapter forwards the future resource deltas that v3 already
/// computes in <see cref="V3OrderPreview"/> into the backend-neutral <see cref="OrderPreviewView"/>.
///
/// RED-BY-DESIGN: the forwarding fields do not exist in <see cref="OrderPreviewView"/> yet.
/// Reflection is used so the suite COMPILES while the assertions FAIL, i.e. genuine red tests.
/// Implementation adds the neutral fields; these tests then turn green.
/// </summary>
public sealed class FutureResourcePreviewContractTests
{
    private static RoleWorldConstructDefinition RoleWorld(ShapeId shape) => new(
        shape,
        LiquidKind.Yin,
        4,
        new ProducerModuleDefinition("prod-v3", 2, ProducerOutputKind.Jar, 1, 2, shape, LiquidKind.Yin),
        new WorkbenchModuleDefinition("wb-v3", WorkbenchSlot.Main, 6, 6, [shape], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0));

    private static readonly ShapeId Wood = new("wood");

    private static ShapeCatalog Catalog() => ShapeCatalog.Default;

    private static V3ShapeDefinition[] ToV3Shapes(ShapeCatalog catalog)
        => catalog.Shapes
            .Select(s => new V3ShapeDefinition(catalog.OrdinalOf(s.Id), s.Name, s.Symbol, s.Color))
            .ToArray();

    private static CharacterDomainSetup Setup()
        => CharacterDomainSetup.ForRole(
            new CharacterDomainId(1),
            new RoleCoreDefinition("role-future", "V3 role", 10, 2, ["blade"], RoleWorld(Wood), "V3 role persona"),
            Catalog(),
            [LiquidKind.Yin, LiquidKind.Yang],
            4,
            4,
            LiquidKind.Yin,
            1);

    private static WorkbenchModuleDefinition Workbench()
        => new(
            "wb-future",
            WorkbenchSlot.Main,
            6,
            6,
            [Wood],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            0);

    private static string ShapeName(ShapeCatalog catalog, ShapeId shape) => catalog.Get(shape).Name;

    private static V3WorkbenchDefinition DirectWorkbench(ShapeCatalog catalog)
        => new(
            JarCapacity: 6,
            LiquidCapacity: 6,
            MainShapes: [ShapeName(catalog, Wood)],
            ExtraShapes: [],
            AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
            StoredLiquidType: V3Liquid.Yin,
            StoredLiquidCount: 0);

    private static OrderModuleDefinition Order()
        => new(
            "order-future",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);

    private static V3OrderRequest DirectRequest(ShapeCatalog catalog)
        => new(
            V3OrderType.A,
            new Dictionary<V3JarType, int> { [new V3JarType(ShapeName(catalog, Wood), V3Liquid.Yin)] = 1 });

    /// <summary>Read a declared instance property by name; null means the contract field is missing (red).</summary>
    private static object? ReadField(object instance, string name)
        => instance.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(instance);

    [Fact]
    public void T1_adapter_forwards_future_liquid_deltas_from_v3_preview()
    {
        var catalog = Catalog();
        using var backend = new V3DomainBackend(new CharacterDomainBackendSpec(catalog, Setup()));
        Assert.True(backend.InstallWorkbench(Workbench()).Accepted);
        Assert.True(backend.AddJar(Wood, LiquidKind.Yin));

        using var direct = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: DirectWorkbench(catalog),
            SecondaryWorkbench: null,
            InitialJars: null,
            InitialResourceLiquidType: V3Liquid.Yin,
            InitialResourceLiquidCount: 1,
            ResourceJarCapacity: 4,
            ResourceLiquidCapacity: 4,
            ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
            ShapeCatalog: ToV3Shapes(catalog)));
        var directAdded = direct.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType(ShapeName(catalog, Wood), V3Liquid.Yin),
            out _);
        Assert.True(directAdded.Accepted, directAdded.Message);

        var adapterPreview = backend.PreviewOrder(Order());
        var directPreview = direct.PreviewOrder(DirectRequest(catalog));
        Assert.True(directPreview.Feasible, "test setup must produce a feasible order");

        // Contract: the three future liquid deltas are plan-derived, so an equivalent direct
        // world must produce identical values — the adapter forwards them without loss.
        Assert.Equal(directPreview.LiquidConsumed, ReadField(adapterPreview, "LiquidConsumed"));
        Assert.Equal(directPreview.LiquidRecovered, ReadField(adapterPreview, "LiquidRecovered"));
        Assert.Equal(directPreview.LiquidTransferred, ReadField(adapterPreview, "LiquidTransferred"));

        // SessionRevision is a SESSION-LOCAL commit counter (v3 increments it per commit), so two
        // independently built worlds do not share it. Verify forwarding instead by checking that a
        // real revision value is forwarded and that preview is pure/read-only: re-previewing the
        // same adapter must not advance it.
        var revision = ReadField(adapterPreview, "SessionRevision");
        Assert.IsType<long>(revision);
        Assert.True((long)revision! > 0, "a real v3 session revision must be forwarded");
        var adapterPreviewAgain = backend.PreviewOrder(Order());
        Assert.Equal(revision, ReadField(adapterPreviewAgain, "SessionRevision"));
    }

    [Fact]
    public void T1b_forwarded_fields_are_backend_neutral_no_v3_types_leak()
    {
        var viewType = typeof(OrderPreviewView);
        var leaked = viewType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType.FullName?.StartsWith("AtbDuel.ResourceWorld", StringComparison.Ordinal) == true)
            .Select(p => p.Name)
            .ToArray();
        Assert.Empty(leaked);

        // The forward fields must exist on the neutral view (reflective presence check).
        foreach (var name in new[] { "LiquidConsumed", "LiquidRecovered", "LiquidTransferred", "SessionRevision" })
        {
            Assert.NotNull(viewType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance));
        }
    }
}

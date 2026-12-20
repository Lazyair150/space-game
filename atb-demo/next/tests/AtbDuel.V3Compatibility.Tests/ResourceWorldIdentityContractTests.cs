using AtbDuel.Characters;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.V3Compatibility.Tests;

/// <summary>
/// Identity / replay contract for the embedded resource world: the ATB adapter injects
/// identities derived from the character domain, so rebuilding a branch from the same history
/// reproduces identical world, workbench and jar identities (not only readouts/counts).
/// </summary>
public sealed class ResourceWorldIdentityContractTests
{
    private static readonly ShapeId Wood = new("wood");
    private static readonly ShapeId Fire = new("fire");

    private static CharacterDomainBackendSpec Spec(int domainId, string roleId = "role-identity")
    {
        var world = new RoleWorldConstructDefinition(
            Wood,
            LiquidKind.Yin,
            4,
            new ProducerModuleDefinition("prod.identity", 2, ProducerOutputKind.Jar, 1, 2, Wood, LiquidKind.Yin),
            new WorkbenchModuleDefinition("wb.identity", WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0),
            new OrderModuleDefinition("order.identity", OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 1)]));
        var role = new RoleCoreDefinition(roleId, "Identity role", 10, 2, ["blade"], world, "Identity persona");
        var setup = CharacterDomainSetup.ForRole(new CharacterDomainId(domainId), role, ShapeCatalog.Default);
        return new CharacterDomainBackendSpec(ShapeCatalog.Default, setup);
    }

    private static WorkbenchModuleDefinition Workbench()
        => new("wb.identity", WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0);

    private static V3WorldSnapshot RunScript(CharacterDomainBackendSpec spec)
    {
        using var backend = new V3DomainBackend(spec);
        Assert.True(backend.AddJar(Wood, LiquidKind.Yin));
        Assert.True(backend.AddJar(Wood, LiquidKind.Yin));
        Assert.True(backend.AddJar(Fire, LiquidKind.Yang));
        Assert.True(backend.AddLiquid(LiquidKind.Yin, 3));
        var installed = backend.InstallWorkbench(Workbench());
        Assert.True(installed.Accepted);
        Assert.NotNull(installed.Handle);
        return backend.CaptureWorldSnapshot();
    }

    [Fact]
    public void Rebuilt_backend_with_the_same_domain_reproduces_world_workbench_and_jar_identities()
    {
        var first = RunScript(Spec(1));
        var second = RunScript(Spec(1));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(Assert.Single(first.Workbenches).Id, Assert.Single(second.Workbenches).Id);
        var firstResource = first.Zones.Single(z => z.Zone == V3Zone.Resource);
        var secondResource = second.Zones.Single(z => z.Zone == V3Zone.Resource);
        Assert.Equal(3, firstResource.Jars.Count);
        Assert.Equal(firstResource.Jars.Select(jar => jar.Id), secondResource.Jars.Select(jar => jar.Id));
        Assert.All(firstResource.Jars, jar => Assert.NotEqual(Guid.Empty, jar.Id.Value));
        Assert.Equal(3, firstResource.StoredLiquidCount);
    }

    [Fact]
    public void Different_character_domains_derive_distinct_world_workbench_and_jar_identities()
    {
        var first = RunScript(Spec(1));
        var second = RunScript(Spec(2));

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(Assert.Single(first.Workbenches).Id, Assert.Single(second.Workbenches).Id);
        var firstJars = first.Zones.Single(z => z.Zone == V3Zone.Resource).Jars.Select(jar => jar.Id.Value).ToArray();
        var secondJars = second.Zones.Single(z => z.Zone == V3Zone.Resource).Jars.Select(jar => jar.Id.Value).ToArray();
        Assert.Empty(firstJars.Intersect(secondJars));
    }
}

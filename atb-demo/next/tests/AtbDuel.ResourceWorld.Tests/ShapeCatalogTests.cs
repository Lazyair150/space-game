using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ShapeCatalogTests
{
    [Fact]
    public void CustomShapeCatalogMapsNamesToStableCoreIdsAndBack()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog:
            [
                new V3ShapeDefinition(41, "六边形", "⬡", "#f97316"),
                new V3ShapeDefinition(72, "星形", "✦", "#22c55e"),
            ],
            InitialJars:
            [
                new V3InitialJar(V3Zone.Resource, new V3JarType("六边形", V3Liquid.Empty)),
                new V3InitialJar(V3Zone.Resource, new V3JarType("星形", V3Liquid.Yin)),
            ]));

        var snapshot = session.CaptureSnapshot();
        var resource = Assert.Single(snapshot.Zones, zone => zone.Zone == V3Zone.Resource);

        Assert.Equal(new[] { 41, 72 }, snapshot.ShapeCatalog!.Select(shape => shape.Id));
        Assert.Equal(new[] { "六边形", "星形" }, resource.Jars.Select(jar => jar.Type.Shape));
        Assert.Equal(V3Liquid.Yin, resource.Jars.Single(jar => jar.Type.Shape == "星形").Type.Liquid);
    }

    [Fact]
    public void WorkbenchDefinitionsResolveCustomShapeNamesThroughCatalog()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog: [new V3ShapeDefinition(99, "菱形", "◇")],
            MainWorkbench: new V3WorkbenchDefinition(
                4, 4, ["菱形"], [], [V3Liquid.Yin], V3Liquid.Yin, 1)));

        var workbench = Assert.Single(session.CaptureSnapshot().Workbenches);
        Assert.Equal(new[] { "菱形" }, workbench.MainShapes);
    }

    [Fact]
    public void UnknownShapeNamesAreRejectedInsteadOfSilentlyCreatingIds()
    {
        using var session = V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog: [new V3ShapeDefinition(5, "五边形", "⬟")]));

        var result = session.AddJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            new V3JarType("圆", V3Liquid.Empty),
            out _);

        Assert.False(result.Accepted);
        Assert.Equal(V3ErrorCode.InvalidArgument, result.ErrorCode);
    }

    [Fact]
    public void ShapeCatalogRejectsDuplicateIdsAndNames()
    {
        Assert.Throws<ArgumentException>(() => V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog:
            [
                new V3ShapeDefinition(1, "甲", "○"),
                new V3ShapeDefinition(1, "乙", "□"),
            ])));

        Assert.Throws<ArgumentException>(() => V3WorldSession.Create(new V3WorldOptions(
            ShapeCatalog:
            [
                new V3ShapeDefinition(1, "重复", "○"),
                new V3ShapeDefinition(2, "重复", "□"),
            ])));
    }

    [Fact]
    public void DefaultShapeCatalogPreservesBuiltInNamesAndIds()
    {
        using var session = V3WorldSession.Create();
        var catalog = session.CaptureSnapshot().ShapeCatalog!;

        Assert.Equal(new[] { (1, "圆"), (2, "方"), (3, "长"), (4, "三角") },
            catalog.Select(shape => (shape.Id, shape.Name)));
    }
}

using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ResourceTransferRuntimeTests
{
    private static V3WorkbenchDefinition Workbench(
        int jarCapacity, int liquidCapacity, string[] mains, string[] extras,
        V3Liquid stored, int storedCount) => new(
        jarCapacity, liquidCapacity, mains, extras, [V3Liquid.Yin, V3Liquid.Yang],
        stored, storedCount);

    [Fact]
    public void Different_liquid_branch_reshapes_main_jars_into_y_resource_shape_and_preserves_fifo()
    {
        var ids = Enumerable.Range(0, 9).Select(_ => Guid.NewGuid()).ToArray();
        static V3JarType T(string shape, V3Liquid liquid) => new(shape, liquid);
        using var x = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(5, 6, ["圆"], ["长"], V3Liquid.Yang, 1),
            InitialJars:
            [
                new(V3Zone.Main, T("圆", V3Liquid.Empty), ids[0]), // A: main, empty -> 方 empty
                new(V3Zone.Main, T("圆", V3Liquid.Yang), ids[1]),  // B: own liquid pays reshape
                new(V3Zone.Main, T("圆", V3Liquid.Yin), ids[2]),   // C: wrong liquid, untouched
                new(V3Zone.Main, T("长", V3Liquid.Yang), ids[3]),  // E: extra shape, not an X main source
                new(V3Zone.Resource, T("圆", V3Liquid.Empty), ids[4]), // D: incoming last, costs stored liquid
            ],
            InitialResourceLiquidType: V3Liquid.Yang,
            InitialResourceLiquidCount: 3,
            ResourceJarCapacity: 4,
            ResourceLiquidCapacity: 4));
        using var y = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(4, 6, ["圆", "方"], [], V3Liquid.Yin, 0),
            InitialJars:
            [
                new(V3Zone.Main, T("方", V3Liquid.Yin), ids[5]),     // Y0 older than incoming
                new(V3Zone.Resource, T("长", V3Liquid.Yin), ids[6]), // Z already in Y resource
            ],
            ResourceJarCapacity: 3,
            ResourceLiquidCapacity: 4));

        var plan = V3ResourceTransferEngine.TryPrepare(x, y, "方");
        Assert.NotNull(plan);
        Assert.Equal(1, plan!.ResourceToMain);
        Assert.Equal(0, plan.Filled);
        Assert.Equal(3, plan.Reshaped);
        Assert.Equal(3, plan.ToTargetMain);
        Assert.Equal(2, plan.ToTargetResource);

        Assert.True(x.ApplyResourceTransferSourcePlan(plan.Source));
        Assert.True(y.ApplyResourceTransferTargetPlan(plan.Target));

        var xs = x.CaptureSnapshot();
        var ys = y.CaptureSnapshot();
        var xr = xs.Zones.Single(z => z.Zone == V3Zone.Resource);
        var xm = xs.Zones.Single(z => z.Zone == V3Zone.Main);
        var ym = ys.Zones.Single(z => z.Zone == V3Zone.Main);
        var yr = ys.Zones.Single(z => z.Zone == V3Zone.Resource);

        Assert.Empty(xr.Jars);
        Assert.Equal(0, xr.StoredLiquidCount);
        Assert.Equal([ids[3], ids[4]], xm.Jars.Select(j => j.Id.Value));
        Assert.Equal([T("长", V3Liquid.Yang), T("方", V3Liquid.Empty)], xm.Jars.Select(j => j.Type));
        var xw = xs.Workbenches.Single();
        Assert.Equal(2, xw.StoredLiquidCount);
        Assert.Equal(V3Liquid.Yang, xw.StoredLiquidType);

        Assert.Equal([ids[6], ids[5], ids[0]], yr.Jars.Select(j => j.Id.Value));
        Assert.Equal([ids[1], ids[2]], ym.Jars.Select(j => j.Id.Value));
        Assert.Equal(
            [T("方", V3Liquid.Empty), T("圆", V3Liquid.Yin)],
            ym.Jars.Select(j => j.Type));
    }

    [Fact]
    public void Same_liquid_branch_fills_all_main_shapes_from_incoming_liquid_then_moves_y_existing_jar_first()
    {
        var ids = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();
        static V3JarType T(string shape, V3Liquid liquid) => new(shape, liquid);
        using var x = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(4, 5, ["圆", "方"], ["长"], V3Liquid.Yang, 0),
            InitialJars:
            [
                new(V3Zone.Main, T("圆", V3Liquid.Empty), ids[0]),
                new(V3Zone.Main, T("方", V3Liquid.Yang), ids[1]),
                new(V3Zone.Resource, T("圆", V3Liquid.Empty), ids[2]),
            ],
            InitialResourceLiquidType: V3Liquid.Yang,
            InitialResourceLiquidCount: 2,
            ResourceJarCapacity: 3,
            ResourceLiquidCapacity: 3));
        using var y = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(3, 5, ["圆"], [], V3Liquid.Yang, 0),
            InitialJars: [new(V3Zone.Main, T("圆", V3Liquid.Empty), ids[3])],
            ResourceJarCapacity: 2,
            ResourceLiquidCapacity: 2));

        var plan = V3ResourceTransferEngine.TryPrepare(x, y, "方");
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Filled); // existing 圆 + incoming 圆; the main-shape 方 jar already has Yang
        Assert.Equal(0, plan.Reshaped);
        Assert.True(x.ApplyResourceTransferSourcePlan(plan.Source));
        Assert.True(y.ApplyResourceTransferTargetPlan(plan.Target));

        var xs = x.CaptureSnapshot();
        var ys = y.CaptureSnapshot();
        var xr = xs.Zones.Single(z => z.Zone == V3Zone.Resource);
        var xm = xs.Zones.Single(z => z.Zone == V3Zone.Main);
        var yr = ys.Zones.Single(z => z.Zone == V3Zone.Resource);
        var ym = ys.Zones.Single(z => z.Zone == V3Zone.Main);
        Assert.Empty(xr.Jars);
        Assert.Equal([T("圆", V3Liquid.Yang)], xm.Jars.Select(j => j.Type));
        Assert.Equal(0, xs.Workbenches.Single().StoredLiquidCount); // inbound 2, both consumed by Fill
        Assert.Equal([ids[3], ids[0]], yr.Jars.Select(j => j.Id.Value));
        Assert.Equal([ids[1]], ym.Jars.Select(j => j.Id.Value)); // overflow remains in Y.Main
        Assert.Equal(0, xr.StoredLiquidCount);
    }

    [Fact]
    public void Without_both_main_workbenches_there_is_no_transfer_plan()
    {
        using var x = V3WorldSession.Create();
        using var y = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(2, 2, ["圆"], [], V3Liquid.Yin, 0)));
        Assert.Null(V3ResourceTransferEngine.TryPrepare(x, y, "圆"));
    }

    [Fact]
    public void Same_liquid_fill_only_uses_main_shape_empty_jars_within_stored_supply()
    {
        var ids = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();
        static V3JarType T(string shape, V3Liquid liquid) => new(shape, liquid);
        using var x = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(5, 4, ["圆", "方"], ["长"], V3Liquid.Yang, 2),
            InitialJars:
            [
                new(V3Zone.Main, T("长", V3Liquid.Empty), ids[0]),
                new(V3Zone.Main, T("圆", V3Liquid.Yin), ids[1]),
                new(V3Zone.Main, T("方", V3Liquid.Empty), ids[2]),
                new(V3Zone.Main, T("圆", V3Liquid.Empty), ids[3]),
                new(V3Zone.Main, T("方", V3Liquid.Yang), ids[4]),
            ],
            InitialResourceLiquidType: V3Liquid.Yang,
            InitialResourceLiquidCount: 2,
            ResourceJarCapacity: 1,
            ResourceLiquidCapacity: 2));
        using var y = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(1, 3, ["圆"], [], V3Liquid.Yang, 0),
            InitialJars:
            [
                new(V3Zone.Main, T("圆", V3Liquid.Yang), ids[5]),
                new(V3Zone.Resource, T("长", V3Liquid.Yang), ids[6]),
            ],
            ResourceJarCapacity: 1,
            ResourceLiquidCapacity: 1));

        var plan = V3ResourceTransferEngine.TryPrepare(x, y, "圆");
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Filled);
        Assert.Equal(0, plan.Reshaped);
        Assert.Equal(0, plan.ToTargetMain);
        Assert.True(x.ApplyResourceTransferSourcePlan(plan.Source));

        var xs = x.CaptureSnapshot();
        var main = xs.Zones.Single(z => z.Zone == V3Zone.Main);
        Assert.Equal(
            [
                T("长", V3Liquid.Empty),
                T("圆", V3Liquid.Yin),
                T("方", V3Liquid.Yang),
                T("圆", V3Liquid.Yang),
                T("方", V3Liquid.Yang),
            ],
            main.Jars.Select(j => j.Type));
        Assert.Equal(2, xs.Workbenches.Single().StoredLiquidCount);
    }

    [Fact]
    public void Different_liquid_without_y_resource_shape_in_y_mains_keeps_jar_shapes_and_moves_them_as_is()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        static V3JarType T(string shape, V3Liquid liquid) => new(shape, liquid);
        using var x = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(3, 3, ["圆"], ["长"], V3Liquid.Yang, 1),
            InitialJars:
            [
                new(V3Zone.Main, T("圆", V3Liquid.Empty), ids[0]),
                new(V3Zone.Resource, T("圆", V3Liquid.Empty), ids[1]),
            ],
            ResourceJarCapacity: 1,
            ResourceLiquidCapacity: 1));
        using var y = V3WorldSession.Create(new V3WorldOptions(
            MainWorkbench: Workbench(1, 2, ["圆"], [], V3Liquid.Yin, 0),
            ResourceJarCapacity: 1,
            ResourceLiquidCapacity: 1));

        var plan = V3ResourceTransferEngine.TryPrepare(x, y, "方");
        Assert.NotNull(plan);
        Assert.Equal(0, plan!.Reshaped);
        Assert.Equal(1, plan.ToTargetMain);
        Assert.Equal(1, plan.ToTargetResource);
        Assert.True(x.ApplyResourceTransferSourcePlan(plan.Source));
        Assert.True(y.ApplyResourceTransferTargetPlan(plan.Target));

        var xs = x.CaptureSnapshot();
        var ys = y.CaptureSnapshot();
        var xMain = xs.Zones.Single(z => z.Zone == V3Zone.Main);
        var yResource = ys.Zones.Single(z => z.Zone == V3Zone.Resource);
        Assert.Equal(1, xs.Workbenches.Single().StoredLiquidCount);
        Assert.Equal([T("圆", V3Liquid.Empty)], xMain.Jars.Select(j => j.Type));
        Assert.Equal(ids[1], xMain.Jars.Single().Id.Value);
        Assert.Equal([T("圆", V3Liquid.Empty)], yResource.Jars.Select(j => j.Type));
        Assert.Equal(ids[0], yResource.Jars.Single().Id.Value);
    }
}

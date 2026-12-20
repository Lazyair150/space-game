using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class WorkbenchOperationTests
{
    [Fact]
    public void FillMainEmptyJarConsumesStoredLiquid()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);

        Assert.True(workbench.TryApply(jar, WorkbenchOperation.Fill(), out var error), error);

        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Yang), jar.Type);
        Assert.Equal(1, workbench.StoredLiquidCount);
    }

    [Fact]
    public void FillRejectsExtraShape()
    {
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("三角");
        workbench.AddJar(jar);

        Assert.DoesNotContain(WorkbenchOperation.Fill(), workbench.EnabledOps(jar));
        Assert.False(workbench.TryApply(jar, WorkbenchOperation.Fill(), out _));
    }

    [Fact]
    public void FillRejectsEmptyStore()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 0);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);

        Assert.False(workbench.TryApply(jar, WorkbenchOperation.Fill(), out _));
    }

    [Fact]
    public void DrainAnySameLiquidFullJar()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("三角", LiquidMark.Yang);
        workbench.AddJar(jar);

        Assert.True(workbench.TryApply(jar, WorkbenchOperation.Drain(), out var error), error);

        Assert.Equal(new JarType(TestData.Shape("三角"), LiquidMark.Empty), jar.Type);
        Assert.Equal(3, workbench.StoredLiquidCount);
    }

    [Fact]
    public void DrainRejectsForeignLiquid()
    {
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("三角", LiquidMark.Yin);
        workbench.AddJar(jar);

        Assert.DoesNotContain(WorkbenchOperation.Drain(), workbench.EnabledOps(jar));
        Assert.False(workbench.TryApply(jar, WorkbenchOperation.Drain(), out _));
    }

    [Fact]
    public void ReshapeMainEmptyToExtraCostsStoredLiquid()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);

        var operation = WorkbenchOperation.Reshape(TestData.Shape("三角"));
        Assert.True(workbench.TryApply(jar, operation, out var error), error);

        Assert.Equal(new JarType(TestData.Shape("三角"), LiquidMark.Empty), jar.Type);
        Assert.Equal(1, workbench.StoredLiquidCount);
    }

    [Fact]
    public void ReshapeMainFullToOtherMainCostsOwnLiquid()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("圆", LiquidMark.Yang);
        workbench.AddJar(jar);

        var operation = WorkbenchOperation.Reshape(TestData.Shape("方"));
        Assert.True(workbench.TryApply(jar, operation, out var error), error);

        Assert.Equal(new JarType(TestData.Shape("方"), LiquidMark.Empty), jar.Type);
        Assert.Equal(2, workbench.StoredLiquidCount);
    }

    [Fact]
    public void ReshapeNonMainEmptyToMainCostsStoredLiquid()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("三角");
        workbench.AddJar(jar);

        var operation = WorkbenchOperation.Reshape(TestData.Shape("圆"));
        Assert.True(workbench.TryApply(jar, operation, out var error), error);

        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Empty), jar.Type);
        Assert.Equal(1, workbench.StoredLiquidCount);
    }

    [Fact]
    public void ReshapeNonMainFullToMainCostsOwnLiquid()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("三角", LiquidMark.Yang);
        workbench.AddJar(jar);

        var operation = WorkbenchOperation.Reshape(TestData.Shape("圆"));
        Assert.True(workbench.TryApply(jar, operation, out var error), error);

        Assert.Equal(new JarType(TestData.Shape("圆"), LiquidMark.Empty), jar.Type);
        Assert.Equal(2, workbench.StoredLiquidCount);
    }

    [Fact]
    public void ReshapeRejectsForeignLiquidFullJar()
    {
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("三角", LiquidMark.Yin);
        workbench.AddJar(jar);

        var operation = WorkbenchOperation.Reshape(TestData.Shape("圆"));
        Assert.DoesNotContain(operation, workbench.EnabledOps(jar));
        Assert.False(workbench.TryApply(jar, operation, out _));
    }

    [Fact]
    public void ReshapeRejectsTargetNotAllowed()
    {
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);

        var operation = WorkbenchOperation.Reshape(TestData.Shape("长"));
        Assert.False(workbench.TryApply(jar, operation, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void OpsDoNotReorderJars()
    {
        var workbench = TestData.MainWorkbench();
        var first = TestData.Jar("圆");
        var second = TestData.Jar("方", LiquidMark.Yang);
        var third = TestData.Jar("三角");
        workbench.AddJar(first);
        workbench.AddJar(second);
        workbench.AddJar(third);

        Assert.True(workbench.TryApply(second, WorkbenchOperation.Drain(), out var error), error);

        Assert.Equal(new[] { first, second, third }, workbench.Jars);
    }

    [Fact]
    public void WorkbenchAllowsSequentialOpsBecauseOneOpIsExecutionRule()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);

        Assert.True(workbench.TryApply(jar, WorkbenchOperation.Fill(), out var error), error);
        Assert.True(workbench.TryApply(jar, WorkbenchOperation.Drain(), out error), error);
        Assert.True(workbench.TryApply(jar, WorkbenchOperation.Reshape(TestData.Shape("三角")), out error), error);

        Assert.Equal(new JarType(TestData.Shape("三角"), LiquidMark.Empty), jar.Type);
    }

    [Fact]
    public void EnabledOpsOrderIsDeterministic()
    {
        var workbench = TestData.MainWorkbench();
        var jar = TestData.Jar("圆");
        workbench.AddJar(jar);

        var expected = new[]
        {
            WorkbenchOperation.Fill(),
            WorkbenchOperation.Reshape(TestData.Shape("三角")),
            WorkbenchOperation.Reshape(TestData.Shape("方")),
        };

        Assert.Equal(expected, workbench.EnabledOps(jar));
    }

    [Fact]
    public void TryAddLiquidKeepsDeclaredTypeWhenEmpty()
    {
        var workbench = new Workbench(
            7,
            7,
            new[] { TestData.Shape("圆") },
            Array.Empty<ShapeId>(),
            new[] { LiquidMark.Yang, LiquidMark.Yin },
            LiquidMark.Yang,
            0);

        Assert.False(workbench.TryAddLiquid(LiquidMark.Yin, 1));
        Assert.True(workbench.TryAddLiquid(LiquidMark.Yang, 1));
        Assert.Equal(LiquidMark.Yang, workbench.StoredLiquidType);
        Assert.Equal(1, workbench.StoredLiquidCount);
    }
}

using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// 控制台与宿主状态接口的 P0 回归契约（2026-12-15）：
/// 提交分页取最新窗口、配置导出不臆造初始库存、诊断按需刷新、旧世界句柄按快照对账。
/// 控制台是纯静态脚本，这里以源码契约锁定行为入口，浏览器端行为另由实测验证。
/// </summary>
public sealed class WebConsoleContractTests
{
    private static string AppJs()
    {
        var candidate = RepoPath("src", "JarSystem.V3.Web", "wwwroot", "app.js");
        return File.ReadAllText(candidate).Replace("\r\n", "\n");
    }

    private static string IndexHtml() =>
        File.ReadAllText(RepoPath("src", "JarSystem.V3.Web", "wwwroot", "index.html")).Replace("\r\n", "\n");

    private static string RepoPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("未能定位 Web 控制台静态资源。");
    }

    [Fact]
    public void CommitListRequestsTheLatestWindowInsteadOfTheOldestPage()
    {
        var script = AppJs();

        Assert.Contains("maxCount=1", script);
        Assert.Contains("lastCommitId - 64", script);
        Assert.DoesNotContain("api(\"/api/commits?afterCommitId=0&maxCount=64\")", script);
    }

    [Fact]
    public void WorldConfigExportUsesHostPublishedOptionsInsteadOfCurrentStock()
    {
        var script = AppJs();

        Assert.Contains("syncSetupStateFromWorld(state.world, current.worldOptions);", script);
        Assert.Contains("state.worldOptions = options || null;", script);
        Assert.Contains("if(!state.worldOptions)throw new Error(\"World 启动配置尚未读取，无法导出配置文件。\");", script);
        Assert.Contains("initialResourceLiquidType:options.initialResourceLiquidType||\"Empty\"", script);
        Assert.DoesNotContain("initialResourceLiquidType:state.worldOptions?.initialResourceLiquidType||resource.storedLiquidType", script);
        Assert.DoesNotContain("initialResourceLiquidCount:state.worldOptions?.initialResourceLiquidCount??resource.storedLiquidCount", script);
    }

    [Fact]
    public void DiagnosticsRefreshOnApiViewExplicitRefreshAndObservedProgress()
    {
        var script = AppJs();

        Assert.Contains("if (name === \"api\") loadDiagnostics();", script);
        Assert.Contains("if (advanced || faultStopped) await loadDiagnostics();", script);
        Assert.Contains("await loadWorld();\n    await loadDiagnostics();\n    toast(\"World、Supply 与来源账本已同步\");", script);
    }

    [Fact]
    public void OrderHandlesAreReconciledAgainstTheCurrentWorldSnapshot()
    {
        var script = AppJs();

        Assert.Contains("function reconcileOrderHandles(world)", script);
        Assert.Contains("reconcileOrderHandles(state.world)", script);
        Assert.Contains("reconcileOrderHandles(world)", script);
    }

    [Fact]
    public void OrderZoneUnboundedCapacityAndSealedStateUsePlainLanguage()
    {
        var script = AppJs();

        Assert.Contains("const UNBOUNDED_CAPACITY = 2147483647;", script);
        Assert.Contains("const capacityLabel =", script);
        Assert.Contains("capacityLabel(zone.jarCapacity)", script);
        Assert.Contains("capacityLabel(zone.liquidCapacity)", script);
        Assert.Contains("已启动 · 健康", script);
        Assert.Contains("Bootstrap 写入关闭", script);
        Assert.DoesNotContain("Sealed · Healthy", script);
    }

    [Fact]
    public void ProducerConfigUsesStructuredShapeAndLiquidInsteadOfParsingDisplayText()
    {
        var script = AppJs();

        Assert.Contains("p.shape", script);
        Assert.Contains("p.liquid", script);
        Assert.Contains("shape:p.shape", script);
        Assert.DoesNotContain("split(\" · \")", script);
        Assert.DoesNotContain("lastIndexOf(\" / \")", script);
        Assert.DoesNotContain("liquidEnumFromLabel", script);
    }

    [Fact]
    public void OverviewKeepsOneFourZoneBoardInsteadOfDuplicateZoneCards()
    {
        var script = AppJs();
        var html = IndexHtml();

        Assert.DoesNotContain("id=\"zones\"", html);
        Assert.DoesNotContain("$(\"#zones\")", script);
        Assert.Contains("id=\"worldFlowBoard\"", html);
        Assert.Contains("Zone Version ${zone.version}", script);
    }

    [Fact]
    public void CommitPageNameMatchesCommitOnlyContent()
    {
        var html = IndexHtml();

        Assert.Contains("Commit 观察记录", html);
        Assert.DoesNotContain("Commit 与 Execution Event", html);
        Assert.Contains("Execution 事件", html);
    }

    [Fact]
    public void AttachFormMarksOccupiedSlotsAndDisablesImpossibleSubmit()
    {
        var html = IndexHtml();
        var script = AppJs();

        Assert.Contains("id=\"attachSlot\"", html);
        Assert.Contains("id=\"attachSubmitBtn\"", html);
        Assert.Contains("id=\"attachHint\"", html);
        Assert.Contains("已占用", script);
        Assert.Contains("空槽", script);
        Assert.Contains("$(\"#attachSubmitBtn\").disabled", script);
    }

    [Fact]
    public void BatchInputsShowHostLimitsAndChunkMonitorPreviewRequests()
    {
        var html = IndexHtml();
        var script = AppJs();

        Assert.Contains("id=\"supplyLimitHint\"", html);
        Assert.Contains("id=\"schedulerLimitHint\"", html);
        Assert.Contains("id=\"monitorLimitHint\"", html);
        Assert.Contains("state.meta.hostLimits", script);
        Assert.Contains("maxPreviewBatchOrders", script);
        Assert.Contains("maxRunUntilIdleTicks", script);
        Assert.Contains("slice(index, index + maxBatch)", script);
    }

    [Fact]
    public void ResourceAcceptedLiquidsComeFromSnapshotAndSetupExposesInitialLiquid()
    {
        var html = IndexHtml();
        var script = AppJs();

        Assert.Contains("name=\"initialResourceLiquidType\"", html);
        Assert.Contains("name=\"initialResourceLiquidCount\"", html);
        Assert.Contains("resourceZone.acceptedLiquids", script);
        Assert.Contains("function syncSetupFormFromOptions(options)", script);
        Assert.Contains("state.setupOptionsWorldId", script);
        Assert.Contains("initialResourceLiquidType: form.get(\"initialResourceLiquidType\")", script);
        Assert.Contains("initialResourceLiquidCount: initialResourceLiquidCount", script);
        Assert.DoesNotContain("initialResourceLiquidType: \"Empty\",", script);
    }
}

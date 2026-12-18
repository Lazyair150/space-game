using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Tests;

/// <summary>静态契约：控制台是纯静态脚本，只消费服务端快照/预览/事件，不在前端实现规则计算或缓存私有状态。</summary>
public sealed class WebConsoleContractTests
{
    private static string RepoPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException($"未能定位 {string.Join('/', parts)}。");
    }

    private static string AppJs() =>
        File.ReadAllText(RepoPath("src", "AtbDuel.Web", "wwwroot", "app.js")).Replace("\r\n", "\n");

    private static string IndexHtml() =>
        File.ReadAllText(RepoPath("src", "AtbDuel.Web", "wwwroot", "index.html")).Replace("\r\n", "\n");

    private static string StylesCss() =>
        File.ReadAllText(RepoPath("src", "AtbDuel.Web", "wwwroot", "styles.css")).Replace("\r\n", "\n");

    [Fact]
    public void ConsoleUsesEveryHostRouteAndNeverComputesRulesLocally()
    {
        var script = AppJs();

        foreach (var route in new[]
                 {
                     "/api/meta", "/api/session/new", "/api/snapshot?viewer=", "/api/events?viewer=",
                     "/api/setup", "/api/battle/start", "/api/tick", "/api/plan/preview", "/api/plan",
                     "/api/replay",
                 })
        {
            Assert.Contains(route, script);
        }

        Assert.Contains("preview.attackCandidates", script);
        Assert.Contains("preview.skillCandidates", script);
        Assert.Contains("preview.deterministicEvents", script);
        Assert.Contains("preview.containsRandom", script);
        Assert.DoesNotContain("Math.random", script);
        Assert.DoesNotContain("localStorage", script);
        Assert.DoesNotContain("sessionStorage", script);
        Assert.DoesNotContain("eval(", script);
    }

    [Fact]
    public void IndexHtmlProvidesAllRequiredConsoleSurfaces()
    {
        var html = IndexHtml();
        var css = StylesCss();

        foreach (var id in new[]
                 {
                     "apiVersionPill", "phasePill", "roundPill", "tickPill", "revisionPill", "viewerPill",
                     "setupPanel", "setupContent", "revealPanel", "revealContent", "beginBattleBtn",
                     "battlePanel", "board", "pendingBanner", "actionPanel", "sideSummary",
                     "autoTickBtn", "tickSpeed", "tickOnceBtn", "resultPanel", "resultTitle", "resultNewBtn",
                     "eventLog", "newSessionBtn", "seedInput", "exportReplayBtn", "importReplayBtn", "replayText",
                     "handoverOverlay", "handoverTitle", "handoverText", "handoverBtn",
                 })
        {
            Assert.Contains($"id=\"{id}\"", html);
        }

        Assert.Contains("href=\"styles.css\"", html);
        Assert.Contains("src=\"app.js\"", html);
        Assert.DoesNotContain("<script>", html);
        Assert.NotEmpty(css);
    }

    [Fact]
    public void HotSeatHandoverAndPreviewGuidanceArePresent()
    {
        var script = AppJs();

        Assert.Contains("function openHandover(", script);
        Assert.Contains("请将设备交给", script);
        Assert.Contains("正在向服务端探测整备锁合法选项", script);
        Assert.Contains("随机部分：结算时由服务端随机源决定", script);
        Assert.Contains("提交行动 · 结算", script);
        Assert.Contains("撤销草稿改动", script);
    }

    [Fact]
    public void HiddenReserveIsRenderedOnlyFromSnapshotFields()
    {
        var script = AppJs();

        Assert.Contains("unit.reserveWeapon", script);
        Assert.Contains("unit.hasHiddenReserve", script);
        Assert.Contains("暗置（未公开）", script);
        Assert.DoesNotContain("reserveRevealed", script);
        Assert.DoesNotContain("hiddenReserveDef", script);
    }
}

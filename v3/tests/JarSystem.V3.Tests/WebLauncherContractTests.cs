using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// 启动器契约：run.bat 必须让 Web 进程以「Web 项目目录」为工作目录启动。
///
/// 背景（2026-12-10 实际缺陷）：commit e37edc41 把 `dotnet run --project` 改成直接
/// 启动 DLL，同时把工作目录设成 V3 根目录。ASP.NET Core 从工作目录解析 content root，
/// 而 wwwroot 在 src/JarSystem.V3.Web/ 下，于是 /api/* 全部 200、页面与 app.js 全部 404，
/// 浏览器打开是空白 404 页。run.bat 的就绪探测当时只查 /api/meta，因此误报 "Web is ready"。
///
/// 这组测试锁定两件事：启动目录正确；就绪判定同时验证页面与脚本。
/// </summary>
public sealed class WebLauncherContractTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "run.bat")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src", "JarSystem.V3.Web", "wwwroot")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("未能从测试输出目录向上定位 V3 根目录。");
    }

    private static string LauncherText() => File.ReadAllText(Path.Combine(RepoRoot(), "run.bat"));

    [Fact]
    public void LauncherIsPureAsciiWithCrlfLineEndings()
    {
        // run.bat 自身声明：CMD 按系统 ANSI 代码页解析 .bat 字节，非 ASCII 在 GBK 宿主上会坏。
        var bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "run.bat"));
        Assert.All(bytes, b => Assert.True(b < 128, $"run.bat 含非 ASCII 字节 0x{b:X2}。"));
        Assert.Contains("\r\n", LauncherText());
    }

    [Fact]
    public void LauncherStartsTheWebProcessFromTheWebProjectDirectory()
    {
        var text = LauncherText();

        // 工作目录必须是 Web 项目目录，而不是 V3 根目录。
        Assert.Contains("set \"WEB_DIR=%~dp0src\\JarSystem.V3.Web\"", text);
        Assert.Contains("/D \"%WEB_DIR%\"", text);

        // 不得退回「以 V3 根为工作目录」的启动方式。
        Assert.DoesNotContain("/D \"%~dp0\" dotnet", text);
    }

    [Fact]
    public void LauncherWebDirectoryActuallyContainsTheStaticAssets()
    {
        var webDir = Path.Combine(RepoRoot(), "src", "JarSystem.V3.Web");
        Assert.True(Directory.Exists(Path.Combine(webDir, "wwwroot")), "Web 项目目录下应存在 wwwroot。");
        foreach (var asset in new[] { "index.html", "app.js", "styles.css" })
            Assert.True(File.Exists(Path.Combine(webDir, "wwwroot", asset)), $"缺少静态资源 {asset}。");
    }

    [Fact]
    public void LauncherReadinessProbeVerifiesThePageAndScriptNotOnlyTheApi()
    {
        var text = LauncherText();

        // /api/meta 正常不足以说明页面可用；必须单独验证页面与脚本。
        Assert.Contains("http://127.0.0.1:5080/", text);
        Assert.Contains("http://127.0.0.1:5080/app.js", text);

        // 探测失败必须给出可操作诊断，而不是落到成功分支。
        Assert.Contains(":page_missing", text);
        Assert.Contains("wrong content root", text);
    }

    [Fact]
    public void LauncherReportsTheOwningProcessWhenThePortIsBusy()
    {
        var text = LauncherText();
        Assert.Contains("Port 5080 is already in use", text);
        Assert.Contains("taskkill", text);
    }
}

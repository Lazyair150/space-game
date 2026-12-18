using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AtbDuel.ContentTool;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Tests;

/// <summary>
/// 内容校验/配平工具测试：离线分析基础内容包、枚举三元组配齐可行性、
/// 对非法内容返回结构化错误，并通过命令行验证 JSON 输出与退出码。
/// </summary>
public sealed class ContentToolTests
{
    private static readonly JsonSerializerOptions ContentJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static DuelContentPack LoadBasePack() =>
        JsonSerializer.Deserialize<DuelContentPack>(
            File.ReadAllText(TestSupport.ContentPackPath()),
            ContentJson)!;

    [Fact]
    public void AnalyzeBasePackReportsCountsHashAndFeasibleCombinations()
    {
        var report = ContentAnalyzer.Analyze(LoadBasePack());

        Assert.True(report.Valid, string.Join("; ", report.Errors.Select(error => $"{error.Code}@{error.Path}: {error.Detail}")));
        var second = ContentAnalyzer.Analyze(LoadBasePack());
        Assert.Equal(report.ContentHash, second.ContentHash);
        Assert.Equal(DuelApiVersion.Version, report.ApiVersion);
        Assert.Equal("1.0.0", report.ContentVersion);
        Assert.NotNull(report.ContentHash);
        Assert.Equal(64, report.ContentHash!.Length);
        Assert.Equal(new ContentCounts(6, 30, 18, 6), report.Counts);
        Assert.Empty(report.Errors);
        Assert.NotNull(report.Combinations);
        Assert.Equal(4060, report.Combinations!.TotalCombinations);
        Assert.Equal(4060, report.Combinations.FeasibleCombinations);
        Assert.Empty(report.Combinations.InfeasibleSamples);

        Assert.Equal(6, report.Categories.Count);
        Assert.All(report.Categories, category =>
        {
            Assert.Equal(3, category.WeaponCount);
            Assert.True(category.CharacterCoverage >= 1);
            Assert.NotNull(category.MinRange);
            Assert.NotNull(category.MaxRange);
            Assert.NotNull(category.SkillId);
            Assert.True(category.AverageTotalDamage > 0);
        });

        var shortCategory = Assert.Single(report.Categories, category => category.Id == "short_weapon");
        Assert.Equal("点穴疗伤", shortCategory.SkillName);
        Assert.Equal(DuelEffectKind.Heal, shortCategory.SkillEffect);
        Assert.Equal(5, shortCategory.SkillValue);

        Assert.Equal(18, report.Weapons.Count);
        Assert.All(report.Weapons, weapon => Assert.Equal(weapon.HitCount * weapon.DamagePerHit, weapon.TotalDamage));
        var w01 = Assert.Single(report.Weapons, weapon => weapon.Id == "w01");
        Assert.Equal(3, w01.TotalDamage);
        Assert.Equal(1, w01.Range);
        Assert.Equal(DuelTargetMode.Single, w01.TargetMode);

        Assert.Equal(30, report.Characters.Count);
        var c01 = Assert.Single(report.Characters, character => character.Id == "c01");
        Assert.Equal(2, c01.AllowedCategories.Count);
        Assert.Equal(6, c01.EquippableWeaponCount);
        Assert.NotNull(c01.MaxAttackTotalDamage);
        Assert.NotNull(c01.MaxAttackWeaponId);
    }

    [Fact]
    public void InfeasiblePackReportsStructuredErrorsAndEnumeratesCombinations()
    {
        var root = JsonNode.Parse(TestSupport.MinimalPackJson())!.AsObject();
        var weapons = root["weapons"]!.AsArray();
        while (weapons.Count > 2)
            weapons.RemoveAt(weapons.Count - 1);
        var pack = JsonSerializer.Deserialize<DuelContentPack>(root.ToJsonString(), ContentJson)!;

        var report = ContentAnalyzer.Analyze(pack);

        Assert.False(report.Valid);
        Assert.Null(report.ContentHash);
        Assert.Contains(report.Errors, error => error.Code == DuelErrorCode.ContentInfeasibleEquipment);
        Assert.Equal(6, report.Counts.Characters);
        Assert.Equal(2, report.Counts.Weapons);
        Assert.NotNull(report.Combinations);
        Assert.Equal(20, report.Combinations!.TotalCombinations);
        Assert.Equal(0, report.Combinations.FeasibleCombinations);
        Assert.Equal(10, report.Combinations.InfeasibleSamples.Count);
        Assert.All(report.Combinations.InfeasibleSamples, sample => Assert.Equal(3, sample.Split(',').Length));
    }

    [Fact]
    public async Task CliValidatesAnalyzesAndRejectsMalformedJson()
    {
        var toolDll = LocateTool();
        var validate = await RunTool(toolDll, "validate", TestSupport.ContentPackPath());
        Assert.Equal(0, validate.ExitCode);
        Assert.Contains("OK", validate.Stdout);
        Assert.Contains("1.0.0-preview.1", validate.Stdout);
        Assert.Equal(string.Empty, validate.Stderr.Trim());

        var analyze = await RunTool(toolDll, "analyze", TestSupport.ContentPackPath(), "--json");
        Assert.Equal(0, analyze.ExitCode);
        using (var document = JsonDocument.Parse(analyze.Stdout))
        {
            var root = document.RootElement;
            Assert.True(root.GetProperty("valid").GetBoolean());
            Assert.Equal("1.0.0", root.GetProperty("contentVersion").GetString());
            Assert.Equal(64, root.GetProperty("contentHash").GetString()!.Length);
            Assert.Equal(30, root.GetProperty("counts").GetProperty("characters").GetInt32());
            Assert.Equal(4060, root.GetProperty("combinations").GetProperty("feasibleCombinations").GetInt64());
            Assert.Equal(18, root.GetProperty("weapons").GetArrayLength());
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"atbd-tool-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(tempPath, "{ not valid json", TestContext.Current.CancellationToken);
        try
        {
            var invalid = await RunTool(toolDll, "validate", tempPath, "--json");
            Assert.Equal(1, invalid.ExitCode);
            using var document = JsonDocument.Parse(invalid.Stdout);
            var root = document.RootElement;
            Assert.False(root.GetProperty("valid").GetBoolean());
            Assert.Equal("ContentInvalidJson", root.GetProperty("errors").EnumerateArray().First().GetProperty("code").GetString());

            var usage = await RunTool(toolDll, "unknown-command");
            Assert.Equal(2, usage.ExitCode);
            Assert.Contains("用法", usage.Stderr);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static string LocateTool()
    {
        var root = RepoRoot();
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            ? "Release"
            : "Debug";
        var toolDll = Path.Combine(root, "tools", "AtbDuel.ContentTool", "bin", configuration, "net10.0", "AtbDuel.ContentTool.dll");
        Assert.True(File.Exists(toolDll), $"缺少内容工具构建产物：{toolDll}");
        return toolDll;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("未能定位 AtbDuel.slnx 所在仓库根目录。");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunTool(string toolDll, params string[] args)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add(toolDll);
        foreach (var arg in args)
            startInfo.ArgumentList.Add(arg);

        using var process = Process.Start(startInfo)!;
        var cancellation = TestContext.Current.CancellationToken;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellation);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}

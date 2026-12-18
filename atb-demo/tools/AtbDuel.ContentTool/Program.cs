using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.ContentTool;
using AtbDuel.Contracts;

Console.OutputEncoding = Encoding.UTF8;

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter() },
};
var contentOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    Converters = { new JsonStringEnumConverter() },
};

if (args.Length == 0)
{
    PrintUsage(Console.Error);
    return 2;
}

var command = args[0];
if (command is "-h" or "--help" or "help")
{
    PrintUsage(Console.Out);
    return 0;
}

if (command is not ("validate" or "analyze"))
{
    Console.Error.WriteLine($"未知命令：{command}");
    PrintUsage(Console.Error);
    return 2;
}

string? path = null;
var jsonOutput = false;
for (var i = 1; i < args.Length; i++)
{
    var argument = args[i];
    if (argument == "--json")
    {
        jsonOutput = true;
        continue;
    }

    if (argument.StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine($"未知选项：{argument}");
        PrintUsage(Console.Error);
        return 2;
    }

    if (path is not null)
    {
        Console.Error.WriteLine($"多余的参数：{argument}");
        PrintUsage(Console.Error);
        return 2;
    }

    path = argument;
}

if (string.IsNullOrWhiteSpace(path))
{
    Console.Error.WriteLine("缺少内容包路径。");
    PrintUsage(Console.Error);
    return 2;
}

DuelContentPack? pack;
try
{
    if (!File.Exists(path))
    {
        WriteLoadFailure(jsonOutput, DuelErrorCode.ContentInvalid, $"内容文件不存在：{path}", jsonOptions);
        return 1;
    }

    var text = File.ReadAllText(path);
    if (string.IsNullOrWhiteSpace(text))
    {
        WriteLoadFailure(jsonOutput, DuelErrorCode.ContentInvalidJson, "内容 JSON 为空。", jsonOptions);
        return 1;
    }

    pack = JsonSerializer.Deserialize<DuelContentPack>(text, contentOptions);
    if (pack is null)
    {
        WriteLoadFailure(jsonOutput, DuelErrorCode.ContentInvalidJson, "内容 JSON 为空。", jsonOptions);
        return 1;
    }
}
catch (JsonException ex)
{
    WriteLoadFailure(jsonOutput, DuelErrorCode.ContentInvalidJson, ex.Message, jsonOptions);
    return 1;
}
catch (IOException ex)
{
    WriteLoadFailure(jsonOutput, DuelErrorCode.ContentInvalid, ex.Message, jsonOptions);
    return 1;
}

var report = ContentAnalyzer.Analyze(pack);
if (jsonOutput)
{
    Console.WriteLine(JsonSerializer.Serialize(report, jsonOptions));
}
else
{
    WriteTextReport(command, report);
}

return report.Valid ? 0 : 1;

static void WriteLoadFailure(bool jsonOutput, DuelErrorCode code, string detail, JsonSerializerOptions options)
{
    if (jsonOutput)
    {
        var error = new DuelError(code, "$", detail);
        Console.WriteLine(JsonSerializer.Serialize(new { valid = false, errors = new[] { error } }, options));
        return;
    }

    Console.Error.WriteLine($"错误：{code} @ $：{detail}");
}

static void WriteTextReport(string command, ContentAnalysisReport report)
{
    if (command == "validate")
    {
        if (report.Valid)
        {
            Console.WriteLine(
                $"OK contentVersion={report.ContentVersion} contentHash={report.ContentHash} apiVersion={report.ApiVersion} " +
                $"characters={report.Counts.Characters} weapons={report.Counts.Weapons}");
            return;
        }

        Console.WriteLine($"INVALID contentVersion={report.ContentVersion ?? "(missing)"} errors={report.Errors.Count}");
        foreach (var error in report.Errors)
            Console.WriteLine($"  - {error.Code} @ {error.Path}: {error.Detail}");
        return;
    }

    Console.WriteLine("ATB Duel 内容分析");
    Console.WriteLine($"API 版本: {report.ApiVersion}");
    Console.WriteLine($"内容版本: {report.ContentVersion ?? "(missing)"}");
    Console.WriteLine($"内容哈希: {report.ContentHash ?? "(无效内容不计算哈希)"}");
    if (report.Ruleset is { } ruleset)
    {
        Console.WriteLine(
            $"规则集: cellsPerSide={ruleset.CellsPerSide} unitsPerSide={ruleset.UnitsPerSide} " +
            $"handSize={ruleset.HandSize} weaponsPerUnit={ruleset.WeaponsPerUnit}");
    }

    Console.WriteLine(
        $"计数: 类别 {report.Counts.Categories} / 角色 {report.Counts.Characters} / " +
        $"武器 {report.Counts.Weapons} / 技能 {report.Counts.Skills}");

    if (report.Combinations is { } combinations)
    {
        Console.WriteLine(
            "配齐枚举: " +
            $"{combinations.FeasibleCombinations}/{combinations.TotalCombinations} 组合可行" +
            (combinations.InfeasibleSamples.Count == 0
                ? "（无不可行样例）"
                : $"；不可行样例前 {combinations.InfeasibleSamples.Count} 个：" +
                  string.Join(" | ", combinations.InfeasibleSamples)));
    }

    if (!report.Valid)
    {
        Console.WriteLine($"校验错误 ({report.Errors.Count}):");
        foreach (var error in report.Errors)
            Console.WriteLine($"  - {error.Code} @ {error.Path}: {error.Detail}");
    }

    Console.WriteLine();
    Console.WriteLine("类别配平参考:");
    foreach (var category in report.Categories)
    {
        var avg = category.AverageTotalDamage.ToString("0.00", CultureInfo.InvariantCulture);
        var range = category.MinRange is null ? "—" : $"{category.MinRange}..{category.MaxRange}";
        var ticks = category.MinTickModifier is null ? "—" : $"{category.MinTickModifier}..{category.MaxTickModifier}";
        var skill = category.SkillId is null
            ? "无技能"
            : $"{category.SkillId} {category.SkillName} ({category.SkillEffect} {category.SkillValue}, " +
              $"{category.SkillTargetMode}, 目标数 {category.SkillMaxTargets})";
        Console.WriteLine(
            $"  - {category.Id} {category.Name}: 武器 {category.WeaponCount} / 覆盖角色 {category.CharacterCoverage} / " +
            $"射程 {range} / 平均总伤害 {avg} / 目标模式 {string.Join(",", category.TargetModes)} / " +
            $"tick {ticks} / 技能 {skill}");
    }

    Console.WriteLine();
    Console.WriteLine("角色配平参考:");
    foreach (var character in report.Characters)
    {
        var best = character.MaxAttackTotalDamage is null
            ? "—"
            : $"{character.MaxAttackTotalDamage} ({character.MaxAttackWeaponId})";
        Console.WriteLine(
            $"  - {character.Id} {character.Name}: HP {character.MaxHp} / tick 基准 {character.BaseTick} / " +
            $"可用类别 {string.Join(",", character.AllowedCategories)} / 可选武器 {character.EquippableWeaponCount} / " +
            $"最高单次总伤害 {best}");
    }

    Console.WriteLine();
    Console.WriteLine("武器配平参考:");
    foreach (var weapon in report.Weapons)
    {
        Console.WriteLine(
            $"  - {weapon.Id} {weapon.Name} [{weapon.Category}]: {weapon.HitCount}×{weapon.DamagePerHit}={weapon.TotalDamage} / " +
            $"射程 {weapon.Range} / {weapon.TargetMode} / tick 修正 {weapon.TickModifier}");
    }
}

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("ATB Duel 内容校验/分析工具");
    writer.WriteLine();
    writer.WriteLine("用法:");
    writer.WriteLine("  AtbDuel.ContentTool validate <pack.json> [--json]");
    writer.WriteLine("  AtbDuel.ContentTool analyze <pack.json> [--json]");
    writer.WriteLine();
    writer.WriteLine("退出码: 0 有效; 1 内容无效或读取失败; 2 用法错误。");
}


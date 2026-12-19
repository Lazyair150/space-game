using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Characters;

Console.OutputEncoding = Encoding.UTF8;

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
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

if (command is not ("validate" or "balance" or "enumerate"))
{
    Console.Error.WriteLine($"Unknown command: {command}");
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
        Console.Error.WriteLine($"Unknown option: {argument}");
        PrintUsage(Console.Error);
        return 2;
    }

    if (path is not null)
    {
        Console.Error.WriteLine($"Unexpected argument: {argument}");
        PrintUsage(Console.Error);
        return 2;
    }

    path = argument;
}

if (string.IsNullOrWhiteSpace(path))
{
    WriteFailure(jsonOutput, [new ContentError("content.path.missing", "$", "Content pack path is required.")], jsonOptions);
    return 2;
}

string text;
try
{
    if (!File.Exists(path))
    {
        WriteFailure(jsonOutput, [new ContentError("content.file.missing", "$", $"Content file not found: {path}")], jsonOptions);
        return 1;
    }

    text = File.ReadAllText(path);
}
catch (IOException ex)
{
    WriteFailure(jsonOutput, [new ContentError("content.file.unreadable", "$", ex.Message)], jsonOptions);
    return 1;
}

var parsed = ContentPackV2Codec.Parse(text);
if (!parsed.Ok || parsed.Document is null)
{
    WriteFailure(jsonOutput, parsed.Errors, jsonOptions);
    return 1;
}

var document = parsed.Document;
var report = ContentBalanceAnalyzer.Analyze(document);
if (jsonOutput)
{
    Console.WriteLine(JsonSerializer.Serialize(BuildOutput(command, document, report), jsonOptions));
}
else
{
    WriteText(command, document, report);
}

return 0;

static object BuildOutput(string command, ContentPackV2 document, ContentBalanceReport report)
    => command switch
    {
        "validate" => new
        {
            valid = true,
            contentVersion = document.ContentVersion,
            packId = document.PackId,
            version = document.Version,
            contentHash = report.ContentHash,
            counts = new
            {
                shapes = report.ShapeCount,
                weaponCategories = report.WeaponCategoryCount,
                weapons = report.WeaponCount,
                skills = report.SkillCount,
                roles = report.RoleCount,
                producers = report.ProducerCount,
                workbenches = report.WorkbenchCount,
                orders = report.OrderCount,
            },
            errors = Array.Empty<ContentError>(),
        },
        "balance" => new
        {
            valid = true,
            report,
        },
        _ => new
        {
            valid = true,
            contentVersion = document.ContentVersion,
            contentHash = report.ContentHash,
            counts = new
            {
                shapes = report.ShapeCount,
                weaponCategories = report.WeaponCategoryCount,
                weapons = report.WeaponCount,
                skills = report.SkillCount,
                roles = report.RoleCount,
                producers = report.ProducerCount,
                workbenches = report.WorkbenchCount,
                orders = report.OrderCount,
            },
            report.Combinations,
        },
    };

static void WriteFailure(bool jsonOutput, IReadOnlyList<ContentError> errors, JsonSerializerOptions options)
{
    if (jsonOutput)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { valid = false, errors }, options));
        return;
    }

    Console.WriteLine($"INVALID errors={errors.Count}");
    foreach (var error in errors)
    {
        Console.WriteLine($"  - {error.Code} @ {error.Path}: {error.Message}");
    }
}

static void WriteText(string command, ContentPackV2 document, ContentBalanceReport report)
{
    if (command == "validate")
    {
        Console.WriteLine(
            $"OK contentVersion={document.ContentVersion} packId={document.PackId} version={document.Version} " +
            $"contentHash={report.ContentHash} shapes={report.ShapeCount} weaponCategories={report.WeaponCategoryCount} " +
            $"weapons={report.WeaponCount} skills={report.SkillCount} roles={report.RoleCount} " +
            $"producers={report.ProducerCount} workbenches={report.WorkbenchCount} orders={report.OrderCount}");
        return;
    }

    if (command == "enumerate")
    {
        Console.WriteLine(
            $"ENUMERATE contentVersion={document.ContentVersion} contentHash={report.ContentHash} " +
            $"shapes={report.ShapeCount} weaponCategories={report.WeaponCategoryCount} " +
            $"weapons={report.WeaponCount} skills={report.SkillCount} roles={report.RoleCount} " +
            $"producers={report.ProducerCount} workbenches={report.WorkbenchCount} orders={report.OrderCount} " +
            $"combinations={report.Combinations.FeasibleCombinations}/{report.Combinations.TotalCombinations}");
        foreach (var pair in report.Combinations.Pairs)
        {
            var state = pair.Compatible ? "OK" : "NO";
            var reason = pair.Reason is null ? string.Empty : $" ({pair.Reason})";
            Console.WriteLine($"  {state} {pair.ProducerId} -> {pair.WorkbenchId}{reason}");
        }

        return;
    }

    Console.WriteLine("ATB Duel content balance report (content v2)");
    Console.WriteLine($"Content: {report.PackId} {report.Version} / format {report.ContentVersion}");
    Console.WriteLine($"Content hash: {report.ContentHash}");
        Console.WriteLine(
            $"Counts: shapes={report.ShapeCount} weaponCategories={report.WeaponCategoryCount} " +
            $"weapons={report.WeaponCount} skills={report.SkillCount} roles={report.RoleCount} " +
            $"producers={report.ProducerCount} workbenches={report.WorkbenchCount} orders={report.OrderCount}");
    Console.WriteLine($"Reward mapping: {report.RewardMapping}");
    Console.WriteLine();
    Console.WriteLine("Orders:");
    foreach (var order in report.Orders)
    {
        var rating = order.Rated ? $"difficulty={order.Difficulty}" : "unrated";
        Console.WriteLine(
            $"  - {order.DefinitionId} [{order.Type}] {rating} requirements={order.RequirementCount} " +
            $"totalJars={order.TotalJars} distinctShapes={order.DistinctShapes} liquids={string.Join(",", order.Liquids)}");
    }

    Console.WriteLine();
    Console.WriteLine($"Module combinations: {report.Combinations.FeasibleCombinations}/{report.Combinations.TotalCombinations} feasible");
    foreach (var sample in report.Combinations.InfeasibleSamples)
    {
        Console.WriteLine($"  infeasible sample: {sample}");
    }

    Console.WriteLine();
    Console.WriteLine("Difficulty grades:");
    foreach (var grade in report.DifficultyGrades)
    {
        Console.WriteLine($"  - difficulty {grade.Difficulty}: {string.Join(",", grade.OrderIds)}");
    }

    Console.WriteLine($"  - unrated: {report.UnratedOrderCount}");
    if (report.Warnings.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine($"Warnings ({report.Warnings.Count}):");
        foreach (var warning in report.Warnings)
        {
            Console.WriteLine($"  - {warning.Code} @ {warning.Path}: {warning.Message}");
        }
    }

    Console.WriteLine();
    Console.WriteLine($"Roles: {report.RoleCount} (shapes referenced: {report.Roles.Select(r => r.Shape).Distinct(StringComparer.Ordinal).Count().ToString(CultureInfo.InvariantCulture)})");
}

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("ATB Duel content validator / balance tool (content v2)");
    writer.WriteLine();
    writer.WriteLine("Usage:");
    writer.WriteLine("  AtbDuel.ContentTool validate <pack.v2.json> [--json]");
    writer.WriteLine("  AtbDuel.ContentTool balance  <pack.v2.json> [--json]");
    writer.WriteLine("  AtbDuel.ContentTool enumerate <pack.v2.json> [--json]");
    writer.WriteLine();
    writer.WriteLine("Exit codes: 0 valid; 1 invalid content or read/parse failure; 2 usage error.");
}

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Host;

static string ResolveContentRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        var directory = new DirectoryInfo(Path.GetFullPath(start));
        for (var depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "wwwroot")) &&
                File.Exists(Path.Combine(directory.FullName, "AtbDuel.Host.csproj")))
            {
                return directory.FullName;
            }
        }
    }

    return Directory.GetCurrentDirectory();
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = ResolveContentRoot(),
});
var hostContent = HostContentRuntime.Load(builder.Environment.ContentRootPath);

var configuredUrl = Environment.GetEnvironmentVariable("ATBDUEL_HOST_URL")
                    ?? builder.Configuration["urls"]
                    ?? "http://127.0.0.1:5188";
builder.WebHost.UseUrls(configuredUrl);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

var fixtureMode = string.Equals(
    Environment.GetEnvironmentVariable(LocalDuelService.FixtureModeEnvironmentVariable),
    "1",
    StringComparison.Ordinal);
var hotSeatMode = string.Equals(
    Environment.GetEnvironmentVariable(LocalDuelService.HotSeatModeEnvironmentVariable),
    "1",
    StringComparison.Ordinal);

builder.Services.AddSingleton(hostContent);
builder.Services.AddSingleton(serviceProvider => new LocalDuelLoop(
    serviceProvider.GetRequiredService<HostContentRuntime>(),
    fixtureMode,
    hotSeatMode));
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseStaticFiles();

var webRoot = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
var indexPath = Path.Combine(webRoot, "index.html");
var appJsPath = Path.Combine(webRoot, "app.js");
var stylesCssPath = Path.Combine(webRoot, "styles.css");
var appJsSha256 = HashFile(appJsPath);
var stylesCssSha256 = HashFile(stylesCssPath);
var hostAssemblyPath = typeof(Program).Assembly.Location;
var hostAssemblySha256 = HashFile(hostAssemblyPath);
var buildId = Environment.GetEnvironmentVariable("ATBDUEL_BUILD_ID") ?? "untracked";

app.MapGet("/", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    var html = File.ReadAllText(indexPath)
        .Replace("__ATBDUEL_APP_HASH__", appJsSha256, StringComparison.Ordinal)
        .Replace("__ATBDUEL_CSS_HASH__", stylesCssSha256, StringComparison.Ordinal);
    return Results.Content(html, "text/html; charset=utf-8");
});

app.MapGet("/api/build", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new
{
    buildId,
    appJsSha256,
    stylesCssSha256,
    hostAssemblySha256,
    contentRoot = builder.Environment.ContentRootPath,
    processId = Environment.ProcessId
    });
});

app.MapGet("/api/meta", (HostContentRuntime content) => Results.Ok(new HostMetaDto(
    AtbDuelApi.Version,
    hotSeatMode ? "ATB 双人对决 · 双人热座战斗 + 库式整备" : "ATB 双人对决 · 双人整备 + 对手 AI",
    hotSeatMode
        ? "双人本地热座：P0→P1 各自编成任意人数与库式整备；开战后按待行动席位交接设备，包含计划预览、订单阶段回传、状态事实与因果事件"
        : "双人本地热座：P0→P1 各自编成任意人数与库式整备，再由 Authority 一次编译并开始真实战斗",
    hotSeatMode
        ? $"内容来自唯一 base {content.ToMeta().ContentVersion} 包；准备与战斗都经 Authority/LocalDuelLoop。整备只在 Preparing 阶段有效，开战后冻结。当前为双人热座战斗（play.bat 默认）。"
        : $"内容来自唯一 base {content.ToMeta().ContentVersion} 包；准备与战斗都经 Authority/LocalDuelLoop。整备只在 Preparing 阶段有效，开战后冻结。当前对手由基线 AI 驱动（设置 ATBDUEL_HOST_HOTSEAT=1 可切换双人热座战斗）。",
    content.ToMeta(),
    hotSeatMode,
    new HostCatalogDto(
        content.Document.Weapons.Select(weapon => new HostCatalogWeaponDto(
            weapon.Id,
            weapon.Name,
            weapon.Category,
            weapon.HitCount,
            weapon.DamagePerHit,
            weapon.Range,
            weapon.TargetMode.ToString(),
            weapon.TickModifier,
            weapon.SkillSlotCapacity,
            weapon.AttackKind.ToString(),
            weapon.Panel.Select(component => new HostCatalogDamageComponentDto(component.Channel.ToString(), component.Amount)).ToArray(),
            weapon.PhysicalCoefficientBasisPoints,
            weapon.MagicCoefficientBasisPoints)).ToArray(),
        content.Document.Skills.Select(skill => new HostCatalogSkillDto(
            skill.Id,
            skill.Name,
            skill.Category,
            skill.Kind.ToString(),
            skill.Note,
            (skill.PowerTiers ?? [])
                .OrderBy(tier => tier.Level)
                .Select(tier => new HostCatalogSkillLevelDto(
                    tier.Level,
                    tier.MinimumTotalJars,
                    tier.Value,
                    tier.MaxTargets,
                    tier.Range,
                    tier.Effect.ToString(),
                    tier.TargetSide.ToString(),
                    tier.TargetMode.ToString(),
                    tier.AllowSelf,
                    tier.EffectiveEffects.Select(component => new HostCatalogSkillEffectDto(
                        component.Channel?.ToString(), component.Amount)).ToArray()))
                .ToArray(),
            skill.ExclusiveRoleIds)).ToArray(),
        content.Document.Roles.Select(role => new HostCatalogRoleDto(role.Id, role.Name)).ToArray()),
    HostConceptCatalog.Descriptors)));

app.MapGet("/api/state", (string? viewer, LocalDuelLoop host) =>
{
    if (string.IsNullOrWhiteSpace(viewer))
    {
        return Results.Ok(host.GetState());
    }

    if (!string.Equals(viewer, "Spectator", StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest(new { error = "Only the read-only Spectator viewer can be selected explicitly." });
    }

    try
    {
        return Results.Ok(host.GetSpectatorState());
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapGet("/api/replay", (LocalDuelLoop host) =>
{
    try
    {
        return Results.Ok(host.ExportReadOnlyReplay());
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/new", (HostNewGameRequest? request, LocalDuelLoop host) =>
    Results.Ok(host.Reset(request?.Seed)));

app.MapPost("/api/handoff", (LocalDuelLoop host) => Results.Ok(host.Handoff()));

app.MapGet("/api/session/export", (LocalDuelLoop host) =>
{
    try
    {
        return Results.Ok(host.ExportTranscript());
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/session/import", (HostTranscriptDto? transcript, LocalDuelLoop host) =>
{
    if (transcript is null)
    {
        return Results.BadRequest(new { error = "Transcript body is required." });
    }

    try
    {
        return Results.Ok(host.ImportTranscript(transcript));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/intent", (HostIntentRequest request, LocalDuelLoop host) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { error = "Intent request body is required." });
    }

    return Results.Ok(host.Submit(request));
});

app.MapPost("/api/draft", (HostDraftRequest request, LocalDuelLoop host) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { error = "Draft request body is required." });
    }

    if (request.Operation is null)
    {
        return Results.BadRequest(new { error = "Draft operation is required." });
    }

    return Results.Ok(host.ApplyDraft(request));
});

app.MapPost("/api/collection/create", (HostCharacterCreateRequest request, LocalDuelLoop host) =>
{
    if (request is null || string.IsNullOrWhiteSpace(request.RoleId))
        return Results.BadRequest(new { error = "A role template ID is required to create a character." });

    try
    {
        return Results.Ok(host.CreateCharacter(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/profile", (HostCharacterProfileUpdateRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.CharacterInstanceId)
        || request.Profile is null)
        return Results.BadRequest(new { error = "Revision, character individual ID and profile are required." });

    try
    {
        return Results.Ok(host.UpdateCharacterProfile(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/weapon/create", (HostWeaponInstanceCreateRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.DefinitionId))
        return Results.BadRequest(new { error = "Revision and weapon definition ID are required." });

    try
    {
        return Results.Ok(host.CreateWeaponInstance(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});


app.MapPost("/api/collection/weapon/profile", (HostWeaponProfileUpdateRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.WeaponInstanceId)
        || request.Profile is null)
        return Results.BadRequest(new { error = "Revision, weapon instance ID and profile are required." });

    try
    {
        return Results.Ok(host.UpdateWeaponProfile(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/weapon/delete", (HostWeaponInstanceDeleteRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.WeaponInstanceId))
        return Results.BadRequest(new { error = "Revision and weapon instance ID are required." });

    try
    {
        return Results.Ok(host.DeleteWeaponInstance(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/armor/create", (HostArmorInstanceCreateRequest request, LocalDuelLoop host) =>
{
    if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.DefinitionId))
        return Results.BadRequest(new { error = "Revision and armor definition ID are required." });
    try { return Results.Ok(host.CreateArmorInstance(request)); }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
});

app.MapPost("/api/collection/armor/profile", (HostArmorProfileUpdateRequest request, LocalDuelLoop host) =>
{
    if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.ArmorInstanceId) || request.Profile is null)
        return Results.BadRequest(new { error = "Revision, armor instance ID and profile are required." });
    try { return Results.Ok(host.UpdateArmorProfile(request)); }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
});

app.MapPost("/api/collection/armor/delete", (HostArmorInstanceDeleteRequest request, LocalDuelLoop host) =>
{
    if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.ArmorInstanceId))
        return Results.BadRequest(new { error = "Revision and armor instance ID are required." });
    try { return Results.Ok(host.DeleteArmorInstance(request)); }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
});

app.MapPost("/api/collection/skill/create", (HostSkillInstanceCreateRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.DefinitionId))
        return Results.BadRequest(new { error = "Revision and skill definition ID are required." });

    try
    {
        return Results.Ok(host.CreateSkillInstance(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/skill/delete", (HostSkillInstanceDeleteRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.SkillInstanceId))
        return Results.BadRequest(new { error = "Revision and skill instance ID are required." });

    try
    {
        return Results.Ok(host.DeleteSkillInstance(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/skill/transfer", (HostSkillInstanceTransferRequest request, LocalDuelLoop host) =>
{
    if (request is null
        || request.Revision is null
        || string.IsNullOrWhiteSpace(request.SourceCharacterInstanceId)
        || string.IsNullOrWhiteSpace(request.TargetCharacterInstanceId)
        || string.IsNullOrWhiteSpace(request.SkillInstanceId))
        return Results.BadRequest(new { error = "Revision, source/target character IDs and skill instance ID are required." });

    try
    {
        return Results.Ok(host.TransferSkillInstance(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/collection/transfer", (HostCharacterTransferRequest request, LocalDuelLoop host) =>
{
    if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.CharacterInstanceId))
        return Results.BadRequest(new { error = "Revision and character individual ID are required." });

    try
    {
        return Results.Ok(host.TransferCharacter(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/concepts", (HostConceptSelectionRequest request, LocalDuelLoop host) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { error = "Concept selection body is required." });
    }

    if (request.Revision is null)
    {
        return Results.BadRequest(new { error = "Preparation revision is required." });
    }

    try
    {
        return Results.Ok(host.ApplyConcepts(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
});

app.MapPost("/api/preparation", (HostPreparationRequest request, LocalDuelLoop host) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { error = "Preparation request body is required." });
    }

    if (request.Operation is null || request.Revision is null)
    {
        return Results.BadRequest(new { error = "Preparation operation and revision are required." });
    }

    if ((request.Operation is HostPreparationOperation.SetSlot or HostPreparationOperation.ClearSlot or HostPreparationOperation.SetPosition)
        && request.SlotIndex is null)
    {
        return Results.BadRequest(new { error = "Slot index is required." });
    }

    if (request.Operation == HostPreparationOperation.SetSlot && request.Selection is null)
    {
        return Results.BadRequest(new { error = "Slot selection is required." });
    }
    if (request.Operation == HostPreparationOperation.SetPosition && request.Cell is null)
    {
        return Results.BadRequest(new { error = "Battlefield cell is required." });
    }

    return Results.Ok(host.ApplyPreparation(request));
});

app.Run();

static string HashFile(string path)
{
    if (!File.Exists(path))
    {
        return "missing";
    }

    return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
}

public partial class Program;

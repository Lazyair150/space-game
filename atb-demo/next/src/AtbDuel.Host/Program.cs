using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Characters;
using AtbDuel.V3Integration;
using AtbDuel.Host;

var contentRoot = HostContentRootResolver.Resolve(
    Directory.GetCurrentDirectory(),
    AppContext.BaseDirectory);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot,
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
var testHooksEnabled = string.Equals(
    Environment.GetEnvironmentVariable("ATBDUEL_HOST_TEST_HOOKS"),
    "1",
    StringComparison.Ordinal);

builder.Services.AddSingleton(hostContent);
builder.Services.AddSingleton<ICharacterDomainBackendFactory>(V3DomainBackendFactory.Default);
builder.Services.AddSingleton(serviceProvider => new LocalDuelLoop(
    serviceProvider.GetRequiredService<HostContentRuntime>(),
    fixtureMode,
    hotSeatMode,
    serviceProvider.GetRequiredService<ICharacterDomainBackendFactory>()));
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        if (string.Equals(Path.GetExtension(context.File.Name), ".js", StringComparison.OrdinalIgnoreCase))
        {
            // ES module imports do not inherit the entry script's version query.
            // Avoid stale imported modules while each module is migrated independently.
            context.Context.Response.Headers.CacheControl = "no-store";
        }
    },
});

var webRoot = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
var webAssets = HostAssetManifest.Load(webRoot);
var indexPath = webAssets.IndexPath;
var appJsSha256 = webAssets.AppJsSha256;
var appModulesSha256 = webAssets.AppModulesSha256;
var stylesCssSha256 = webAssets.StylesCssSha256;
var hostAssemblyPath = typeof(Program).Assembly.Location;
var hostAssemblySha256 = HashFile(hostAssemblyPath);
var buildId = Environment.GetEnvironmentVariable("ATBDUEL_BUILD_ID") ?? "untracked";

app.MapGet("/", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    var html = File.ReadAllText(indexPath)
        .Replace("__ATBDUEL_APP_HASH__", appModulesSha256, StringComparison.Ordinal)
        .Replace("__ATBDUEL_CSS_HASH__", stylesCssSha256, StringComparison.Ordinal)
        .Replace("__ATBDUEL_TEST_HOOKS__", testHooksEnabled ? "true" : "false", StringComparison.Ordinal);
    return Results.Content(html, "text/html; charset=utf-8");
});

app.MapGet("/api/build", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new
{
    buildId,
    appJsSha256,
    appModulesSha256,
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
            weapon.MagicCoefficientBasisPoints,
            weapon.AttributeGrade?.ToString(),
            weapon.AttackKind == WeaponAttackKind.Magic
                ? weapon.MagicCoefficientBasisPoints
                : weapon.PhysicalCoefficientBasisPoints,
            weapon.SegmentMultipliers.ToArray(),
            weapon.HitCountInheritedFromCategory,
            weapon.SegmentMultipliersInheritedFromCategory,
            weapon.CanSelectTargetsBehindUnits,
            weapon.PatternWidth,
            weapon.EffectiveAffected.ToString(),
            weapon.RequiresOccupant,
            weapon.CanSelectTargetsBehindUnits ? "None" : "FirstEligible",
            weapon.EffectiveCenterAnchored)).ToArray(),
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
                        component.Channel?.ToString(), component.Amount)).ToArray(),
                    tier.AttackKind?.ToString(),
                    tier.AttributeGrade?.ToString(),
                    tier.AttributeCoefficientBasisPoints,
                    tier.HitCount,
                    tier.SegmentMultipliersBasisPoints?.ToArray()
                        ?? Enumerable.Repeat(10000, tier.HitCount).ToArray(),
                    tier.CanSelectTargetsBehindUnits,
                    tier.PatternWidth,
                    tier.EffectiveAffected.ToString(),
                    tier.RequiresOccupant,
                    tier.CanSelectTargetsBehindUnits ? "None" : "FirstEligible",
                    tier.EffectiveCenterAnchored))
                .ToArray(),
            skill.ExclusiveRoleIds)).ToArray(),
        content.Document.Roles.Select(role => new HostCatalogRoleDto(role.Id, role.Name)).ToArray()),
    HostConceptCatalog.Descriptors)));

app.MapHostApiEndpoints();

app.Run();

static string HashFile(string path)
{
    if (!File.Exists(path))
    {
        throw new FileNotFoundException("Required Host asset is missing.", path);
    }

    return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
}

public partial class Program;

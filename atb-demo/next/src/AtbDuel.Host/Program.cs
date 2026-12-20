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

builder.Services.AddSingleton(hostContent);
builder.Services.AddSingleton(serviceProvider => new LocalDuelLoop(
    serviceProvider.GetRequiredService<HostContentRuntime>(),
    string.Equals(
        Environment.GetEnvironmentVariable(LocalDuelService.FixtureModeEnvironmentVariable),
        "1",
        StringComparison.Ordinal)));
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/meta", (HostContentRuntime content) => Results.Ok(new HostMetaDto(
    AtbDuelApi.Version,
    "ATB 双人对决 · 双人热座 + 库式整备",
    "双人本地热座：P0→P1 各自编成任意人数与库式整备，再由 Authority 一次编译并开始真实战斗",
    "内容来自唯一 base 2.5 包；准备与战斗都经 Authority/LocalDuelLoop。整备只在 Preparing 阶段有效，开战后冻结。",
    content.ToMeta())));

app.MapGet("/api/state", (LocalDuelLoop host) => Results.Ok(host.GetState()));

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

app.MapPost("/api/control", (HostControlRequest? request, LocalDuelLoop host) =>
{
    if (request?.Operation is not { } operation || !Enum.IsDefined(operation))
    {
        return Results.BadRequest(new { error = "Control operation must be Pause or Resume." });
    }

    return Results.Ok(host.ApplyControl(operation));
});

app.MapPost("/api/new", (HostNewGameRequest? request, LocalDuelLoop host) =>
    Results.Ok(host.Reset(request?.Seed)));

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

    if (request.Operation is HostPreparationOperation.SetSlot or HostPreparationOperation.ClearSlot
        && request.SlotIndex is null)
    {
        return Results.BadRequest(new { error = "Slot index is required." });
    }

    if (request.Operation == HostPreparationOperation.SetSlot && request.Selection is null)
    {
        return Results.BadRequest(new { error = "Slot selection is required." });
    }

    return Results.Ok(host.ApplyPreparation(request));
});

app.Run();

public partial class Program;

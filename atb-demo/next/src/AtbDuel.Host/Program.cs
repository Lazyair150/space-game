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

var configuredUrl = Environment.GetEnvironmentVariable("ATBDUEL_HOST_URL")
                    ?? builder.Configuration["urls"]
                    ?? "http://127.0.0.1:5188";
builder.WebHost.UseUrls(configuredUrl);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton<LocalDuelLoop>();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/meta", () => Results.Ok(new HostMetaDto(
    AtbDuelApi.Version,
    "ATB 双人对决 · 最小单机宿主",
    "本地热座/单机 PvE 夹具（1v1，玩家 P0 对基线 AI P1）",
    "仅消费 AuthoritySession 投影与意图契约；夹具数值不是玩法配平，DG5 仍暂缓。")));

app.MapGet("/api/state", (LocalDuelLoop host) => Results.Ok(host.GetState()));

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

app.Run();

public partial class Program;

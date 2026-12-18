using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Web;

static string ResolveContentRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        var directory = new DirectoryInfo(Path.GetFullPath(start));
        for (var depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "wwwroot")) &&
                File.Exists(Path.Combine(directory.FullName, "AtbDuel.Web.csproj")))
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

var configuredUrl = Environment.GetEnvironmentVariable("ATBDUEL_URL")
                    ?? builder.Configuration["urls"]
                    ?? "http://127.0.0.1:5180";
builder.WebHost.UseUrls(configuredUrl);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton<DuelHostService>();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapDuelEndpoints();

app.Run();

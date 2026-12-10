using System.Text.Json.Serialization;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;
using JarSystem.V3.Web;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5080");
builder.Services.AddSingleton<V3SessionDispatcher>();
builder.Services.AddSingleton<WorldSimulationRunner>();
builder.Services.AddHostedService<WorldSimulationRunner>(serviceProvider => serviceProvider.GetRequiredService<WorldSimulationRunner>());
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapV3WorldEndpoints();
app.MapV3SupplyEndpoints();
app.MapV3SimulationEndpoints();
app.MapV3WorkbenchResourceEndpoints();
app.MapV3ExecutionEndpoints();

app.Run();

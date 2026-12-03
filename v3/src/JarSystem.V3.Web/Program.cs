using System.Text.Json;
using JarSystem.V3.Web;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5080");
builder.Services.AddSingleton<PresetStore>();
builder.Services.AddSingleton<GameSession>();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/state", (GameSession session) => session.State());
app.MapGet("/api/catalog", () => SandboxCatalog.Catalog);
app.MapPost("/api/catalog/scenarios/{id}", (string id, GameSession session) =>
    Api(() => session.ApplyScenario(id)));
app.MapPost("/api/tick", (GameSession session) =>
{
    session.Tick();
    return session.StateDelta();
});
app.MapPost("/api/select/{index:int}", (int index, GameSession session) =>
{
    var ok = session.Select(index);
    return new SelectResult(ok, session.StateDelta());
});
app.MapPost("/api/reset", (GameSession session) =>
{
    session.Reset();
    return session.State();
});
app.MapPost("/api/world", (WorldConfigDto config, GameSession session) =>
    Api(() => session.ApplyWorld(config)));
app.MapPost("/api/orders", (OrderConfigDto config, GameSession session) =>
    Api(() => session.CreateOrder(config)));
app.MapDelete("/api/orders/{index:int}", (int index, GameSession session) =>
    Api(() => session.RemoveOrder(index)));
app.MapPost("/api/place", (PlaceRequest request, GameSession session) =>
    Api(() =>
    {
        session.Place(request.Zone, request.Shape, request.Liquid, request.Count);
        return session.StateDelta();
    }));
app.MapPost("/api/remove", (RemoveJarRequest request, GameSession session) =>
    Api(() =>
    {
        session.RemoveJar(request.Zone, request.Index);
        return session.StateDelta();
    }));
app.MapPost("/api/presets", (SavePresetRequest request, GameSession session) =>
    Api(() => session.SavePreset(request.Name)));
app.MapPost("/api/presets/{name}/load", (string name, GameSession session) =>
    Api(() => session.LoadPreset(name)));
app.MapDelete("/api/presets/{name}", (string name, GameSession session) =>
    Api(() => session.DeletePreset(name)));
app.MapGet("/api/history", (GameSession session) => session.State().History);
app.MapPost("/api/history/clear", (GameSession session) =>
    Api(() => session.ClearHistory()));
app.MapDelete("/api/history/{index:int}", (int index, GameSession session) =>
    Api(() => session.DeleteHistory(index)));

app.Run();

static IResult Api(Func<StateDto> action)
{
    try
    {
        return Results.Ok(action());
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FileNotFoundException or JsonException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}

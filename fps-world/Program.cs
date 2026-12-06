using FpsWorld;

if (args.Any(argument => argument == "--self-test"))
{
    SmokeTest.Run();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5090");
builder.Services.AddSingleton<GameSession>();

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/state", (GameSession session) => session.State());
app.MapPost("/api/tick", (GameSession session) => session.Tick());
app.MapPost("/api/reset", (GameSession session) =>
{
    session.Reset();
    return session.State();
});
app.MapPost("/api/skills/{id}/start", (string id, SkillTargetDto target, GameSession session) =>
{
    var result = session.StartSkill(id, target.X, target.Y, target.OriginX, target.OriginY);
    return result.Started
        ? Results.Ok(result.State)
        : Results.Conflict(new { error = result.Message, state = result.State });
});
app.MapPost("/api/workbenches/{slotId}/detach", (string slotId, GameSession session) =>
{
    var result = session.DetachWorkbench(slotId);
    return result.Accepted
        ? Results.Ok(result.State)
        : Results.Conflict(new { error = result.Message, state = result.State });
});
app.MapPost("/api/workbenches/{slotId}/attach", (string slotId, WorkbenchAttachDto request, GameSession session) =>
{
    var result = session.AttachWorkbench(slotId, request.WorkbenchId);
    return result.Accepted
        ? Results.Ok(result.State)
        : Results.Conflict(new { error = result.Message, state = result.State });
});

app.Run();

public sealed record WorkbenchAttachDto(string WorkbenchId);

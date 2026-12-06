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
app.MapPost("/api/launch", (LoadoutRequest request, GameSession session) =>
{
    try { return (IResult)Results.Ok(session.Launch(request)); }
    catch (ArgumentException error) { return (IResult)Results.BadRequest(new { error = error.Message, state = session.State() }); }
    catch (InvalidOperationException error) { return (IResult)Results.Conflict(new { error = error.Message, state = session.State() }); }
});
app.MapPost("/api/tick", (TickRequest? request, GameSession session) => session.Tick(request?.CombatKills ?? 0));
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

app.MapPost("/api/resources/jars/transfer", (ResourceJarTransferDto request, GameSession session) =>
{
    var result = session.TransferJarToWorkbench(request.ResourceIndex, request.SlotId, request.ExpectedType);
    return result.Accepted
        ? Results.Ok(result.State)
        : Results.Conflict(new { error = result.Message, state = result.State });
});
app.MapPost("/api/resources/liquid/transfer", (ResourceLiquidTransferDto request, GameSession session) =>
{
    var result = session.TransferLiquidToWorkbench(request.SlotId, request.LiquidType);
    return result.Accepted
        ? Results.Ok(result.State)
        : Results.Conflict(new { error = result.Message, state = result.State });
});

app.Run();

public sealed record TickRequest(int CombatKills = 0);
public sealed record WorkbenchAttachDto(string WorkbenchId);
public sealed record ResourceJarTransferDto(int ResourceIndex, string SlotId, string ExpectedType);
public sealed record ResourceLiquidTransferDto(string SlotId, string LiquidType);

using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;

namespace AtbDuel.Web;

/// <summary>Web 宿主路由：只转发到 DuelHostService，不包含规则判定。</summary>
internal static class DuelEndpoints
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static void MapDuelEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/meta", (DuelHostService host) => Results.Ok(host.GetMeta()));

        api.MapPost("/session/new", async (HttpRequest http, DuelHostService host) =>
        {
            NewSessionRequest? request = null;
            if (http.ContentLength is > 0 || http.Headers.TransferEncoding.Count > 0)
            {
                try
                {
                    request = await JsonSerializer.DeserializeAsync<NewSessionRequest>(
                        http.Body,
                        RequestJsonOptions,
                        http.HttpContext.RequestAborted);
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new { error = "请求 JSON 无效。" });
                }
            }

            return Results.Ok(host.NewSession(request?.Seed));
        });

        api.MapGet("/snapshot", (string? viewer, DuelHostService host) =>
        {
            if (!TryParseViewer(viewer, out var side))
                return Results.BadRequest(new { error = "viewer 必须为 0 或 1（也接受 Player0 / Player1）。" });
            return Results.Ok(host.GetSnapshot(side));
        });

        api.MapGet("/events", (string? viewer, long? after, DuelHostService host) =>
        {
            if (!TryParseViewer(viewer, out var side))
                return Results.BadRequest(new { error = "viewer 必须为 0 或 1（也接受 Player0 / Player1）。" });
            return Results.Ok(host.GetEvents(side, after ?? 0));
        });

        api.MapPost("/setup", (SetupRequest request, DuelHostService host) =>
            Results.Ok(host.SubmitSetup(request.Side, request.Submission)));

        api.MapPost("/battle/start", (DuelHostService host) =>
            Results.Ok(host.BeginBattle()));

        api.MapPost("/tick", (DuelHostService host) =>
            Results.Ok(host.AdvanceTick()));

        api.MapPost("/plan/preview", (PlanRequest request, DuelHostService host) =>
            Results.Ok(host.PreviewPlan(request.Side, request.Plan)));

        api.MapPost("/plan", (PlanRequest request, DuelHostService host) =>
            Results.Ok(host.SubmitPlan(request.Side, request.Plan)));

        api.MapGet("/replay", (DuelHostService host) => Results.Ok(host.ExportReplay()));

        api.MapPost("/replay", (DuelReplay replay, DuelHostService host) =>
        {
            if (!host.ImportReplay(replay, out var errors))
                return Results.BadRequest(new ReplayImportResult(false, errors));
            return Results.Ok(new ReplayImportResult(true, Array.Empty<DuelError>()));
        });
    }

    private static bool TryParseViewer(string? raw, out DuelSide side)
    {
        side = DuelSide.Player0;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        if (raw == "0" || raw.Equals("Player0", StringComparison.OrdinalIgnoreCase))
        {
            side = DuelSide.Player0;
            return true;
        }

        if (raw == "1" || raw.Equals("Player1", StringComparison.OrdinalIgnoreCase))
        {
            side = DuelSide.Player1;
            return true;
        }

        return false;
    }
}

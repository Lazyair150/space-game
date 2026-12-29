using AtbDuel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AtbDuel.Host;

/// <summary>
/// 注册本地 Host 的 HTTP API 端点。路由层负责请求形状校验和 HTTP 状态映射；
/// 领域规则、席位权限、Revision 与状态变更仍由 Host 服务和 Authority 裁决。
/// </summary>
internal static class HostApiEndpoints
{
    public static void MapHostApiEndpoints(this WebApplication app)
    {
        // 统一异常映射：请求契约 400、业务冲突 409、未知异常 500 并记录日志。
        IResult Execute(Func<IResult> operation)
        {
            try
            {
                return operation();
            }
            catch (Exception exception)
            {
                return HostApiErrorMapper.Map(exception, app.Logger);
            }
        }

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

            return Execute(() => Results.Ok(host.GetSpectatorState()));
        });

        app.MapGet("/api/replay", (LocalDuelLoop host) =>
        {
            return Execute(() => Results.Ok(host.ExportReadOnlyReplay()));
        });

        app.MapPost("/api/new", (HostNewGameRequest? request, LocalDuelLoop host) =>
            Results.Ok(host.Reset(request?.Seed)));

        app.MapPost("/api/handoff", (LocalDuelLoop host) => Results.Ok(host.Handoff()));

        app.MapGet("/api/session/export", (LocalDuelLoop host) =>
        {
            return Execute(() => Results.Ok(host.ExportTranscript()));
        });

        app.MapPost("/api/session/import", (HostTranscriptDto? transcript, LocalDuelLoop host) =>
        {
            if (transcript is null)
            {
                return Results.BadRequest(new { error = "Transcript body is required." });
            }

            return Execute(() => Results.Ok(host.ImportTranscript(transcript)));
        });

        app.MapPost("/api/intent", (HostIntentRequest request, LocalDuelLoop host) =>
        {
            if (request is null)
            {
                return Results.BadRequest(new { error = "Intent request body is required." });
            }

            return Execute(() => Results.Ok(host.Submit(request)));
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

            return Execute(() => Results.Ok(host.ApplyDraft(request)));
        });

        app.MapPost("/api/collection/create", (HostCharacterCreateRequest request, LocalDuelLoop host) =>
        {
            if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.RoleId))
                return Results.BadRequest(new { error = "Revision and role template ID are required to create a character." });

            return Execute(() => Results.Ok(host.CreateCharacter(request)));
        });

        app.MapPost("/api/collection/profile", (HostCharacterProfileUpdateRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.CharacterInstanceId)
                || request.Profile is null)
                return Results.BadRequest(new { error = "Revision, character individual ID and profile are required." });

            return Execute(() => Results.Ok(host.UpdateCharacterProfile(request)));
        });

        app.MapPost("/api/collection/weapon/create", (HostWeaponInstanceCreateRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.DefinitionId))
                return Results.BadRequest(new { error = "Revision and weapon definition ID are required." });

            return Execute(() => Results.Ok(host.CreateWeaponInstance(request)));
        });


        app.MapPost("/api/collection/weapon/profile", (HostWeaponProfileUpdateRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.WeaponInstanceId)
                || request.Profile is null)
                return Results.BadRequest(new { error = "Revision, weapon instance ID and profile are required." });

            return Execute(() => Results.Ok(host.UpdateWeaponProfile(request)));
        });

        app.MapPost("/api/collection/weapon/delete", (HostWeaponInstanceDeleteRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.WeaponInstanceId))
                return Results.BadRequest(new { error = "Revision and weapon instance ID are required." });

            return Execute(() => Results.Ok(host.DeleteWeaponInstance(request)));
        });

        app.MapPost("/api/collection/armor/create", (HostArmorInstanceCreateRequest request, LocalDuelLoop host) =>
        {
            if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.DefinitionId))
                return Results.BadRequest(new { error = "Revision and armor definition ID are required." });
            return Execute(() => Results.Ok(host.CreateArmorInstance(request)));
        });

        app.MapPost("/api/collection/armor/profile", (HostArmorProfileUpdateRequest request, LocalDuelLoop host) =>
        {
            if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.ArmorInstanceId) || request.Profile is null)
                return Results.BadRequest(new { error = "Revision, armor instance ID and profile are required." });
            return Execute(() => Results.Ok(host.UpdateArmorProfile(request)));
        });

        app.MapPost("/api/collection/armor/delete", (HostArmorInstanceDeleteRequest request, LocalDuelLoop host) =>
        {
            if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.ArmorInstanceId))
                return Results.BadRequest(new { error = "Revision and armor instance ID are required." });
            return Execute(() => Results.Ok(host.DeleteArmorInstance(request)));
        });

        app.MapPost("/api/collection/skill/create", (HostSkillInstanceCreateRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.DefinitionId))
                return Results.BadRequest(new { error = "Revision and skill definition ID are required." });

            return Execute(() => Results.Ok(host.CreateSkillInstance(request)));
        });

        app.MapPost("/api/collection/skill/delete", (HostSkillInstanceDeleteRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.SkillInstanceId))
                return Results.BadRequest(new { error = "Revision and skill instance ID are required." });

            return Execute(() => Results.Ok(host.DeleteSkillInstance(request)));
        });

        app.MapPost("/api/collection/skill/transfer", (HostSkillInstanceTransferRequest request, LocalDuelLoop host) =>
        {
            if (request is null
                || request.Revision is null
                || string.IsNullOrWhiteSpace(request.SourceCharacterInstanceId)
                || string.IsNullOrWhiteSpace(request.TargetCharacterInstanceId)
                || string.IsNullOrWhiteSpace(request.SkillInstanceId))
                return Results.BadRequest(new { error = "Revision, source/target character IDs and skill instance ID are required." });

            return Execute(() => Results.Ok(host.TransferSkillInstance(request)));
        });

        app.MapPost("/api/collection/transfer", (HostCharacterTransferRequest request, LocalDuelLoop host) =>
        {
            if (request is null || request.Revision is null || string.IsNullOrWhiteSpace(request.CharacterInstanceId))
                return Results.BadRequest(new { error = "Revision and character individual ID are required." });

            return Execute(() => Results.Ok(host.TransferCharacter(request)));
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

            return Execute(() => Results.Ok(host.ApplyConcepts(request)));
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

            return Execute(() => Results.Ok(host.ApplyPreparation(request)));
        });
    }
}

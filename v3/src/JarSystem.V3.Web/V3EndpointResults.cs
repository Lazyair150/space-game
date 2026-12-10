using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3EndpointResults
{
    internal static IResult Command(V3SessionDispatcher host, Func<V3WorldSession, V3CommandResult> command) =>
        host.Invoke<IResult>(session =>
        {
            var result = command(session);
            if (!result.Accepted) return CommandFailure(result);
            return Results.Ok(new { result, snapshot = session.CaptureSnapshot() });
        });

    internal static IResult CommandFailure(V3CommandResult result) => result.ErrorCode switch
    {
        V3ErrorCode.InvalidArgument => Results.BadRequest(new { result }),
        V3ErrorCode.NotFound => Results.NotFound(new { result }),
        V3ErrorCode.InternalError or V3ErrorCode.WorldFaulted => Results.StatusCode(StatusCodes.Status500InternalServerError),
        _ => Results.Conflict(new { result })
    };
}

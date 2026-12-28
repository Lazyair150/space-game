using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace AtbDuel.Host;

/// <summary>
/// Host API 的集中错误映射。路由层只负责把异常翻译成 HTTP 状态与响应体，
/// 不在每个端点里重复一套 catch 链，也不把「未知异常」伪装成业务冲突。
///
/// 映射规则：
/// - <see cref="HostRequestException"/> / <see cref="ArgumentException"/>：请求契约错误 → 400
/// - <see cref="HostConflictException"/>：业务冲突（阶段、席位归属、库存状态）→ 409
/// - <see cref="InvalidOperationException"/>：Authority 与会话层遗留的业务冲突 → 409
/// - 其他异常：实现缺陷或环境故障 → 500，并记录日志
/// </summary>
internal static class HostApiErrorMapper
{
    /// <summary>异常类型 → HTTP 状态码。单独暴露，便于对映射规则直接做单元测试。</summary>
    public static int StatusCodeFor(Exception exception) => exception switch
    {
        HostRequestException => StatusCodes.Status400BadRequest,
        ArgumentException => StatusCodes.Status400BadRequest,
        HostConflictException => StatusCodes.Status409Conflict,
        InvalidOperationException => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status500InternalServerError,
    };

    public static IResult Map(Exception exception, ILogger logger)
    {
        var status = StatusCodeFor(exception);
        if (status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception while serving a host API request.");
            return Results.Json(
                new { error = "An unexpected host error occurred." },
                statusCode: status);
        }

        return status == StatusCodes.Status400BadRequest
            ? Results.BadRequest(new { error = exception.Message })
            : Results.Conflict(new { error = exception.Message });
    }
}

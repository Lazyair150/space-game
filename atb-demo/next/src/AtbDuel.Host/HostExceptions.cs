namespace AtbDuel.Host;

/// <summary>
/// 业务冲突：请求本身合法，但与当前会话阶段、席位归属或库存状态冲突。
/// 这是「可解释、可重试或需用户改操作」的结果，映射为 HTTP 409。
/// 与之相对，未知异常表示实现缺陷或环境故障，映射为 HTTP 500 并记录。
/// </summary>
internal sealed class HostConflictException : Exception
{
    public HostConflictException(string message)
        : base(message)
    {
    }

    public HostConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// 请求契约错误：缺少必填参数、参数类型或取值不符合端点契约。
/// 映射为 HTTP 400；它表示客户端请求有误，而不是服务端状态冲突。
/// </summary>
internal sealed class HostRequestException : Exception
{
    public HostRequestException(string message)
        : base(message)
    {
    }

    public HostRequestException(string message, string parameterName)
        : base(message)
    {
        ParameterName = parameterName;
    }

    public HostRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>出错的请求参数名，便于定位契约错误。</summary>
    public string? ParameterName { get; }
}

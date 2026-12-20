namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>世界命令被拒绝的结构化原因；成功时使用 <see cref="None"/>。</summary>
internal enum WorldCommandRejection
{
    None,
    NotOwner,
    InvalidArgument,
    InvalidState,
    WorldSealed,
    ReentrantMutation,
    Capacity,
    InvariantViolation,
    /// <summary>提交在修改/身份/应用阶段遇到程序异常；World 进入故障状态，不能再接受普通提交。</summary>
    CommitFaulted,
}

/// <summary>
/// 世界命令的结构化结果。正常拒绝与异常路径分离：调用方可以直接读取原因，
/// 也可以直接当 bool 用（<see cref="Accepted"/> 的隐式转换）。
/// </summary>
internal readonly record struct WorldCommandResult(
    bool Accepted,
    WorldCommandRejection Rejection,
    string? Message,
    SlotRejectionCode? SlotCode = null,
    long? MovementRegistrationId = null,
    int? MovementChannelPosition = null)
{
    public bool Rejected => !Accepted;

    public static WorldCommandResult Success() => new(true, WorldCommandRejection.None, null);

    /// <summary>宿主跨区命令已登记进移动通道；实际移动在后续 tick 发生（ADR-0016 Q2）。</summary>
    public static WorldCommandResult Registered(long registrationId, int position) =>
        new(true, WorldCommandRejection.None, null, null, registrationId, position);

    public static WorldCommandResult Reject(
        WorldCommandRejection rejection,
        string message,
        SlotRejectionCode? slotCode = null)
    {
        if (rejection == WorldCommandRejection.None)
        {
            throw new ArgumentOutOfRangeException(nameof(rejection), "拒绝原因不能是 None。");
        }

        return new WorldCommandResult(false, rejection, message, slotCode);
    }

    public static implicit operator bool(WorldCommandResult result) => result.Accepted;

    public static bool operator !(WorldCommandResult result) => !result.Accepted;
}

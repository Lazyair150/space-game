namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>工作台槽位的装配状态。槽位永久存在，Workbench 可装配/卸载。</summary>
internal enum SlotState
{
    /// <summary>槽位没有 Workbench；该槽位关闭。</summary>
    Empty,

    /// <summary>槽位持有一个 Workbench，归属与接线完整。</summary>
    Occupied,

    /// <summary>该区不是工作台槽位（资源区/订单区等普通区域），不参与装配。</summary>
    NotWorkbenchSlot,
}

/// <summary>槽位装配/卸载的结构化拒绝原因；不引入外部身份。</summary>
internal enum SlotRejectionCode
{
    None,
    SlotNotSlot,
    SlotOccupied,
    SlotEmpty,
    WorkbenchAlreadyOwned,
    DuplicateIdentity,
    QueueNotEmpty,
    PendingResults,
    Reservations,
    LockedJars,
    ActiveExecution,
    WorldNotSealed,
    WorldFaulted,
    InvalidArgument,
}

/// <summary>槽位原语的只读复核结果；不携带世界变更。</summary>
internal readonly record struct SlotCheck(bool Accepted, SlotRejectionCode Code, string? Reason)
{
    public static SlotCheck Accept() => new(true, SlotRejectionCode.None, null);

    public static SlotCheck Reject(SlotRejectionCode code, string reason) =>
        new(false, code, reason);
}

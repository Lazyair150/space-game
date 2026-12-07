namespace JarSystem.V3.Core.Solving;

/// <summary>
/// 订单在工作区里的生命周期状态。
/// 这是订单领域的显示/查询状态，不是执行器内部状态；执行器内部状态仍由 <see cref="ExecutionState"/> 表示。
/// </summary>
public enum OrderStatus
{
    /// <summary>订单当前不可满足。</summary>
    Infeasible,

    /// <summary>执行实例已锁定资源，尚未执行第一步。</summary>
    Locked,

    /// <summary>执行实例正在执行（放闸/工作台操作/交付）。</summary>
    Active,

    /// <summary>执行实例的当前步骤在等待工作台队列。</summary>
    Waiting,

    /// <summary>订单已创建，尚未开始执行。</summary>
    Created,

    /// <summary>订单需求已交付。</summary>
    Delivery,

    /// <summary>订单执行已中止。</summary>
    Aborted,

    /// <summary>执行因世界规则或前置条件失败，资源停在半成品态。</summary>
    Failed,
}

/// <summary>
/// 把订单的可见性（是否可行）与执行实例状态映射成订单状态。
/// </summary>
public static class OrderStatusMapper
{
    public static string Text(OrderStatus status) => status switch
    {
        OrderStatus.Infeasible => "失败：订单不可满足",
        OrderStatus.Locked => "已锁定资源，待执行",
        OrderStatus.Active => "执行中",
        OrderStatus.Waiting => "等待执行（资源被其它执行占用）",
        OrderStatus.Created => "已创建",
        OrderStatus.Delivery => "已交付",
        OrderStatus.Aborted => "已中止",
        OrderStatus.Failed => "失败：执行未完成",
        _ => status.ToString(),
    };

    public static OrderStatus Map(
        bool feasible,
        bool hasExecution,
        ExecutionState? executionState,
        bool blockedByOtherExecution = false)
    {
        if (!hasExecution || executionState is null)
        {
            if (feasible)
            {
                return OrderStatus.Created;
            }

            // 资源被其它执行实例暂时锁住时，订单不是“结构上不可满足”，而是等待。
            return blockedByOtherExecution ? OrderStatus.Waiting : OrderStatus.Infeasible;
        }

        return executionState.Value switch
        {
            ExecutionState.Created or ExecutionState.Locked => OrderStatus.Locked,
            ExecutionState.WaitingBench => OrderStatus.Waiting,
            ExecutionState.Ready or ExecutionState.Operating or ExecutionState.Gate => OrderStatus.Active,
            ExecutionState.Delivered => OrderStatus.Delivery,
            ExecutionState.Aborted => OrderStatus.Aborted,
            ExecutionState.Failed => OrderStatus.Failed,
            _ => OrderStatus.Active,
        };
    }
}

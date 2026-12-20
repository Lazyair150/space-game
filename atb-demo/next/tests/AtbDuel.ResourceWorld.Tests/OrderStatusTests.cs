using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class OrderStatusTests
{
    [Fact]
    public void MapsOrderWithoutExecution()
    {
        Assert.Equal(OrderStatus.Created, OrderStatusMapper.Map(true, false, null));
        Assert.Equal(OrderStatus.Infeasible, OrderStatusMapper.Map(false, false, null));
        Assert.Equal(OrderStatus.Waiting, OrderStatusMapper.Map(false, false, null, blockedByOtherExecution: true));
        Assert.Equal("已创建", OrderStatusMapper.Text(OrderStatus.Created));
        Assert.Equal("失败：订单不可满足", OrderStatusMapper.Text(OrderStatus.Infeasible));
    }

    [Fact]
    public void MapsExecutionLifecycle()
    {
        Assert.Equal(OrderStatus.Locked, OrderStatusMapper.Map(true, true, ExecutionState.Locked));
        Assert.Equal(OrderStatus.Waiting, OrderStatusMapper.Map(true, true, ExecutionState.WaitingBench));
        Assert.Equal(OrderStatus.Active, OrderStatusMapper.Map(true, true, ExecutionState.Operating));
        Assert.Equal(OrderStatus.Delivery, OrderStatusMapper.Map(true, true, ExecutionState.Delivered));
        Assert.Equal(OrderStatus.Aborted, OrderStatusMapper.Map(true, true, ExecutionState.Aborted));
        Assert.Equal(OrderStatus.Failed, OrderStatusMapper.Map(true, true, ExecutionState.Failed));
    }
}

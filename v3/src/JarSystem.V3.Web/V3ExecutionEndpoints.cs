using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3ExecutionEndpoints
{
    internal static void MapV3ExecutionEndpoints(this WebApplication app)
    {
        var logger = app.Logger;
        app.MapPost("/api/orders/preview", (OrderRequest request, V3SessionDispatcher host) =>
        {
            V3OrderRequest contract;
            try { contract = request.ToContract(); }
            catch (Exception exception) when (exception is ArgumentException or OverflowException) { return Results.BadRequest(new { error = exception.Message }); }
        
            return Results.Ok(host.Invoke(session => session.PreviewOrder(contract)));
        });
        
        app.MapPost("/api/orders/preview-batch", (OrderBatchPreviewRequest request, V3SessionDispatcher host) =>
            host.Invoke<IResult>(session =>
            {
                if (request is null || request.Orders is null || request.Orders.Count == 0)
                    return Results.BadRequest(new { error = "批量订单列表不能为空。" });
                if (!V3HostLimits.IsValidPreviewBatchOrderCount(request.Orders.Count))
                    return Results.BadRequest(new { error = $"批量订单数量必须在 1 到 {V3HostLimits.MaxPreviewBatchOrders} 之间，请分批预览。" });
                if (request.Orders.Any(item => item is null || string.IsNullOrWhiteSpace(item.OrderId) || item.Request is null))
                    return Results.BadRequest(new { error = "每个批量订单都必须包含 OrderId 和 Request。" });
                var orderIds = new HashSet<string>(StringComparer.Ordinal);
                if (request.Orders.Any(item => !orderIds.Add(item.OrderId)))
                    return Results.BadRequest(new { error = "批量订单的 OrderId 必须唯一。" });
        
                // 每张订单独立 Preview。输入错误附着到对应订单；程序异常只写服务端日志，
                // 不泄漏异常类型/内部消息，也不把程序异常伪装成业务不可行。
                var results = new List<object>(request.Orders.Count);
                foreach (var item in request.Orders)
                {
                    V3OrderRequest contract;
                    try
                    {
                        contract = item.Request.ToContract();
                    }
                    catch (Exception exception) when (exception is ArgumentException or OverflowException)
                    {
                        results.Add(new
                        {
                            orderId = item.OrderId,
                            name = item.Name,
                            preview = (object?)null,
                            error = exception.Message
                        });
                        continue;
                    }
        
                    try
                    {
                        results.Add(new
                        {
                            orderId = item.OrderId,
                            name = item.Name,
                            preview = session.PreviewOrder(contract),
                            error = (string?)null
                        });
                    }
                    catch (Exception exception)
                    {
                        logger.LogError(exception, "订单批量 Preview 发生程序异常，OrderId={OrderId}", item.OrderId);
                        results.Add(new
                        {
                            orderId = item.OrderId,
                            name = item.Name,
                            preview = (object?)null,
                            error = "订单预览发生内部错误，请查看服务端日志。"
                        });
                    }
                }
        
                var snapshot = session.CaptureSnapshot();
                return Results.Ok(new
                {
                    worldVersion = snapshot.Version,
                    sessionRevision = snapshot.SessionRevision,
                    results
                });
            }));
        
        app.MapPost("/api/orders/start", (OrderRequest request, V3SessionDispatcher host) =>
        {
            V3OrderRequest contract;
            try { contract = request.ToContract(); }
            catch (Exception exception) when (exception is ArgumentException or OverflowException) { return Results.BadRequest(new { error = exception.Message }); }
        
            return host.Invoke<IResult>(session =>
            {
                var result = session.StartOrder(contract, out var handle);
                if (!result.Accepted) return V3EndpointResults.CommandFailure(result);
                return Results.Ok(new { result, executionHandle = handle, snapshot = session.CaptureSnapshot() });
            });
        });
        
        app.MapGet("/api/observations/executions", (int? maxCount, V3SessionDispatcher host) =>
        {
            var count = maxCount ?? 20;
            if (count is < 1 or > 20)
            {
                IResult badRequest = Results.BadRequest(new { error = "maxCount 必须在 1 到 20 之间。" });
                return badRequest;
            }
        
            IResult response = Results.Ok(host.InvokeState((session, supply, worldOptions) =>
            {
                // Snapshot and selected Execution event streams are captured in one owner-thread call.
                var world = session.CaptureSnapshot();
                var executions = world.Executions
                    .Reverse()
                    .Take(count)
                    .Select(execution => new
                    {
                        execution,
                        events = session.GetExecutionEvents(execution.Handle)
                    })
                    .ToArray();
        
                return new
                {
                    world,
                    supply = supply.Snapshot(),
                    sourceLedger = supply.GetSourceLedger(world),
                    worldOptions,
                    executions
                };
            }));
            return response;
        });
        
        app.MapGet("/api/executions/{handle}", (Guid handle, V3SessionDispatcher host) =>
            host.Invoke<IResult>(session =>
            {
                var key = new V3ExecutionHandle(handle);
                if (!session.TryGetExecution(key, out var snapshot))
                    return Results.NotFound(new { error = "ExecutionHandle 不存在。" });
                return Results.Ok(new { snapshot, events = session.GetExecutionEvents(key) });
            }));
        
        app.MapPost("/api/executions/{handle}/abort", (Guid handle, AbortExecutionRequest request, V3SessionDispatcher host) =>
            V3EndpointResults.Command(host, session => session.AbortExecution(new V3ExecutionHandle(handle), request.Reason)));
        
        app.MapPost("/api/scheduler/tick", (V3SessionDispatcher host) =>
            host.Invoke(session => new { tick = session.AdvanceTick(), snapshot = session.CaptureSnapshot() }));
        
        app.MapPost("/api/scheduler/ticks/{count:int}", (int count, V3SessionDispatcher host) =>
        {
            if (!V3HostLimits.IsValidSchedulerTickCount(count))
                return Results.BadRequest(new { error = $"count 必须在 1 到 {V3HostLimits.MaxSchedulerTicks} 之间。" });
            var result = host.Invoke(session => new { ticks = session.AdvanceTicks(count), snapshot = session.CaptureSnapshot() });
            return Results.Ok(result);
        });
        
        app.MapPost("/api/scheduler/run-until-idle", (RunSchedulerRequest request, V3SessionDispatcher host) =>
        {
            if (!V3HostLimits.IsValidRunUntilIdleMaxTicks(request.MaxTicks))
                return Results.BadRequest(new { error = $"MaxTicks 必须在 1 到 {V3HostLimits.MaxRunUntilIdleTicks} 之间。" });
            return Results.Ok(host.Invoke(session => new { run = session.RunUntilIdle(request.MaxTicks), snapshot = session.CaptureSnapshot() }));
        });
    }
}

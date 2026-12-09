using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;
using JarSystem.V3.Web;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5080");
builder.Services.AddSingleton<V3SessionDispatcher>();
builder.Services.AddSingleton<WorldSimulationRunner>();
builder.Services.AddHostedService<WorldSimulationRunner>(serviceProvider => serviceProvider.GetRequiredService<WorldSimulationRunner>());
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/meta", () => new
{
    apiVersion = V3WorldSession.ApiVersion,
    host = "JarSystem.V3.Web",
    runtimeBoundary = "Contracts + Runtime",
    schedulerMode = "explicit",
    capabilities = new[]
    {
        "world.snapshot", "world.recreate", "resource.zone.bootstrapOptions", "workbench.create", "workbench.attach", "workbench.detach",
        "resource.jar.add", "resource.jar.remove", "resource.jar.transfer",
        "resource.liquid.add", "resource.liquid.remove", "resource.liquid.transfer",
        "order.preview", "order.previewBatch", "order.start", "execution.abort", "execution.inspect",
        "scheduler.advanceTick", "scheduler.advanceTicks", "scheduler.runUntilIdle",
        "supply.advanceCycle", "supply.pause", "supply.rate", "supply.producer.create", "supply.producer.update", "supply.producer.delete", "simulation.runner.status", "simulation.runner.start", "simulation.runner.stop", "observer.commits", "observer.executionEvents", "observer.diagnostics"
    },
    unavailable = new[]
    {
        "inventory-independent full RuleSpace enumeration",
        "standalone continuous Monitor API",
        "World rollback / event-sourced restore"
    }
});

app.MapGet("/api/world", (V3SessionDispatcher host) =>
    host.Invoke(session => session.CaptureSnapshot()));

app.MapGet("/api/state", (V3SessionDispatcher host) =>
    host.InvokeSupply((session, supply) =>
    {
        var snapshot = session.CaptureSnapshot();
        return new
        {
            world = snapshot,
            supply = supply.Snapshot(),
            sourceLedger = supply.GetSourceLedger(snapshot)
        };
    }));

app.MapPost("/api/world/recreate", (V3WorldOptions options, V3SessionDispatcher host) =>
{
    try
    {
        return Results.Ok(new { snapshot = host.RecreateWorld(options) });
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapGet("/api/diagnostics", (V3SessionDispatcher host) =>
    host.Invoke(session => new
    {
        apiVersion = V3WorldSession.ApiVersion,
        lastCommitId = session.LastCommitId,
        observerErrors = session.ObserverErrors,
        snapshot = session.CaptureSnapshot()
    }));

app.MapGet("/api/commits", (long? afterCommitId, int? maxCount, V3SessionDispatcher host) =>
    host.Invoke(session => new
    {
        lastCommitId = session.LastCommitId,
        records = session.GetCommits(afterCommitId ?? 0, Math.Clamp(maxCount ?? 128, 1, 256))
    }));

app.MapGet("/api/supply", (V3SessionDispatcher host) =>
    host.InvokeSupply((_, supply) => supply.Snapshot()));

app.MapGet("/api/resources/source-ledger", (V3SessionDispatcher host) =>
    host.InvokeSupply((session, supply) => supply.GetSourceLedger(session.CaptureSnapshot())));

app.MapPost("/api/supply/cycle", (V3SessionDispatcher host) =>
    host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session)));

app.MapGet("/api/simulation/runner", (WorldSimulationRunner runner) => runner.Snapshot());

app.MapPost("/api/simulation/runner/start", (SimulationRunnerStartRequest request, WorldSimulationRunner runner) =>
{
    try { return Results.Ok(runner.Start(request.IntervalMilliseconds)); }
    catch (ArgumentOutOfRangeException exception) { return Results.BadRequest(new { error = exception.Message }); }
});

app.MapPost("/api/simulation/runner/stop", (WorldSimulationRunner runner) =>
    Results.Ok(runner.Stop()));

app.MapPost("/api/simulation/cycle", (V3SessionDispatcher host) =>
    host.InvokeSupply((session, supply) =>
    {
        var supplyState = supply.AdvanceSimulationCycle(session);
        return new { supply = supplyState, world = session.CaptureSnapshot() };
    }));

app.MapPost("/api/simulation/cycles/{count:int}", (int count, V3SessionDispatcher host) =>
{
    if (count is <= 0 or > 10000)
        return Results.BadRequest(new { error = "count 必须在 1 到 10000 之间。" });

    return Results.Ok(host.InvokeSupply((session, supply) =>
    {
        var completed = new List<object>(count);
        for (var index = 0; index < count; index++)
        {
            var supplyState = supply.AdvanceSupplyCycle(session);
            var tick = session.AdvanceTick();
            completed.Add(new
            {
                cycle = supplyState.SimulationCycle,
                tick,
                worldVersion = session.CaptureSnapshot().Version
            });
        }

        return new
        {
            requestedCycles = count,
            completedCycles = completed.Count,
            cycles = completed,
            supply = supply.Snapshot(),
            world = session.CaptureSnapshot()
        };
    }));
});

app.MapPost("/api/supply/producers/jar", (CreateJarProducerRequest request, V3SessionDispatcher host) =>
{
    try
    {
        return Results.Ok(host.InvokeSupply((_, supply) => supply.CreateJarProducer(
            request.Shape, request.Liquid, request.UnitsPerInterval, request.IntervalCycles,
            request.BufferCapacity, request.DeliveryRate)));
    }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
});

app.MapPost("/api/supply/producers/liquid", (CreateLiquidProducerRequest request, V3SessionDispatcher host) =>
{
    try
    {
        return Results.Ok(host.InvokeSupply((_, supply) => supply.CreateLiquidProducer(
            request.Liquid, request.UnitsPerInterval, request.IntervalCycles,
            request.BufferCapacity, request.DeliveryRate)));
    }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
});

app.MapPut("/api/supply/producers/{id}", (string id, UpdateProducerRequest request, V3SessionDispatcher host) =>
{
    try
    {
        return Results.Ok(host.InvokeSupply((_, supply) => supply.UpdateProducer(
            id, request.Shape, request.Liquid, request.UnitsPerInterval, request.IntervalCycles,
            request.BufferCapacity, request.DeliveryRate)));
    }
    catch (SupplyProducerNotFoundException exception) { return Results.NotFound(new { error = exception.Message }); }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
});

app.MapDelete("/api/supply/producers/{id}", (string id, V3SessionDispatcher host) =>
{
    try
    {
        host.InvokeSupply((_, supply) => { supply.DeleteProducer(id); return true; });
        return Results.NoContent();
    }
    catch (ArgumentException exception) { return Results.NotFound(new { error = exception.Message }); }
    catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
});

app.MapPost("/api/supply/producers/{id}/pause", (string id, SetProducerPauseRequest request, V3SessionDispatcher host) =>
{
    try { return host.InvokeSupply((_, supply) => Results.Ok(supply.SetPaused(id, request.Paused))); }
    catch (ArgumentOutOfRangeException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (ArgumentException exception) { return Results.NotFound(new { error = exception.Message }); }
});

app.MapPost("/api/supply/producers/{id}/rate", (string id, SetProducerRateRequest request, V3SessionDispatcher host) =>
{
    try { return host.InvokeSupply((_, supply) => Results.Ok(supply.SetRate(id, request.UnitsPerInterval, request.IntervalCycles))); }
    catch (ArgumentOutOfRangeException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (ArgumentException exception) { return Results.NotFound(new { error = exception.Message }); }
});

app.MapPost("/api/workbenches", (CreateWorkbenchRequest request, V3SessionDispatcher host) =>
{
    try
    {
        return host.Invoke<IResult>(session =>
        {
            var definition = new V3WorkbenchDefinition(
                request.JarCapacity, request.LiquidCapacity,
                request.MainShapes, request.ExtraShapes, request.AcceptedLiquids,
                request.StoredLiquidType, request.StoredLiquidCount, request.Identity);
            var id = session.CreateWorkbench(definition);
            return Results.Ok(new { workbenchId = id, snapshot = session.CaptureSnapshot() });
        });
    }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
});

app.MapPost("/api/workbenches/attach", (AttachWorkbenchRequest request, V3SessionDispatcher host) =>
    Command(host, session => session.AttachWorkbench(request.Slot, request.WorkbenchId)));

app.MapPost("/api/workbenches/{slot}/detach", (string slot, V3SessionDispatcher host) =>
{
    if (!Enum.TryParse<V3Zone>(slot, true, out var zone))
        return Results.BadRequest(new { error = "未知区域。" });
    return Command(host, session => session.DetachWorkbench(zone));
});

app.MapPost("/api/resources/jars", (AddJarRequest request, V3SessionDispatcher host) =>
    host.InvokeSupply<IResult>((session, supply) =>
    {
        var address = V3ResourceAddress.InZone(request.Zone);
        V3CommandResult result;
        V3JarId id;
        if (request.Identity is { } identity)
            result = session.AddJar(address, request.Type, identity, out id);
        else
            result = session.AddJar(address, request.Type, out id);

        if (!result.Accepted) return CommandFailure(result);
        if (request.Zone == V3Zone.Resource)
            supply.RecordManualJarInjection(request.Type);
        return Results.Ok(new { result, jarId = id, snapshot = session.CaptureSnapshot() });
    }));

app.MapDelete("/api/resources/jars", ([FromBody] RemoveJarRequest request, V3SessionDispatcher host) =>
    Command(host, session => session.RemoveJar(V3ResourceAddress.InZone(request.Zone), request.JarId)));

app.MapPost("/api/resources/jars/transfer", (TransferJarRequest request, V3SessionDispatcher host) =>
    Command(host, session => session.TransferJar(request.Source, request.Target, request.JarId)));

app.MapPost("/api/resources/liquids", (AddLiquidRequest request, V3SessionDispatcher host) =>
    host.InvokeSupply<IResult>((session, supply) =>
    {
        var result = session.AddLiquid(V3ResourceAddress.InZone(request.Zone), request.Type, request.Count);
        if (!result.Accepted) return CommandFailure(result);
        if (request.Zone == V3Zone.Resource)
            supply.RecordManualLiquidInjection(request.Type, request.Count);
        return Results.Ok(new { result, snapshot = session.CaptureSnapshot() });
    }));

app.MapDelete("/api/resources/liquids", ([FromBody] RemoveLiquidRequest request, V3SessionDispatcher host) =>
    Command(host, session => session.RemoveLiquid(V3ResourceAddress.InZone(request.Zone), request.Count)));

app.MapPost("/api/resources/liquids/transfer", (TransferLiquidRequest request, V3SessionDispatcher host) =>
    Command(host, session => session.TransferLiquid(request.Source, request.Target, request.Type)));

app.MapPost("/api/orders/preview", (OrderRequest request, V3SessionDispatcher host) =>
{
    V3OrderRequest contract;
    try { contract = request.ToContract(); }
    catch (Exception exception) when (exception is ArgumentException or OverflowException) { return Results.BadRequest(new { error = exception.Message }); }

    return Results.Ok(host.Invoke(session => session.PreviewOrder(contract)));
});

app.MapPost("/api/orders/preview-batch", (OrderBatchPreviewRequest request, V3SessionDispatcher host, ILogger<Program> logger) =>
    host.Invoke<IResult>(session =>
    {
        if (request is null || request.Orders is null || request.Orders.Count == 0)
            return Results.BadRequest(new { error = "批量订单列表不能为空。" });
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
        if (!result.Accepted) return CommandFailure(result);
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

    IResult response = Results.Ok(host.InvokeSupply((session, supply) =>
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
    Command(host, session => session.AbortExecution(new V3ExecutionHandle(handle), request.Reason)));

app.MapPost("/api/scheduler/tick", (V3SessionDispatcher host) =>
    host.Invoke(session => new { tick = session.AdvanceTick(), snapshot = session.CaptureSnapshot() }));

app.MapPost("/api/scheduler/ticks/{count:int}", (int count, V3SessionDispatcher host) =>
{
    if (count is <= 0 or > 10000)
        return Results.BadRequest(new { error = "count 必须在 1 到 10000 之间。" });
    var result = host.Invoke(session => new { ticks = session.AdvanceTicks(count), snapshot = session.CaptureSnapshot() });
    return Results.Ok(result);
});

app.MapPost("/api/scheduler/run-until-idle", (RunSchedulerRequest request, V3SessionDispatcher host) =>
{
    if (request.MaxTicks is < 1 or > 100000)
        return Results.BadRequest(new { error = "MaxTicks 必须在 1 到 100000 之间。" });
    return Results.Ok(host.Invoke(session => new { run = session.RunUntilIdle(request.MaxTicks), snapshot = session.CaptureSnapshot() }));
});

app.Run();

static IResult Command(V3SessionDispatcher host, Func<V3WorldSession, V3CommandResult> command) =>
    host.Invoke<IResult>(session =>
    {
        var result = command(session);
        if (!result.Accepted) return CommandFailure(result);
        return Results.Ok(new { result, snapshot = session.CaptureSnapshot() });
    });

static IResult CommandFailure(V3CommandResult result) => result.ErrorCode switch
{
    V3ErrorCode.InvalidArgument => Results.BadRequest(new { result }),
    V3ErrorCode.NotFound => Results.NotFound(new { result }),
    V3ErrorCode.InternalError or V3ErrorCode.WorldFaulted => Results.StatusCode(StatusCodes.Status500InternalServerError),
    _ => Results.Conflict(new { result })
};

using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3SimulationEndpoints
{
    internal static void MapV3SimulationEndpoints(this WebApplication app)
    {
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
    }
}

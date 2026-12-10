using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3SupplyEndpoints
{
    internal static void MapV3SupplyEndpoints(this WebApplication app)
    {
        app.MapGet("/api/supply", (V3SessionDispatcher host) =>
            host.InvokeSupply((_, supply) => supply.Snapshot()));
        
        app.MapGet("/api/resources/source-ledger", (V3SessionDispatcher host) =>
            host.InvokeSupply((session, supply) => supply.GetSourceLedger(session.CaptureSnapshot())));
        
        app.MapPost("/api/supply/cycle", (V3SessionDispatcher host) =>
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session)));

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
